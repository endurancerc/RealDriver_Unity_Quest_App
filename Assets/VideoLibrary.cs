using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Video;

/// <summary>
/// Video library + playback core (the video equivalent of <see cref="Jukebox"/>).
///
/// Setup: put your video files in  Assets/Resources/Videos/  — Unity imports them
/// as VideoClips and they load automatically. This has NO UI; VideoPanel (or any
/// script) drives it through the public API and displays <see cref="Output"/>.
///
/// Plays through a VideoPlayer into a RenderTexture, with audio routed to an
/// AudioSource so it can be positioned/volumed in VR.
/// </summary>
[RequireComponent(typeof(VideoPlayer))]
[RequireComponent(typeof(AudioSource))]
public class VideoLibrary : MonoBehaviour
{
    public const string Version = "v1";

    [Tooltip("Resources subfolder scanned for VideoClips.")]
    public string videoFolder = "Videos";
    public int rtWidth = 1280, rtHeight = 720;
    [Range(0f, 1f)] public float volume = 0.8f;
    public bool autoAdvance = true;
    public bool loopQueue = true;

    public List<VideoClip> Clips { get; private set; } = new List<VideoClip>();
    public int Current { get; private set; } = -1;
    public RenderTexture Output { get; private set; }
    public bool IsPlaying => vp != null && vp.isPlaying;
    public bool IsPaused => paused;
    public int Count => Clips.Count;
    public string CurrentName => (Current >= 0 && Current < Clips.Count) ? Clips[Current].name : "—";
    public string NameAt(int i) => (i >= 0 && i < Clips.Count) ? Clips[i].name : "";

    public event Action<int> OnClipChanged;

    VideoPlayer vp;
    AudioSource aud;
    bool paused, stopped = true;

    void Awake()
    {
        vp = GetComponent<VideoPlayer>();
        aud = GetComponent<AudioSource>();
        aud.playOnAwake = false;

        Output = new RenderTexture(rtWidth, rtHeight, 0);
        Output.Create();

        vp.playOnAwake = false;
        vp.isLooping = false;
        vp.source = VideoSource.VideoClip;
        vp.renderMode = VideoRenderMode.RenderTexture;
        vp.targetTexture = Output;
        vp.audioOutputMode = VideoAudioOutputMode.AudioSource;
        vp.controlledAudioTrackCount = 1;
        vp.EnableAudioTrack(0, true);
        vp.SetTargetAudioSource(0, aud);
        vp.loopPointReached += OnReachedEnd;

        aud.volume = volume;
        LoadLibrary();
    }

    public void LoadLibrary()
    {
        Clips.Clear();
        Clips.AddRange(Resources.LoadAll<VideoClip>(videoFolder));
        Clips.Sort((a, b) => string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));
        Debug.Log($"[VideoLibrary] loaded {Clips.Count} clip(s) from Resources/{videoFolder}");
    }

    public void Play(int index)
    {
        if (Clips.Count == 0) return;
        Current = Mathf.Clamp(index, 0, Clips.Count - 1);
        vp.clip = Clips[Current];
        aud.volume = volume;
        paused = false;
        stopped = false;
        vp.Play();
        OnClipChanged?.Invoke(Current);
    }

    public void TogglePause()
    {
        if (stopped || vp.clip == null) { Play(Current < 0 ? 0 : Current); return; }
        if (vp.isPlaying) { vp.Pause(); paused = true; }
        else { vp.Play(); paused = false; }
    }

    public void Stop()
    {
        vp.Stop();
        stopped = true;
        paused = false;
        Current = -1;
        OnClipChanged?.Invoke(-1);
    }

    public void Next()
    {
        if (Clips.Count == 0) return;
        int n = Current + 1;
        if (n >= Clips.Count) { if (!loopQueue) { Stop(); return; } n = 0; }
        Play(n);
    }

    public void Prev()
    {
        if (Clips.Count == 0) return;
        int n = Current - 1;
        if (n < 0) { if (!loopQueue) return; n = Clips.Count - 1; }
        Play(n);
    }

    public void SetVolume(float v)
    {
        volume = Mathf.Clamp01(v);
        if (aud != null) aud.volume = volume;
    }

    void OnReachedEnd(VideoPlayer _)
    {
        if (autoAdvance && !stopped && !paused && Current >= 0) Next();
    }
}
