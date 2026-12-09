using UnityEngine;

/// <summary>
/// Mirrors the FPV camera feed onto a second surface — e.g. the computer/TV
/// screen in the office. It shares the FPV screen's live material, so the mirror
/// shows the same video (updated in place each frame) using the same
/// stereo-proven UI/Default shader — no magenta, no per-frame copying.
///
/// Two ways to use it:
///   A) Put this on a Quad you place over the monitor's screen face. Leave
///      Target empty — it uses this object's Renderer, material slot 0.
///   B) Put this on the office monitor prefab, set Target to its screen
///      Renderer and Material Index to the slot that is the glass/screen.
/// Set Source to the MjpegTexture (the FPV video plane); if left empty it finds
/// the one in the scene automatically.
/// </summary>
[DisallowMultipleComponent]
public class ScreenMirror : MonoBehaviour
{
    [Tooltip("The FPV MjpegTexture to mirror. Empty = find it in the scene.")]
    public MjpegTexture source;

    [Tooltip("Renderer to display the feed on. Empty = this object's Renderer.")]
    public Renderer target;

    [Tooltip("Which material slot on the target is the screen surface.")]
    public int materialIndex = 0;

    [Tooltip("Flip horizontally (true mirror image). Off = same as the FPV screen.")]
    public bool flipHorizontal = false;

    bool applied;

    void Awake()
    {
        if (target == null) target = GetComponent<Renderer>();
    }

    void Update()
    {
        if (applied) return;

        if (source == null) source = FindFirstObjectByType<MjpegTexture>();
        if (source == null || source.Texture == null || target == null) return;

        var srcRend = source.GetComponent<Renderer>();
        if (srcRend == null) return;

        var mats = target.materials;                 // per-renderer instance array
        if (materialIndex < 0 || materialIndex >= mats.Length)
        {
            Debug.LogWarning($"[ScreenMirror] materialIndex {materialIndex} out of range " +
                             $"(target has {mats.Length} slots) on {target.name}");
            applied = true;
            return;
        }

        // Share the FPV screen's live material: same video, same proven shader.
        mats[materialIndex] = srcRend.material;
        target.materials = mats;

        if (flipHorizontal)
        {
            // Own instance so we don't flip the main FPV screen too.
            var m = new Material(srcRend.material);
            m.mainTextureScale = new Vector2(-1f, m.mainTextureScale.y);
            m.mainTextureOffset = new Vector2(1f, m.mainTextureOffset.y);
            mats[materialIndex] = m;
            target.materials = mats;
        }

        applied = true;
        Debug.Log($"[ScreenMirror] mirroring feed onto {target.name} slot {materialIndex}");
    }
}
