using System;
using System.Net;
using System.Threading;
using UnityEngine;

/// <summary>
/// Sends servo channel values to the RC car over Direct Wi-Fi using
/// RealDriver's wire format: GET http://&lt;host&gt;/servo?num=&lt;ch&gt;&amp;val=&lt;0-255&gt;,
/// changed channels only, rate-capped. Channel values are 0-255, centre 128.
/// Uses .NET HttpWebRequest on a background thread - the same cleartext-HTTP
/// path the MJPEG stream uses, so no Android network policy changes needed.
/// </summary>
public class ServoClient : MonoBehaviour
{
    [Tooltip("Minimum seconds between requests (rate cap).")]
    public float sendInterval = 1f / 30f;

    public const int ChannelCount = 4;

    volatile string host = "192.168.4.1";
    readonly int[] desired = { 128, 128, 128, 128 };
    // starts equal to desired: nothing is transmitted until a mapped axis
    // actually changes a value, so an idle app never fights another remote
    readonly int[] sent = { 128, 128, 128, 128 };
    readonly object gate = new object();

    Thread worker;
    volatile bool running;

    public volatile string LastError;
    public int SentCount;

    /// <summary>Host (IP) of the car; follows the video stream's host.</summary>
    public void SetHost(string h)
    {
        if (!string.IsNullOrEmpty(h))
            host = h;
    }

    public void SetChannel(int channel, int value)
    {
        if (channel < 0 || channel >= ChannelCount)
            return;
        lock (gate)
            desired[channel] = Mathf.Clamp(value, 0, 255);
    }

    void OnEnable()
    {
        running = true;
        worker = new Thread(SendLoop) { IsBackground = true };
        worker.Start();
    }

    void OnDisable()
    {
        running = false;
    }

    void SendLoop()
    {
        int intervalMs = Mathf.Max(1, Mathf.RoundToInt(sendInterval * 1000f));
        while (running)
        {
            bool sentAny = false;
            for (int i = 0; i < ChannelCount && running; i++)
            {
                int v;
                lock (gate)
                    v = desired[i];
                if (v == sent[i])
                    continue;

                string url = string.Format("http://{0}/servo?num={1}&val={2}", host, i, v);
                try
                {
                    var req = (HttpWebRequest)WebRequest.Create(url);
                    req.Timeout = 2000;
                    req.ReadWriteTimeout = 2000;
                    using (req.GetResponse()) { }
                    SentCount++;
                    LastError = null;
                }
                catch (Exception e)
                {
                    LastError = e.Message;
                }
                // Mark as sent either way so a dead link doesn't hammer the
                // same value; it retries as soon as the value changes again.
                sent[i] = v;
                sentAny = true;
                Thread.Sleep(intervalMs);
            }
            if (!sentAny)
                Thread.Sleep(5);
        }
    }
}
