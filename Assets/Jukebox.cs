using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Music library + playback core for the in-game jukebox.
///
/// Setup: put your MP3s in  Assets/Resources/Music/  (subfolders are fine).
/// They load automatically at startup. This component has NO UI — a panel
/// (or any script) drives it through the public API below.
///
/// Attach to any GameObject; an AudioSource is added automatically. Leave
/// spatialBlend at 0 for room-filling music, or set it to 1 (and place this
/// object on the jukebox mesh) so the sound emits from the jukebox in 3D.
/// </summary>
[RequireComponent(typeof(AudioSource))]
public class Jukebox : MonoBehaviour
{
    public const string Version = "v1";

    [Tooltip("Resources subfolder scanned for AudioClips (mp3/ogg/wav).")]
    public string musicFolder = "Music";
    [Range(0f, 1f)] public float volume = 0.8f;
    public bool autoAdvance = true;   // start the next track when one finishes
    public bool loopQueue = true;     // wrap last -> first (and first -> last)
    public bool spatial = false;      // false = 2D music, true = 3D from this object

    public List<AudioClip> Tracks { get; private set; } = new List<AudioClip>();
    public int Current { get; private set; } = -1;
    public bool IsPlaying => src != null && src.isPlaying;
    public bool IsPaused => userPaused;
    public int Count => Tracks.Count;
    public string CurrentName =>
        (Current >= 0 && Current < Tracks.Count) ? Tracks[Current].name : "—";
    public string NameAt(int i) => (i >= 0 && i < Tracks.Count) ? Tracks[i].name : "";
    /// 0..1 progress through the current track (0 if none).
    public float Progress =>
        (src != null && src.clip != null && src.clip.length > 0f) ? src.time / src.clip.length : 0f;

    /// Raised when the track changes (index), so UIs can refresh. -1 = stopped.
    public event Action<int> OnTrackChanged;

    AudioSource src;
    bool userPaused;
    bool stopped = true;
    bool sawPlaying;   // guards the frame between Play() and isPlaying going true

    void Awake()
    {
        src = GetComponent<AudioSource>();
        src.playOnAwake = false;
        src.loop = false;
        src.spatialBlend = spatial ? 1f : 0f;
        src.volume = volume;
        LoadLibrary();
    }

    /// (Re)scan the Resources folder. Safe to call at runtime.
    public void LoadLibrary()
    {
        Tracks.Clear();
        Tracks.AddRange(Resources.LoadAll<AudioClip>(musicFolder));
        Tracks.Sort((a, b) => string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));
        Debug.Log($"[Jukebox] loaded {Tracks.Count} track(s) from Resources/{musicFolder}");
    }

    public void Play(int index)
    {
        if (Tracks.Count == 0) return;
        Current = Mathf.Clamp(index, 0, Tracks.Count - 1);
        src.clip = Tracks[Current];
        src.volume = volume;
        userPaused = false;
        stopped = false;
        sawPlaying = false;
        src.Play();
        OnTrackChanged?.Invoke(Current);
    }

    /// Play if stopped, otherwise toggle pause/resume.
    public void TogglePause()
    {
        if (stopped || src.clip == null) { Play(Current < 0 ? 0 : Current); return; }
        if (src.isPlaying) { src.Pause(); userPaused = true; }
        else { src.UnPause(); userPaused = false; }
    }

    public void Stop()
    {
        src.Stop();
        stopped = true;
        userPaused = false;
        Current = -1;
        OnTrackChanged?.Invoke(-1);
    }

    public void Next()
    {
        if (Tracks.Count == 0) return;
        int n = Current + 1;
        if (n >= Tracks.Count) { if (!loopQueue) { Stop(); return; } n = 0; }
        Play(n);
    }

    public void Prev()
    {
        if (Tracks.Count == 0) return;
        int n = Current - 1;
        if (n < 0) { if (!loopQueue) return; n = Tracks.Count - 1; }
        Play(n);
    }

    public void SetVolume(float v)
    {
        volume = Mathf.Clamp01(v);
        if (src != null) src.volume = volume;
    }

    void Update()
    {
        if (src.isPlaying) { sawPlaying = true; return; }
        // Track finished on its own (not user-paused, not stopped) -> advance.
        if (autoAdvance && sawPlaying && !userPaused && !stopped && Current >= 0)
        {
            sawPlaying = false;
            Next();
        }
    }
}
