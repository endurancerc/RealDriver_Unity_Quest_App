using System.Collections;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Grabbable, laser-clickable VR panel for the <see cref="VideoLibrary"/> engine.
/// Shows the video (RawImage on the engine's RenderTexture), a now-playing line,
/// transport (prev / play-pause / stop / next), a paged clip list, and volume.
///
/// Attach to any GameObject. It finds (or creates) a VideoLibrary, builds the
/// panel, and floats it in front of you; grab it with the laser + grip to move.
/// </summary>
public class VideoPanel : MonoBehaviour, ILaserUi
{
    public const string Version = "v3";

    public float panelWidth = 1.4f;
    [Tooltip("Mount the panel ON this object — matches its position + rotation (e.g. Quad (2)). " +
             "Overrides Anchor. Not parented, so the object's scale doesn't distort the panel.")]
    public Transform mountPoint;
    [Tooltip("Flip 180° if the panel ends up facing away from you on the mount.")]
    public bool faceFlip;
    [Tooltip("Resize the Mount Point object (e.g. Quad (2)) to match the panel's size.")]
    public bool matchMountSize = true;
    [Tooltip("Optional: spawn in front of this object instead of in front of the player.")]
    public Transform anchor;

    const float RefW = 1100f, RefH = 1200f;
    const int   VisibleRows = 6;
    const float RowH = 56f;
    const float ListTop = 420f;

    VideoLibrary vlib;
    Transform root;
    RectTransform panel;

    Text nowPlaying, playText, pageLabel, volLabel;
    Image[] rowBgs;
    Text[] rowTexts;
    Rect[] rowRects;
    Rect rPrev, rPlay, rStop, rNext, rPageUp, rPageDown, rVolDown, rVolUp;
    int page, hoverRow = -1;

    void Start()
    {
        vlib = FindFirstObjectByType<VideoLibrary>();
        if (vlib == null) vlib = gameObject.AddComponent<VideoLibrary>();
        BuildPanel();
        StartCoroutine(PositionPanel());
    }

    // ------------------------------------------------------------------- UI --

    void BuildPanel()
    {
        var canvasGO = new GameObject("VideoPanel");
        var canvas = canvasGO.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        panel = canvas.GetComponent<RectTransform>();
        panel.sizeDelta = new Vector2(RefW, RefH);
        canvasGO.transform.localScale = Vector3.one * (panelWidth / RefW);
        root = canvasGO.transform;

        var col = canvasGO.AddComponent<BoxCollider>();
        col.size = new Vector3(RefW, RefH, 10f);
        canvasGO.AddComponent<GrabbablePanel>();
        var proxy = canvasGO.AddComponent<LaserUiProxy>();
        proxy.owner = this;

        var bg = MakeImage(panel, "BG", new Color(0f, 0f, 0f, 0.7f));
        Stretch(bg.rectTransform, Vector2.zero, Vector2.zero);

        // Video display (RawImage on the engine's RenderTexture).
        var video = MakeRawImage(panel, "Video", vlib != null ? vlib.Output : null);
        Place(video.rectTransform, 20f, 580f, RefW - 40f, 596f);

        nowPlaying = MakeText(panel, "NowPlaying", 40, TextAnchor.MiddleLeft);
        Place(nowPlaying.rectTransform, 24f, 528f, RefW - 48f, 44f);

        Text tmp;
        rPrev = MakeButton(panel, "Prev", 20f,  450f, 250f, 64f, "PREV", out tmp);
        rPlay = MakeButton(panel, "Play", 285f, 450f, 250f, 64f, "PLAY", out playText);
        rStop = MakeButton(panel, "Stop", 550f, 450f, 250f, 64f, "STOP", out tmp);
        rNext = MakeButton(panel, "Next", 815f, 450f, 250f, 64f, "NEXT", out tmp);

        rowRects = new Rect[VisibleRows];
        rowBgs   = new Image[VisibleRows];
        rowTexts = new Text[VisibleRows];
        for (int i = 0; i < VisibleRows; i++)
        {
            float ry = ListTop - (i + 1) * RowH;
            rowRects[i] = new Rect(20f, ry, RefW - 40f, RowH - 4f);
            rowBgs[i] = MakeImage(panel, "Row" + i, new Color(1f, 1f, 1f, 0.08f));
            Place(rowBgs[i].rectTransform, 20f, ry, RefW - 40f, RowH - 4f);
            rowTexts[i] = MakeText(panel, "RowTxt" + i, 30, TextAnchor.MiddleLeft);
            Place(rowTexts[i].rectTransform, 40f, ry, RefW - 80f, RowH - 4f);
        }

        rPageUp   = MakeButton(panel, "PageUp", 20f,  10f, 170f, 60f, "PAGE-", out tmp);
        rPageDown = MakeButton(panel, "PageDn", 200f, 10f, 170f, 60f, "PAGE+", out tmp);
        pageLabel = MakeText(panel, "PageLbl", 30, TextAnchor.MiddleCenter);
        Place(pageLabel.rectTransform, 380f, 10f, 150f, 60f);
        volLabel  = MakeText(panel, "VolLbl", 28, TextAnchor.MiddleCenter);
        Place(volLabel.rectTransform, 560f, 10f, 160f, 60f);
        rVolDown  = MakeButton(panel, "VolDn", 730f, 10f, 160f, 60f, "VOL-", out tmp);
        rVolUp    = MakeButton(panel, "VolUp", 900f, 10f, 160f, 60f, "VOL+", out tmp);

        Refresh();
    }

    void Update()
    {
        if (panel != null) Refresh();
    }

    void Refresh()
    {
        int maxPage = Mathf.Max(0, (vlib.Count - 1) / VisibleRows);
        page = Mathf.Clamp(page, 0, maxPage);

        if (vlib.Count == 0)      nowPlaying.text = "<color=#ff7070>No videos — add files to Resources/Videos</color>";
        else if (vlib.Current < 0) nowPlaying.text = "Stopped  <color=#888888>(" + vlib.Count + " videos)</color>";
        else nowPlaying.text = (vlib.IsPaused ? "<color=#ffd060>PAUSED</color>  " : "<color=#60ff90>PLAYING</color>  ") + vlib.CurrentName;

        playText.text  = vlib.IsPlaying ? "PAUSE" : "PLAY";
        pageLabel.text = "Pg " + (page + 1) + "/" + (maxPage + 1);
        volLabel.text  = Mathf.RoundToInt(vlib.volume * 100f) + "%";

        for (int i = 0; i < VisibleRows; i++)
        {
            int idx = page * VisibleRows + i;
            bool used = idx < vlib.Count;
            rowBgs[i].enabled = used;
            rowTexts[i].enabled = used;
            if (!used) continue;

            rowTexts[i].text = (idx + 1) + ".  " + vlib.NameAt(idx);
            Color c = new Color(1f, 1f, 1f, 0.08f);
            if (idx == vlib.Current)  c = new Color(0.2f, 0.85f, 0.45f, 0.55f);
            else if (i == hoverRow)   c = new Color(0.3f, 0.7f, 1f, 0.30f);
            rowBgs[i].color = c;
        }
    }

    // ------------------------------------------------- ILaserUi (laser input) --

    enum Ctl { None, Prev, Play, Stop, Next, PageUp, PageDown, VolDown, VolUp, Row }

    Ctl ControlAt(Vector2 p, out int clipIdx)
    {
        clipIdx = -1;
        if (rPrev.Contains(p))     return Ctl.Prev;
        if (rPlay.Contains(p))     return Ctl.Play;
        if (rStop.Contains(p))     return Ctl.Stop;
        if (rNext.Contains(p))     return Ctl.Next;
        if (rPageUp.Contains(p))   return Ctl.PageUp;
        if (rPageDown.Contains(p)) return Ctl.PageDown;
        if (rVolDown.Contains(p))  return Ctl.VolDown;
        if (rVolUp.Contains(p))    return Ctl.VolUp;
        for (int i = 0; i < VisibleRows; i++)
            if (rowRects[i].Contains(p))
            {
                int idx = page * VisibleRows + i;
                if (idx < vlib.Count) { clipIdx = idx; return Ctl.Row; }
                return Ctl.None;
            }
        return Ctl.None;
    }

    public bool UiInteractive(Vector3 world)
    {
        return ControlAt(ToPanelPoint(world), out _) != Ctl.None;
    }

    public void UiHover(Vector3 world)
    {
        Vector2 p = ToPanelPoint(world);
        hoverRow = -1;
        for (int i = 0; i < VisibleRows; i++)
            if (rowRects[i].Contains(p)) { hoverRow = i; break; }
    }

    public void UiClick(Vector3 world)
    {
        int idx;
        switch (ControlAt(ToPanelPoint(world), out idx))
        {
            case Ctl.Prev:     vlib.Prev(); break;
            case Ctl.Play:     vlib.TogglePause(); break;
            case Ctl.Stop:     vlib.Stop(); break;
            case Ctl.Next:     vlib.Next(); break;
            case Ctl.PageUp:   page = Mathf.Max(0, page - 1); break;
            case Ctl.PageDown: page++; break;
            case Ctl.VolDown:  vlib.SetVolume(vlib.volume - 0.1f); break;
            case Ctl.VolUp:    vlib.SetVolume(vlib.volume + 0.1f); break;
            case Ctl.Row:      vlib.Play(idx); break;
        }
    }

    public void UiDrag(Vector3 world) { }
    public void UiRelease() { hoverRow = -1; }

    Vector2 ToPanelPoint(Vector3 world)
    {
        Vector3 l = panel.InverseTransformPoint(world);
        return new Vector2(l.x + RefW * 0.5f, l.y + RefH * 0.5f);
    }

    // --------------------------------------------------------------- helpers --

    Rect MakeButton(Transform parent, string name, float x, float y, float w, float h,
                    string label, out Text txt)
    {
        var bg = MakeImage(parent, name + "Bg", new Color(0.12f, 0.42f, 0.6f, 0.55f));
        Place(bg.rectTransform, x, y, w, h);
        txt = MakeText(parent, name + "Txt", 34, TextAnchor.MiddleCenter);
        txt.text = label;
        Place(txt.rectTransform, x, y, w, h);
        return new Rect(x, y, w, h);
    }

    static Image MakeImage(Transform parent, string name, Color color)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var img = go.AddComponent<Image>();
        img.color = color;
        img.raycastTarget = false;
        return img;
    }

    static RawImage MakeRawImage(Transform parent, string name, Texture tex)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var ri = go.AddComponent<RawImage>();
        ri.texture = tex;
        ri.color = tex != null ? Color.white : new Color(0.05f, 0.05f, 0.05f, 1f);
        ri.raycastTarget = false;
        return ri;
    }

    static Text MakeText(Transform parent, string name, int size, TextAnchor anchor)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var t = go.AddComponent<Text>();
        t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        t.fontSize = size;
        t.supportRichText = true;
        t.alignment = anchor;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        t.color = Color.white;
        t.raycastTarget = false;
        return t;
    }

    static void Stretch(RectTransform rt, Vector2 offMin, Vector2 offMax)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = offMin;
        rt.offsetMax = offMax;
    }

    static void Place(RectTransform rt, float x, float y, float w, float h)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.zero;
        rt.pivot = Vector2.zero;
        rt.anchoredPosition = new Vector2(x, y);
        rt.sizeDelta = new Vector2(w, h);
    }

    IEnumerator PositionPanel()
    {
        yield return new WaitForSeconds(0.6f);
        if (root == null) yield break;
        var cam = Camera.main;

        // Mount on a scene object (e.g. Quad (2)) — match its transform.
        if (mountPoint != null)
        {
            root.position = mountPoint.position;
            root.rotation = mountPoint.rotation
                * (faceFlip ? Quaternion.Euler(0f, 180f, 0f) : Quaternion.identity);

            if (matchMountSize)
            {
                // Panel world size (a Quad is 1x1 at scale 1). Divide by any parent
                // scale so the WORLD size ends up matching the panel.
                float w = panelWidth;
                float h = panelWidth * RefH / RefW;
                Vector3 ps = mountPoint.parent != null ? mountPoint.parent.lossyScale : Vector3.one;
                mountPoint.localScale = new Vector3(
                    w / Mathf.Max(Mathf.Abs(ps.x), 1e-4f),
                    h / Mathf.Max(Mathf.Abs(ps.y), 1e-4f),
                    mountPoint.localScale.z);
            }
            yield break;
        }

        if (anchor != null)
        {
            root.position = anchor.position;
            if (cam != null)
            {
                Vector3 toCam = root.position - cam.transform.position; toCam.y = 0f;
                if (toCam.sqrMagnitude > 1e-4f) root.rotation = Quaternion.LookRotation(toCam, Vector3.up);
            }
            yield break;
        }

        if (cam == null) yield break;
        Vector3 fwd = cam.transform.forward; fwd.y = 0f;
        if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
        fwd.Normalize();
        Vector3 pos = cam.transform.position + fwd * 1.6f;
        pos.y = cam.transform.position.y;
        root.position = pos;
        root.rotation = Quaternion.LookRotation(pos - cam.transform.position, Vector3.up);
    }
}
