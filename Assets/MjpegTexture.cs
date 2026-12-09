using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using UnityEngine;

/// <summary>
/// Receives the RealDriver camera's UDP video stream and shows it on this
/// object's material. Protocol (matches the ESP32 firmware): we send a "hello"
/// datagram to the camera at &lt;host&gt;:2222, the camera streams JPEG frames back
/// to us; we re-send hello ~1/s as a keepalive. Each datagram carries an 8-byte
/// little-endian header (u32 frameId, u16 fragCount, u16 fragIndex) then JPEG
/// bytes; fragments reassemble by frameId (offset = fragIndex * chunk).
///
/// The class name and public members (streamAddress, Connected, HadError, Fps,
/// LastFrameAge, SetHost) are unchanged from the old MJPEG version so the rest
/// of the app keeps working; only the transport is different.
/// </summary>
public class MjpegTexture : MonoBehaviour
{
    [Tooltip("Camera address as udp://<ip>:2222 (only the host/IP is used).")]
    public string streamAddress = "udp://192.168.4.1:2222";

    [Tooltip("Unused (kept for scene compatibility).")]
    public bool showFps = false;

    [Tooltip("Unused (kept for scene compatibility).")]
    public int chunkSize = 4;

    const int UdpPort = 2222;
    const int HeaderSize = 8;
    const int Chunk = 1400;      // must match firmware UDP_CHUNK
    const string HostPrefKey = "stream_host";
    static readonly byte[] HelloBytes = { (byte)'H', (byte)'E', (byte)'L', (byte)'L', (byte)'O' };

    Texture2D tex;
    /// The live video texture (updated in place each frame). Point another
    /// renderer's material at this to mirror the feed onto a second screen.
    public Texture Texture { get { return tex; } }
    const int initWidth = 2, initHeight = 2;

    // networking (background thread)
    Thread rxThread;
    volatile bool running;
    UdpClient udp;
    volatile string targetHost = "192.168.4.1";

    readonly object frameLock = new object();
    byte[] pendingJpeg;          // latest complete frame awaiting main-thread decode
    volatile bool hasNewFrame;

    // ── public status, read by StatusPanel (main thread) ──
    public bool Connected { get; private set; }
    public bool HadError { get { return hadError; } }
    public float Fps { get { return mjpegDeltaTime > 0f ? 1f / mjpegDeltaTime : 0f; } }
    public float LastFrameAge { get { return Connected ? Time.time - lastFrameTime : -1f; } }

    volatile bool hadError;
    float lastFrameTime, deltaTime, mjpegDeltaTime;

    void Start()
    {
        string savedHost = PlayerPrefs.GetString(HostPrefKey, "");
        if (!string.IsNullOrEmpty(savedHost))
            streamAddress = WithHost(streamAddress, savedHost);

        tex = new Texture2D(initWidth, initHeight, TextureFormat.RGBA32, false);
        rend = GetComponent<Renderer>();
        if (rend != null)
            rend.material.mainTexture = tex;   // LoadImage updates this same texture in place
        targetHost = HostOf(streamAddress);
        StartReceiver();
    }

    Renderer rend;

    /// <summary>Point the stream at a new host (IP), persist it, and reconnect.</summary>
    public void SetHost(string host)
    {
        streamAddress = WithHost(streamAddress, host);
        PlayerPrefs.SetString(HostPrefKey, host);
        PlayerPrefs.Save();
        targetHost = host;
        StartReceiver();     // new hello goes to the new host immediately
    }

    static string HostOf(string address)
    {
        try { return new Uri(address).Host; }
        catch (Exception) { return address; }
    }

    static string WithHost(string address, string host)
    {
        try { return new UriBuilder(address) { Host = host }.Uri.ToString(); }
        catch (Exception) { return "udp://" + host + ":" + UdpPort; }
    }

    // ── receive thread lifecycle ──

    void StartReceiver()
    {
        StopReceiver();
        Connected = false;
        hadError = false;
        hasNewFrame = false;
        running = true;
        rxThread = new Thread(ReceiveLoop) { IsBackground = true };
        rxThread.Start();
    }

    void StopReceiver()
    {
        running = false;
        try { if (udp != null) udp.Close(); } catch (Exception) { }
        udp = null;
        if (rxThread != null && rxThread.IsAlive)
        {
            try { rxThread.Join(200); } catch (Exception) { }
        }
        rxThread = null;
    }

    void ReceiveLoop()
    {
        // Reused buffers: no per-packet allocation, so the Quest's GC can't
        // hitch and overflow the socket buffer (that was causing burst loss).
        var frames = new Dictionary<uint, FrameAsm>();
        var stale = new List<uint>();
        var recvBuf = new byte[2048];
        Socket sock;
        try
        {
            udp = new UdpClient(0);                 // OS-assigned local port
            sock = udp.Client;
            sock.ReceiveTimeout = 500;
            try { sock.ReceiveBufferSize = 1 << 21; } catch (Exception) { }  // 2 MB if allowed
        }
        catch (Exception e)
        {
            hadError = true;
            Debug.Log("UDP init failed: " + e.Message);
            return;
        }

        DateTime lastHello = DateTime.MinValue;

        while (running)
        {
            if ((DateTime.UtcNow - lastHello).TotalSeconds >= 1.0)
            {
                IPAddress ip;
                if (IPAddress.TryParse(targetHost, out ip))
                {
                    try { sock.SendTo(HelloBytes, new IPEndPoint(ip, UdpPort)); }
                    catch (Exception) { }
                }
                lastHello = DateTime.UtcNow;
            }

            int n;
            try { n = sock.Receive(recvBuf); }
            catch (SocketException) { continue; }    // recv timeout — loop to send hello
            catch (Exception) { continue; }
            if (n < HeaderSize)
                continue;

            uint frameId = (uint)(recvBuf[0] | recvBuf[1] << 8 | recvBuf[2] << 16 | recvBuf[3] << 24);
            int fragCount = recvBuf[4] | recvBuf[5] << 8;
            int fragIndex = recvBuf[6] | recvBuf[7] << 8;
            if (fragCount <= 0)
                continue;

            FrameAsm asm;
            if (!frames.TryGetValue(frameId, out asm))
            {
                asm = new FrameAsm(fragCount);
                frames[frameId] = asm;
            }
            asm.Add(fragIndex, recvBuf, HeaderSize, n - HeaderSize);

            if (asm.IsComplete)
            {
                byte[] jpeg = asm.CopyOut();     // exact-length copy for the decoder
                frames.Remove(frameId);
                // drop any partial frames older than this one
                stale.Clear();
                foreach (var k in frames.Keys)
                    if (k < frameId)
                        stale.Add(k);
                foreach (var k in stale)
                    frames.Remove(k);

                lock (frameLock)
                {
                    pendingJpeg = jpeg;
                    hasNewFrame = true;
                }
            }

            // bound memory if fragments keep going missing
            if (frames.Count > 30)
            {
                stale.Clear();
                foreach (var k in frames.Keys)
                    stale.Add(k);
                stale.Sort();
                for (int i = 0; i < stale.Count - 8; i++)
                    frames.Remove(stale[i]);
            }
        }
    }

    void Update()
    {
        deltaTime += Time.deltaTime;

        byte[] jpeg = null;
        if (hasNewFrame)
        {
            lock (frameLock)
            {
                jpeg = pendingJpeg;
                pendingJpeg = null;
                hasNewFrame = false;
            }
        }

        if (jpeg != null && tex.LoadImage(jpeg))
        {
            Connected = true;
            hadError = false;
            lastFrameTime = Time.time;
            mjpegDeltaTime += (deltaTime - mjpegDeltaTime) * 0.2f;
            deltaTime = 0f;
        }
    }

    void OnApplicationPause(bool paused)
    {
        // The receive thread and socket freeze while backgrounded (e.g. the
        // system keyboard). Rebuild them on resume so the stream recovers.
        if (!paused && running)
            StartReceiver();
    }

    void OnDestroy()
    {
        StopReceiver();
    }

    // Reassembles one frame into a single contiguous buffer. Fragments land at
    // a fixed offset (index * Chunk), so there is exactly one allocation per
    // frame instead of one per fragment — far less GC churn on the Quest.
    class FrameAsm
    {
        readonly byte[] buf;
        readonly bool[] have;
        readonly int fragCount;
        int received;
        int lastLen;

        public FrameAsm(int count)
        {
            fragCount = count;
            buf = new byte[count * Chunk];
            have = new bool[count];
        }

        public void Add(int idx, byte[] src, int off, int len)
        {
            if (idx < 0 || idx >= fragCount || have[idx] || len < 0)
                return;
            if (idx * Chunk + len > buf.Length)
                return;
            Array.Copy(src, off, buf, idx * Chunk, len);
            have[idx] = true;
            received++;
            if (idx == fragCount - 1)
                lastLen = len;
        }

        public bool IsComplete { get { return received >= fragCount; } }

        public byte[] CopyOut()
        {
            int total = (fragCount - 1) * Chunk + lastLen;
            var outb = new byte[total];
            Array.Copy(buf, 0, outb, 0, total);
            return outb;
        }
    }
}
