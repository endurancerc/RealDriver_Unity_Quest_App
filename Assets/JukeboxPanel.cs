using System.Collections;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Grabbable, laser-clickable VR panel for the <see cref="Jukebox"/> engine.
/// Built at runtime (world-space uGUI) to match StatusPanel, and driven by the
/// same PanelGrabber laser system via <see cref="LaserUiProxy"/> + ILaserUi.
///
/// Attach to any GameObject in the scene. It finds (or creates) a Jukebox,
/// builds the panel, and floats it to the player's right on start; grab it with
/// the laser + grip to move it. Laser + trigger on a track row plays it.
/// </summary>
public class JukeboxPanel : MonoBehaviour, ILaserUi
{
    public const string Version = "v2";

    public float panelWidth = 1.1f;             // metres wide in the world

    [Tooltip("The Jukebox03 model in the scene. The panel spawns just above it. " +
             "If empty, tries to find 'Jukebox03' by name, else floats by the player.")]
    public Transform jukeboxModel;
    [Tooltip("Metres above the top of the model to place the panel.")]
    public float heightAbove = 0.35f;

    const float RefW = 900f, RefH = 1000f;      // canvas pixels
    const int   VisibleRows = 10;
    const float RowH = 66f;
    const float ListTop = 740f;                 // top y of the list (bottom-left origin)

    Jukebox jb;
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
        jb = FindObjectOfType<Jukebox>();
        if (jb == null) jb = gameObject.AddComponent<Jukebox>();
        BuildPanel();
        StartCoroutine(PositionPanel());
    }

    // ------------------------------------------------------------------- UI --

    void BuildPanel()
    {
        var canvasGO = new GameObject("JukeboxPanel");
        var canvas = canvasGO.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        panel = canvas.GetComponent<RectTransform>();
        panel.sizeDelta = new Vector2(RefW, RefH);
        canvasGO.transform.localScale = Vector3.one * (panelWidth / RefW);
        root = canvasGO.transform;

        var col = canvasGO.AddComponent<BoxCollider>();   // laser ray target
        col.size = new Vector3(RefW, RefH, 10f);
        canvasGO.AddComponent<GrabbablePanel>();
        var proxy = canvasGO.AddComponent<LaserUiProxy>();
        proxy.owner = this;

        var bg = MakeImage(panel, "BG", new Color(0f, 0f, 0f, 0.7f));
        Stretch(bg.rectTransform, Vector2.zero, Vector2.zero);

        nowPlaying = MakeText(panel, "NowPlaying", 40, TextAnchor.MiddleLeft);
        Place(nowPlaying.rectTransform, 24f, RefH - 84f, RefW - 48f, 64f);

        Text tmp;
        rPrev = MakeButton(panel, "Prev", 20f,  830f, 200f, 70f, "PREV", out tmp);
        rPlay = MakeButton(panel, "Play", 235f, 830f, 200f, 70f, "PLAY", out playText);
        rStop = MakeButton(panel, "Stop", 450f, 830f, 200f, 70f, "STOP", out tmp);
        rNext = MakeButton(panel, "Next", 665f, 830f, 200f, 70f, "NEXT", out tmp);

        rowRects = new Rect[VisibleRows];
        rowBgs   = new Image[VisibleRows];
        rowTexts = new Text[VisibleRows];
        for (int i = 0; i < VisibleRows; i++)
        {
            float ry = ListTop - (i + 1) * RowH;
            rowRects[i] = new Rect(20f, ry, RefW - 40f, RowH - 4f);
            rowBgs[i] = MakeImage(panel, "Row" + i, new Color(1f, 1f, 1f, 0.08f));
            Place(rowBgs[i].rectTransform, 20f, ry, RefW - 40f, RowH - 4f);
            rowTexts[i] = MakeText(panel, "RowTxt" + i, 32, TextAnchor.MiddleLeft);
            Place(rowTexts[i].rectTransform, 40f, ry, RefW - 80f, RowH - 4f);
        }

        rPageUp   = MakeButton(panel, "PageUp", 20f,  6f, 150f, 60f, "PAGE-", out tmp);
        rPageDown = MakeButton(panel, "PageDn", 180f, 6f, 150f, 60f, "PAGE+", out tmp);
        pageLabel = MakeText(panel, "PageLbl", 30, TextAnchor.MiddleCenter);
        Place(pageLabel.rectTransform, 340f, 6f, 130f, 60f);
        volLabel  = MakeText(panel, "VolLbl", 28, TextAnchor.MiddleCenter);
        Place(volLabel.rectTransform, 470f, 6f, 80f, 60f);
        rVolDown  = MakeButton(panel, "VolDn", 560f, 6f, 140f, 60f, "VOL-", out tmp);
        rVolUp    = MakeButton(panel, "VolUp", 720f, 6f, 140f, 60f, "VOL+", out tmp);

        Refresh();
    }

    void Update()
    {
        if (panel != null) Refresh();
    }

    void Refresh()
    {
        int maxPage = Mathf.Max(0, (jb.Count - 1) / VisibleRows);
        page = Mathf.Clamp(page, 0, maxPage);

        if (jb.Count == 0)      nowPlaying.text = "<color=#ff7070>No tracks — add MP3s to Resources/Music</color>";
        else if (jb.Current < 0) nowPlaying.text = "Stopped  <color=#888888>(" + jb.Count + " tracks)</color>";
        else nowPlaying.text = (jb.IsPaused ? "<color=#ffd060>PAUSED</color>  " : "<color=#60ff90>PLAYING</color>  ") + jb.CurrentName;

        playText.text  = jb.IsPlaying ? "PAUSE" : "PLAY";
        pageLabel.text = "Pg " + (page + 1) + "/" + (maxPage + 1);
        volLabel.text  = Mathf.RoundToInt(jb.volume * 100f) + "%";

        for (int i = 0; i < VisibleRows; i++)
        {
            int idx = page * VisibleRows + i;
            bool used = idx < jb.Count;
            rowBgs[i].enabled = used;
            rowTexts[i].enabled = used;
            if (!used) continue;

            rowTexts[i].text = (idx + 1) + ".  " + jb.NameAt(idx);
            Color c = new Color(1f, 1f, 1f, 0.08f);
            if (idx == jb.Current)   c = new Color(0.2f, 0.85f, 0.45f, 0.55f);
            else if (i == hoverRow)  c = new Color(0.3f, 0.7f, 1f, 0.30f);
            rowBgs[i].color = c;
        }
    }

    // ------------------------------------------------- ILaserUi (laser input) --

    enum Ctl { None, Prev, Play, Stop, Next, PageUp, PageDown, VolDown, VolUp, Row }

    Ctl ControlAt(Vector2 p, out int trackIdx)
    {
        trackIdx = -1;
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
                if (idx < jb.Count) { trackIdx = idx; return Ctl.Row; }
                return Ctl.None;
            }
        return Ctl.None;
    }

    // True only over an actual control, so empty panel area still grabs/moves.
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
            case Ctl.Prev:     jb.Prev(); break;
            case Ctl.Play:     jb.TogglePause(); break;
            case Ctl.Stop:     jb.Stop(); break;
            case Ctl.Next:     jb.Next(); break;
            case Ctl.PageUp:   page = Mathf.Max(0, page - 1); break;
            case Ctl.PageDown: page++; break;
            case Ctl.VolDown:  jb.SetVolume(jb.volume - 0.1f); break;
            case Ctl.VolUp:    jb.SetVolume(jb.volume + 0.1f); break;
            case Ctl.Row:      jb.Play(idx); break;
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

    // x/y are from the canvas' bottom-left corner.
    static void Place(RectTransform rt, float x, float y, float w, float h)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.zero;
        rt.pivot = Vector2.zero;
        rt.anchoredPosition = new Vector2(x, y);
        rt.sizeDelta = new Vector2(w, h);
    }

    // Spawn just above the jukebox model, facing the player. Grabbable afterwards.
    IEnumerator PositionPanel()
    {
        yield return new WaitForSeconds(0.5f);   // let StartAtDriverSeat's teleport settle
        if (root == null) yield break;

        Transform anchor = jukeboxModel;
        if (anchor == null)
        {
            var go = GameObject.Find("Jukebox03") ?? GameObject.Find("Jukebox03Dirty");
            if (go != null) anchor = go.transform;
        }

        var cam = Camera.main;

        if (anchor != null)
        {
            // Top-centre of the model from its combined renderer bounds.
            Vector3 topCentre;
            var rends = anchor.GetComponentsInChildren<Renderer>();
            if (rends.Length > 0)
            {
                Bounds b = rends[0].bounds;
                for (int i = 1; i < rends.Length; i++) b.Encapsulate(rends[i].bounds);
                topCentre = new Vector3(b.center.x, b.max.y, b.center.z);
            }
            else topCentre = anchor.position;

            root.position = topCentre + Vector3.up * heightAbove;

            // Face the player (canvas +Z points away from the viewer).
            if (cam != null)
            {
                Vector3 toCam = root.position - cam.transform.position; toCam.y = 0f;
                if (toCam.sqrMagnitude > 1e-4f)
                    root.rotation = Quaternion.LookRotation(toCam, Vector3.up);
            }
            else root.rotation = anchor.rotation;
            yield break;
        }

        // Fallback: no model found — float to the player's right.
        if (cam == null) yield break;
        Vector3 fwd = cam.transform.forward; fwd.y = 0f;
        if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
        fwd.Normalize();
        Vector3 right = cam.transform.right; right.y = 0f; right.Normalize();
        Vector3 pos = cam.transform.position + fwd * 1.3f + right * 0.7f;
        pos.y = cam.transform.position.y - 0.1f;
        root.position = pos;
        root.rotation = Quaternion.LookRotation(pos - cam.transform.position, Vector3.up);
    }
}
