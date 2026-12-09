using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Corner-resize for a Plane-primitive panel (the FPV video screen) using
/// visible cube handles at the four corners. Point the laser at a cube (it
/// turns hot pink), hold the trigger and drag: the grabbed corner follows
/// the laser while the opposite corner stays pinned. Aspect is preserved.
/// </summary>
public class ResizablePanel : MonoBehaviour
{
    [Tooltip("World-space edge length of each corner handle cube, meters.")]
    public float handleWorldSize = 0.22f;

    [Tooltip("Smallest allowed panel width, meters.")]
    public float minWidth = 1.5f;

    [Tooltip("Largest allowed panel width, meters.")]
    public float maxWidth = 25f;

    const float HalfExtent = 5f;   // Unity Plane primitive is 10x10 local units

    readonly CornerHandle[] handles = new CornerHandle[4];
    CornerHandle activeHandle;

    Vector3 fixedCornerWorld;
    Vector3 initialCenter;
    Vector3 initialScale;
    float initialDiagonal;

    void Start()
    {
        int n = 0;
        for (int sx = -1; sx <= 1; sx += 2)
            for (int sz = -1; sz <= 1; sz += 2)
                handles[n++] = MakeHandle(new Vector3(sx * HalfExtent, 0f, sz * HalfExtent));
        RefreshHandleScales();
    }

    CornerHandle MakeHandle(Vector3 cornerLocal)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = "ResizeHandle";
        go.transform.SetParent(transform, false);
        // +Y local is toward the viewer: float the cube just off the surface
        go.transform.localPosition = cornerLocal + new Vector3(0f, 0.2f, 0f);

        // UI/Default copy: always included in builds, stereo-proven
        var mat = new Material(Canvas.GetDefaultCanvasMaterial());
        go.GetComponent<MeshRenderer>().sharedMaterial = mat;

        var handle = go.AddComponent<CornerHandle>();
        handle.owner = this;
        handle.cornerLocal = cornerLocal;
        handle.mat = mat;
        return handle;
    }

    // children inherit the panel's scale, so counter-scale to stay constant size
    void RefreshHandleScales()
    {
        Vector3 ls = transform.lossyScale;
        var s = new Vector3(
            handleWorldSize / Mathf.Max(0.0001f, Mathf.Abs(ls.x)),
            handleWorldSize / Mathf.Max(0.0001f, Mathf.Abs(ls.y)),
            handleWorldSize / Mathf.Max(0.0001f, Mathf.Abs(ls.z)));
        foreach (var h in handles)
            if (h != null)
                h.transform.localScale = s;
    }

    public bool IsActive(CornerHandle h)
    {
        return activeHandle == h;
    }

    public void BeginResize(CornerHandle handle)
    {
        activeHandle = handle;
        Vector3 fixedLocal = -handle.cornerLocal;
        fixedCornerWorld = transform.TransformPoint(fixedLocal);
        initialCenter = transform.position;
        initialScale = transform.localScale;
        initialDiagonal = Vector3.Distance(transform.TransformPoint(handle.cornerLocal), fixedCornerWorld);
    }

    public void EndResize()
    {
        activeHandle = null;
    }

    /// <summary>Scale so the grabbed corner tracks the given on-plane point.</summary>
    public void UpdateResize(Vector3 planePoint)
    {
        if (initialDiagonal < 0.001f)
            return;

        float s = Vector3.Distance(planePoint, fixedCornerWorld) / initialDiagonal;

        // clamp via resulting width (local X spans 10 units)
        float width = 10f * Mathf.Abs(initialScale.x) * s;
        s *= Mathf.Clamp(width, minWidth, maxWidth) / Mathf.Max(0.0001f, width);

        transform.localScale = new Vector3(initialScale.x * s, initialScale.y, initialScale.z * s);
        transform.position = fixedCornerWorld + (initialCenter - fixedCornerWorld) * s;
        RefreshHandleScales();
    }
}

/// <summary>
/// One corner cube of a ResizablePanel. Turns hot pink while the laser is on
/// it or while it is the active resize handle.
/// </summary>
public class CornerHandle : MonoBehaviour
{
    static readonly Color NormalColor = new Color(0.4f, 0.4f, 0.48f, 1f);
    static readonly Color HotPink = new Color(1f, 0.08f, 0.58f, 1f);

    public ResizablePanel owner;
    public Vector3 cornerLocal;
    public Material mat;

    int hotFrame = -10;

    /// <summary>Called by PanelGrabber every frame the laser is on this cube.</summary>
    public void Hover()
    {
        hotFrame = Time.frameCount;
    }

    void Update()
    {
        bool hot = owner != null && (owner.IsActive(this) || Time.frameCount - hotFrame <= 2);
        mat.color = hot ? HotPink : NormalColor;
    }
}
