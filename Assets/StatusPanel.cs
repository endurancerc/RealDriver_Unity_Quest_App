using System;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR;

/// <summary>
/// World-space status panel below the FPV video screen. Shows MJPEG stream
/// connection status, a 0-255 slider per thumbstick axis (RealDriver channel
/// convention: centre 128), and an in-game IP editor driven by the right
/// controller (B = edit, stick left/right = pick octet, stick up/down =
/// change it, A = save + reconnect). All UI is built at runtime with uGUI,
/// which uses the built-in UI/Default shader (stereo-proven, never stripped).
/// Attach to the same GameObject as MjpegTexture (the video plane).
/// </summary>
public class StatusPanel : MonoBehaviour, ILaserUi
{
    public const string Version = "v53";

    [Tooltip("Panel width in meters.")]
    public float panelWidth = 2.5f;

    [Tooltip("World-space height of the panel's centre, meters above the floor origin.")]
    public float panelHeight = 1.6f;

    [Tooltip("How far the panel sits in front of the screen, toward the viewer, meters.")]
    public float forwardOffset = 0.1f;

    [Tooltip("How far to the player's left the panel starts, meters.")]
    public float sideDistance = 2.2f;

    [Tooltip("MANUAL placement: assign an empty GameObject you position/rotate in " +
             "the editor; the panel mounts there and follows it. Overrides everything else.")]
    public Transform mountPoint;

    [Tooltip("If set, the panel spawns in front of THIS object (facing you) instead " +
             "of beside the screen. Empty = auto-target a 'Server Set' in the scene.")]
    public Transform anchor;

    [Tooltip("Metres out from the anchor's front face. ~0 = flush with the front.")]
    public float anchorFront = 0.1f;

    [Tooltip("Flip to the rack's OTHER face if the panel ends up on the wrong side.")]
    public bool flipFront;

    [Tooltip("Roll about the panel's facing (Z) axis, degrees.")]
    public float rollDeg = 180f;

    [Tooltip("Slide sideways from the front centre, metres. Positive = right.")]
    public float rightShift = 0.3f;

    [Tooltip("Extra rotation about vertical after facing the player, degrees. " +
             "-90 turns it a quarter-turn left (flip to 90 if it goes the wrong way).")]
    public float yawOffset = -90f;

    [Tooltip("Dash mode: a mini panel mounted in the car above the steering wheel instead of floating beside the player.")]
    public bool isDashPanel;

    [Tooltip("Dash panel position relative to the steering wheel, in car axes.")]
    public Vector3 dashOffset = new Vector3(0.62f, 0.072f, 0.09f);

    [Tooltip("Dash panel backward lean in degrees, so it faces up toward the driver.")]
    public float dashTilt = 25f;

    MjpegTexture stream;
    Transform panel;
    Text statusText;
    Text ipText;
    Text hintText;

    // one slider bar per input: LX, LY, RX, RY, then the steering wheel
    const int InputCount = 5;
    const int WheelIndex = 4;
    static readonly string[] AxisNames = { "L X", "L Y", "R X", "R Y", "WHEEL" };
    readonly RectTransform[] fills = new RectTransform[InputCount];
    readonly Text[] axisValues = new Text[InputCount];
    readonly Text[] mapTexts = new Text[InputCount];

    const float RefWidth = 1300f;   // canvas pixels
    const float RefHeight = 620f;
    const float BarWidth = 420f;
    const float BarHeight = 26f;

    // servo mapping: per input, channel 0 = unmapped, 1..4 = CH1..CH4,
    // plus independent invert flag and sensitivity percent (0-100).
    // STATIC: shared by the main and dash panel instances so both stay in sync.
    ServoClient servo;
    SteeringWheel wheel;
    static readonly int[] axisMap = new int[InputCount];
    static readonly bool[] axisInv = new bool[InputCount];
    static readonly int[] axisSens = { 100, 100, 100, 100, 100 };
    const string MapPrefKey = "axis_map_";
    const string InvPrefKey = "axis_inv_";
    const string SensPrefKey = "axis_sens_";

    // laser-clickable channel dropdown + INV toggle + draggable sens slider
    static readonly int[] MapOptions = { 0, 1, 2, 3, 4 };
    readonly Rect[] mapCells = new Rect[InputCount];
    readonly Rect[] invCells = new Rect[InputCount];
    readonly Rect[] sensUpCells = new Rect[InputCount];
    readonly Rect[] sensDownCells = new Rect[InputCount];
    readonly Image[] invBgs = new Image[InputCount];
    readonly Text[] invTexts = new Text[InputCount];
    readonly Text[] sensTexts = new Text[InputCount];
    // hold-to-repeat state for the up/down buttons
    int sensBtnAxis = -1;
    int sensBtnDir;
    float sensHoldStart;
    float sensNextRepeat;

    GameObject dropdown;
    int dropdownAxis = -1;
    Rect dropdownRect;
    readonly Image[] optionBgs = new Image[5];
    readonly Text[] optionTexts = new Text[5];
    Vector3 hoverPoint;
    int hoverFrame = -10;
    const float CellX = 150f + BarWidth + 130f;   // 700
    const float CellW = 170f;
    const float InvX = CellX + CellW + 20f;       // 890
    const float InvW = 100f;
    const float SensX = InvX + InvW + 20f;        // 1010
    const float SensBtnW = 55f;
    const float SensTextW = 130f;
    const float SensMinusX = SensX;
    const float SensTextX = SensX + SensBtnW + 5f;
    const float SensPlusX = SensTextX + SensTextW + 5f;
    const float RowH = 44f;

    // video screen orientation: quarter-turn rotation + mirror flips
    Rect rotCell, flipXCell, flipYCell;
    Text rotText;
    Image flipXBg, flipYBg;
    Text flipXText, flipYText;
    static int screenRot;      // 0..3 quarter turns (shared between instances)
    static bool flipX, flipY;
    static bool orientationApplied;
    const string RotPrefKey = "screen_rot";
    const string FlipXPrefKey = "screen_flipx";
    const string FlipYPrefKey = "screen_flipy";

    // IP editor state
    TouchScreenKeyboard keyboard;        // Quest system keyboard (device)
    string ipError;
    float ipErrorUntil;
    bool editing;                        // thumbstick fallback (editor play mode)
    int octetIndex;
    readonly int[] octets = new int[4];
    bool prevA, prevB;
    float nextStickX, nextStickY;

    void Start()
    {
        stream = GetComponent<MjpegTexture>();
        servo = GetComponent<ServoClient>();
        if (servo == null)
            servo = gameObject.AddComponent<ServoClient>();
        for (int i = 0; i < InputCount; i++)
        {
            int m = PlayerPrefs.GetInt(MapPrefKey + i, 0);
            // migrate old format where a negative channel meant inverted
            axisMap[i] = Mathf.Abs(m);
            axisInv[i] = PlayerPrefs.GetInt(InvPrefKey + i, m < 0 ? 1 : 0) != 0;
            axisSens[i] = Mathf.Clamp(PlayerPrefs.GetInt(SensPrefKey + i, 100), 0, 100);
        }
        // restore screen orientation (only one panel instance applies it)
        if (!orientationApplied)
        {
            orientationApplied = true;
            screenRot = PlayerPrefs.GetInt(RotPrefKey, 0) & 3;
            flipX = PlayerPrefs.GetInt(FlipXPrefKey, 0) != 0;
            flipY = PlayerPrefs.GetInt(FlipYPrefKey, 0) != 0;
            if (screenRot != 0)
                transform.Rotate(0f, screenRot * 90f, 0f, Space.Self);
            ApplyFlips();
        }

        BuildPanel();
        StartCoroutine(PositionPanel());

        // Slab body behind the video screen: the Plane primitive is 10x10 in
        // local units with its visible face along +Y, so the box sits at -Y.
        // World thickness = 0.3 local * 0.5 parent scale = 0.15 m.
        if (transform.Find("PanelBody") == null)
            AddSlab(transform, new Vector3(0f, -0.17f, 0f), new Vector3(10.3f, 0.3f, 10.3f));
    }

    // ------------------------------------------------------------- slabs --

    static Material slabMaterial;

    static Material SlabMaterial()
    {
        if (slabMaterial == null)
        {
            // Copy of the default canvas material (UI/Default): guaranteed in
            // every build and stereo-proven, unlike URP Lit which strips.
            slabMaterial = new Material(Canvas.GetDefaultCanvasMaterial());
            slabMaterial.color = new Color(0.07f, 0.07f, 0.09f, 1f);
        }
        return slabMaterial;
    }

    static void AddSlab(Transform parent, Vector3 localPos, Vector3 localScale)
    {
        var slab = GameObject.CreatePrimitive(PrimitiveType.Cube);
        slab.name = "PanelBody";
        Destroy(slab.GetComponent<Collider>());   // never intercept the laser
        slab.transform.SetParent(parent, false);
        slab.transform.localPosition = localPos;
        slab.transform.localScale = localScale;
        slab.GetComponent<MeshRenderer>().sharedMaterial = SlabMaterial();
    }

    // ---------------------------------------------------------------- UI --

    void BuildPanel()
    {
        var canvasGO = new GameObject("StatusPanel");
        var canvas = canvasGO.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        var rt = canvas.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(RefWidth, RefHeight);
        canvasGO.transform.localScale = Vector3.one * (panelWidth / RefWidth);

        // Ray-grabbable: give the panel a collider matching its rect.
        var grabCollider = canvasGO.AddComponent<BoxCollider>();
        grabCollider.size = new Vector3(RefWidth, RefHeight, 10f);
        canvasGO.AddComponent<GrabbablePanel>();

        // Laser clicks (channel dropdowns) are routed through this proxy.
        var proxy = canvasGO.AddComponent<LaserUiProxy>();
        proxy.owner = this;

        // Slab body behind the status panel. Canvas forward (+Z) points away
        // from the viewer, so the box sits at +Z; ~0.11 m thick at panel scale.
        AddSlab(canvasGO.transform, new Vector3(0f, 0f, 28f),
            new Vector3(RefWidth + 40f, RefHeight + 40f, 44f));

        // The video screen this panel belongs to is grabbable too (it already
        // has a MeshCollider from the Plane primitive), and corner-resizable.
        if (GetComponent<GrabbablePanel>() == null)
            gameObject.AddComponent<GrabbablePanel>();
        if (GetComponent<ResizablePanel>() == null)
            gameObject.AddComponent<ResizablePanel>();

        var bg = MakeImage(canvasGO.transform, "BG", new Color(0f, 0f, 0f, 0.6f));
        Stretch(bg.rectTransform, Vector2.zero, Vector2.zero);

        statusText = MakeText(canvasGO.transform, "Status", 40, TextAnchor.MiddleLeft);
        Place(statusText.rectTransform, 40f, RefHeight - 74f, RefWidth - 80f, 54f);

        float y = RefHeight - 140f;
        for (int i = 0; i < InputCount; i++)
        {
            var label = MakeText(canvasGO.transform, "Label" + i, 32, TextAnchor.MiddleLeft);
            label.text = AxisNames[i];
            label.color = i == WheelIndex ? new Color(0.5f, 1f, 0.5f)
                : i < 2 ? new Color(0.33f, 0.8f, 1f) : new Color(1f, 0.6f, 0.33f);
            Place(label.rectTransform, 40f, y, 110f, 44f);

            var barBg = MakeImage(canvasGO.transform, "BarBg" + i, new Color(1f, 1f, 1f, 0.12f));
            Place(barBg.rectTransform, 150f, y + (44f - BarHeight) * 0.5f, BarWidth, BarHeight);

            var fill = MakeImage(barBg.transform, "Fill", label.color);
            fill.rectTransform.anchorMin = Vector2.zero;
            fill.rectTransform.anchorMax = new Vector2(0f, 1f);
            fill.rectTransform.pivot = new Vector2(0f, 0.5f);
            fill.rectTransform.offsetMin = Vector2.zero;
            fill.rectTransform.sizeDelta = new Vector2(BarWidth * 0.5f, 0f);
            fills[i] = fill.rectTransform;

            // centre tick at 128
            var tick = MakeImage(barBg.transform, "Tick", new Color(1f, 1f, 1f, 0.5f));
            tick.rectTransform.anchorMin = new Vector2(0.5f, 0f);
            tick.rectTransform.anchorMax = new Vector2(0.5f, 1f);
            tick.rectTransform.sizeDelta = new Vector2(3f, 0f);
            tick.rectTransform.anchoredPosition = Vector2.zero;

            axisValues[i] = MakeText(canvasGO.transform, "Value" + i, 36, TextAnchor.MiddleRight);
            Place(axisValues[i].rectTransform, 150f + BarWidth + 20f, y, 100f, 44f);

            // clickable channel cell (dropdown button look)
            var cellBg = MakeImage(canvasGO.transform, "MapCell" + i, new Color(1f, 1f, 1f, 0.1f));
            Place(cellBg.rectTransform, CellX, y, CellW, RowH);
            mapCells[i] = new Rect(CellX, y, CellW, RowH);

            mapTexts[i] = MakeText(canvasGO.transform, "Map" + i, 34, TextAnchor.MiddleLeft);
            Place(mapTexts[i].rectTransform, CellX + 14f, y, CellW - 28f, RowH);

            // INV toggle
            invBgs[i] = MakeImage(canvasGO.transform, "InvCell" + i, new Color(1f, 1f, 1f, 0.1f));
            Place(invBgs[i].rectTransform, InvX, y, InvW, RowH);
            invCells[i] = new Rect(InvX, y, InvW, RowH);
            invTexts[i] = MakeText(canvasGO.transform, "Inv" + i, 34, TextAnchor.MiddleCenter);
            Place(invTexts[i].rectTransform, InvX, y, InvW, RowH);
            invTexts[i].text = "INV";

            // sensitivity: [-] box, % value, [+] box
            var downBg = MakeImage(canvasGO.transform, "SensDown" + i, new Color(1f, 1f, 1f, 0.12f));
            Place(downBg.rectTransform, SensMinusX, y, SensBtnW, RowH);
            sensDownCells[i] = new Rect(SensMinusX, y, SensBtnW, RowH);
            var downText = MakeText(canvasGO.transform, "SensDownT" + i, 34, TextAnchor.MiddleCenter);
            Place(downText.rectTransform, SensMinusX, y, SensBtnW, RowH);
            downText.text = "-";

            var sensBg = MakeImage(canvasGO.transform, "SensBg" + i, new Color(1f, 1f, 1f, 0.06f));
            Place(sensBg.rectTransform, SensTextX, y, SensTextW, RowH);
            sensTexts[i] = MakeText(canvasGO.transform, "Sens" + i, 30, TextAnchor.MiddleCenter);
            Place(sensTexts[i].rectTransform, SensTextX, y, SensTextW, RowH);

            var upBg = MakeImage(canvasGO.transform, "SensUp" + i, new Color(1f, 1f, 1f, 0.12f));
            Place(upBg.rectTransform, SensPlusX, y, SensBtnW, RowH);
            sensUpCells[i] = new Rect(SensPlusX, y, SensBtnW, RowH);
            var upText = MakeText(canvasGO.transform, "SensUpT" + i, 34, TextAnchor.MiddleCenter);
            Place(upText.rectTransform, SensPlusX, y, SensBtnW, RowH);
            upText.text = "+";

            y -= 64f;
        }

        ipText = MakeText(canvasGO.transform, "Ip", 38, TextAnchor.MiddleLeft);
        Place(ipText.rectTransform, 40f, 66f, RefWidth - 80f, 48f);

        // video screen orientation: [ROT n°] [FLIP X] [FLIP Y]
        var rotBg = MakeImage(canvasGO.transform, "RotBtn", new Color(1f, 1f, 1f, 0.12f));
        Place(rotBg.rectTransform, 920f, 68f, 110f, 44f);
        rotCell = new Rect(920f, 68f, 110f, 44f);
        rotText = MakeText(canvasGO.transform, "RotT", 28, TextAnchor.MiddleCenter);
        Place(rotText.rectTransform, 920f, 68f, 110f, 44f);

        flipXBg = MakeImage(canvasGO.transform, "FlipXBtn", new Color(1f, 1f, 1f, 0.12f));
        Place(flipXBg.rectTransform, 1040f, 68f, 105f, 44f);
        flipXCell = new Rect(1040f, 68f, 105f, 44f);
        flipXText = MakeText(canvasGO.transform, "FlipXT", 28, TextAnchor.MiddleCenter);
        Place(flipXText.rectTransform, 1040f, 68f, 105f, 44f);
        flipXText.text = "FLIP X";

        flipYBg = MakeImage(canvasGO.transform, "FlipYBtn", new Color(1f, 1f, 1f, 0.12f));
        Place(flipYBg.rectTransform, 1155f, 68f, 105f, 44f);
        flipYCell = new Rect(1155f, 68f, 105f, 44f);
        flipYText = MakeText(canvasGO.transform, "FlipYT", 28, TextAnchor.MiddleCenter);
        Place(flipYText.rectTransform, 1155f, 68f, 105f, 44f);
        flipYText.text = "FLIP Y";


        hintText = MakeText(canvasGO.transform, "Hint", 26, TextAnchor.MiddleLeft);
        hintText.color = new Color(1f, 1f, 1f, 0.4f);
        Place(hintText.rectTransform, 40f, 18f, RefWidth - 80f, 40f);

        panel = canvasGO.transform;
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

    Text MakeText(Transform parent, string name, int size, TextAnchor anchor)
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

    static void Stretch(RectTransform rt, Vector2 offsetMin, Vector2 offsetMax)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = offsetMin;
        rt.offsetMax = offsetMax;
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

    // Place the panel to the player's left, standing upright and turned to
    // face them. Runs shortly after start so head tracking has settled;
    // afterwards the player can still grab and move it anywhere.
    System.Collections.IEnumerator PositionPanel()
    {
        // after StartAtDriverSeat's teleport (0.5 s) so the panel lands
        // relative to where the player actually ends up
        yield return new WaitForSeconds(1.2f);
        if (panel == null)
            yield break;

        // Manual placement: mount on a scene GameObject you position in the editor
        // (and it follows that object). Overrides all auto-placement below.
        if (mountPoint != null)
        {
            panel.SetParent(mountPoint, false);
            panel.localPosition = Vector3.zero;
            panel.localRotation = Quaternion.identity;
            yield break;
        }

        // dash mode: mount in the car above the steering wheel, leaning back
        // so its face points up toward the driver, and ride with the car
        if (isDashPanel)
        {
            GameObject wheelGo = GameObject.Find("SteeringWheel");
            if (wheelGo != null)
            {
                Transform car = wheelGo.transform.root;
                panel.position = wheelGo.transform.position + car.rotation * dashOffset;
                panel.rotation = Quaternion.LookRotation(car.forward, Vector3.up)
                    * Quaternion.Euler(dashTilt, 0f, 0f);
                panel.SetParent(car, true);
            }
            yield break;
        }

        // Anchor mode: sit right in front of a target object (e.g. the servers),
        // at eye height, facing the player. Assign `anchor`, or auto-find "Server Set".
        var camA = Camera.main;
        Transform placeAt = anchor;
        if (placeAt == null)
        {
            // Auto-pick the "Server Set" furthest to the player's LEFT.
            Vector3 leftDir = camA != null ? -camA.transform.right : Vector3.left;
            leftDir.y = 0f;
            Vector3 eye = camA != null ? camA.transform.position : Vector3.zero;
            float bestDot = float.NegativeInfinity;
            foreach (var go in GameObject.FindObjectsByType<GameObject>(FindObjectsSortMode.None))
            {
                if (!go.name.StartsWith("Server Set")) continue;
                float d = Vector3.Dot(go.transform.position - eye, leftDir);
                if (d > bestDot) { bestDot = d; placeAt = go.transform; }
            }
        }
        if (placeAt != null)
        {
            // Combined bounds of the whole rack.
            Bounds b = new Bounds(placeAt.position, Vector3.zero);
            var rends = placeAt.GetComponentsInChildren<Renderer>();
            if (rends.Length > 0)
            {
                b = rends[0].bounds;
                for (int i = 1; i < rends.Length; i++) b.Encapsulate(rends[i].bounds);
            }
            Vector3 c = b.center, ext = b.extents;

            // Front of the rack = the model's forward axis (flip if it's the back).
            Vector3 dir = flipFront ? -placeAt.forward : placeAt.forward;
            dir.y = 0f;
            if (dir.sqrMagnitude < 1e-4f)
            {
                Vector3 toCam = (camA != null ? camA.transform.position : c + Vector3.back) - c;
                toCam.y = 0f;
                dir = toCam.sqrMagnitude > 1e-4f ? toCam : Vector3.back;
            }
            dir.Normalize();

            // Line up with the front face (reach = centre->face), then out by anchorFront.
            float reach = Mathf.Abs(dir.x) * ext.x + Mathf.Abs(dir.z) * ext.z;
            Vector3 aPos = c + dir * (reach + anchorFront);
            aPos += Vector3.Cross(Vector3.up, -dir).normalized * rightShift;  // slide right(+)/left(-)
            aPos.y = camA != null ? camA.transform.position.y : c.y;   // eye height
            panel.position = aPos;
            // +Z faces the viewer in front; yawOffset turns it, rollDeg rolls it about Z.
            panel.rotation = Quaternion.LookRotation(-dir, Vector3.up)
                * Quaternion.Euler(0f, yawOffset, 0f)
                * Quaternion.Euler(0f, 0f, rollDeg);
            yield break;
        }

        Transform headT = Camera.main != null ? Camera.main.transform : transform;
        Vector3 left = -headT.right;
        left.y = 0f;
        if (left.sqrMagnitude < 1e-4f)
            left = Vector3.left;
        left.Normalize();

        Vector3 pos;
        var screen = GetComponent<Renderer>();
        if (screen != null)
        {
            // Tuck the panel against the main screen's LEFT edge, centred on the
            // screen's height and depth.
            Bounds sb = screen.bounds;
            pos = sb.center;                                  // screen centre (y, z)
            pos.x = left.x <= 0f ? sb.min.x : sb.max.x;       // the edge on the player's left
            pos += left * (panelWidth * 0.5f + 0.08f);        // step out by half a panel + a gap
        }
        else
        {
            // Fallback: no screen renderer — place relative to the player.
            pos = headT.position + left * sideDistance;
            pos.y = panelHeight;
        }

        // canvas reads correctly when its forward points away from the viewer
        Vector3 facing = pos - headT.position;
        facing.y = 0f;
        if (facing.sqrMagnitude < 1e-4f)
            facing = Vector3.left;

        panel.position = pos;
        panel.rotation = Quaternion.LookRotation(facing.normalized, Vector3.up);
    }

    // ------------------------------------------------------------- update --

    void LateUpdate()
    {
        if (panel == null)
            return;

        bool leftOk, rightOk;
        Vector2 left = ReadStick(XRNode.LeftHand, out leftOk);
        Vector2 right = ReadStick(XRNode.RightHand, out rightOk);

        // the wheel is installed at runtime; find it once it exists
        if (wheel == null)
            wheel = FindObjectOfType<SteeringWheel>();
        bool wheelOk = wheel != null;
        float wheelVal = wheelOk ? wheel.NormalizedAngle : 0f;

        // per input: apply invert + sensitivity, show it, and send it if mapped
        float[] axes = { left.x, left.y, right.x, right.y, wheelVal };
        bool[] axisOk = { leftOk, leftOk, rightOk, rightOk, wheelOk };
        bool anyMapped = false;
        for (int i = 0; i < InputCount; i++)
        {
            float a = axisInv[i] ? -axes[i] : axes[i];
            int value = ToChannel(a * axisSens[i] * 0.01f);
            UpdateSlider(i, axisOk[i] ? value : 128, axisOk[i]);
            if (axisMap[i] != 0 && axisOk[i])
            {
                anyMapped = true;
                servo.SetChannel(axisMap[i] - 1, value);
            }
        }
        servo.SetHost(CurrentHost());

        string servoSeg = ServoStatus(anyMapped);
        statusText.text = string.Format(
            servoSeg == null
                ? "<b>STREAM</b>  {0}    <color=#666666>HUD {2}</color>"
                : "<b>STREAM</b>  {0}    <b>SERVO</b>  {1}    <color=#666666>HUD {2}</color>",
            StreamStatus(), servoSeg, Version);

        UpdateMapTexts();
        UpdateDropdownHover();
        // only the main panel owns the B-button/IP keyboard; the dash mini
        // panel just displays the current address
        if (isDashPanel)
            UpdateIpLine();
        else
            HandleIpEditor(right, rightOk);
    }

    // Returns null when there is nothing worth showing (healthy or unmapped).
    string ServoStatus(bool anyMapped)
    {
        if (anyMapped && !string.IsNullOrEmpty(servo.LastError))
            return "<color=#ff5555>ERROR</color>";
        return null;
    }

    void UpdateSlider(int i, int value, bool connected)
    {
        fills[i].sizeDelta = new Vector2(BarWidth * (value / 255f), 0f);
        axisValues[i].text = connected
            ? value.ToString()
            : "<color=#888888>--</color>";
    }

    /// <summary>RealDriver channel convention: -1..1 stick to 0..255, centre 128.</summary>
    static int ToChannel(float axis)
    {
        return Mathf.Clamp(Mathf.RoundToInt(128f + Mathf.Clamp(axis, -1f, 1f) * 127f), 0, 255);
    }

    string StreamStatus()
    {
        if (stream == null)
            return "<color=#888888>NO SOURCE</color>";
        if (stream.HadError)
            return "<color=#ff5555>ERROR - retrying</color>";
        if (!stream.Connected)
            return "<color=#ffcc33>CONNECTING...</color>";
        if (stream.LastFrameAge > 3f)
            return "<color=#ffcc33>STALLED</color>";
        return string.Format("<color=#55ff55>CONNECTED</color>  {0:0} fps", stream.Fps);
    }

    static Vector2 ReadStick(XRNode node, out bool connected)
    {
        InputDevice device = InputDevices.GetDeviceAtXRNode(node);
        connected = device.isValid;
        Vector2 v = Vector2.zero;
        if (connected)
            device.TryGetFeatureValue(CommonUsages.primary2DAxis, out v);
        return v;
    }

    static bool ReadButton(XRNode node, InputFeatureUsage<bool> usage)
    {
        bool pressed = false;
        InputDevice device = InputDevices.GetDeviceAtXRNode(node);
        if (device.isValid)
            device.TryGetFeatureValue(usage, out pressed);
        return pressed;
    }

    // ------------------------------------------------------ servo mapping --

    /// <summary>True if the world-space point is over a clickable element.</summary>
    public bool UiInteractive(Vector3 world)
    {
        if (panel == null)
            return false;
        if (dropdown != null)
            return true;
        Vector2 p = ToPanelPoint(world);
        if (rotCell.Contains(p) || flipXCell.Contains(p) || flipYCell.Contains(p))
            return true;
        for (int i = 0; i < InputCount; i++)
            if (mapCells[i].Contains(p) || invCells[i].Contains(p)
                || sensUpCells[i].Contains(p) || sensDownCells[i].Contains(p))
                return true;
        return false;
    }

    public void UiHover(Vector3 world)
    {
        hoverPoint = world;
        hoverFrame = Time.frameCount;
    }

    public void UiClick(Vector3 world)
    {
        if (panel == null)
            return;
        Vector2 p = ToPanelPoint(world);

        if (dropdown != null)
        {
            int row = RowAt(p);
            if (row >= 0)
                SelectOption(row);
            CloseDropdown();
            return;
        }

        if (rotCell.Contains(p))
        {
            screenRot = (screenRot + 1) & 3;
            transform.Rotate(0f, 90f, 0f, Space.Self);
            PlayerPrefs.SetInt(RotPrefKey, screenRot);
            PlayerPrefs.Save();
            return;
        }
        if (flipXCell.Contains(p))
        {
            flipX = !flipX;
            ApplyFlips();
            PlayerPrefs.SetInt(FlipXPrefKey, flipX ? 1 : 0);
            PlayerPrefs.Save();
            return;
        }
        if (flipYCell.Contains(p))
        {
            flipY = !flipY;
            ApplyFlips();
            PlayerPrefs.SetInt(FlipYPrefKey, flipY ? 1 : 0);
            PlayerPrefs.Save();
            return;
        }

        for (int i = 0; i < InputCount; i++)
        {
            if (mapCells[i].Contains(p))
            {
                OpenDropdown(i);
                return;
            }
            if (invCells[i].Contains(p))
            {
                axisInv[i] = !axisInv[i];
                SaveMapping();
                return;
            }
            if (sensUpCells[i].Contains(p))
            {
                StartSensStep(i, +1);
                return;
            }
            if (sensDownCells[i].Contains(p))
            {
                StartSensStep(i, -1);
                return;
            }
        }
    }

    void StartSensStep(int axis, int dir)
    {
        sensBtnAxis = axis;
        sensBtnDir = dir;
        sensHoldStart = Time.time;
        sensNextRepeat = Time.time + 0.4f;   // initial repeat delay
        axisSens[axis] = Mathf.Clamp(axisSens[axis] + dir, 0, 100);
    }

    /// <summary>Held trigger after a click: auto-repeat while still on the button.</summary>
    public void UiDrag(Vector3 world)
    {
        if (panel == null)
            return;
        Vector2 p = ToPanelPoint(world);

        if (sensBtnAxis < 0)
            return;

        Rect cell = sensBtnDir > 0 ? sensUpCells[sensBtnAxis] : sensDownCells[sensBtnAxis];
        if (!cell.Contains(p))
            return;   // pointer moved off the button: pause repeating

        if (Time.time >= sensNextRepeat)
        {
            // after 2 s of holding, step in fives for fast travel
            int step = (Time.time - sensHoldStart > 2f ? 5 : 1) * sensBtnDir;
            axisSens[sensBtnAxis] = Mathf.Clamp(axisSens[sensBtnAxis] + step, 0, 100);
            sensNextRepeat = Time.time + 0.08f;
        }
    }

    /// <summary>Trigger released after a click.</summary>
    public void UiRelease()
    {
        if (sensBtnAxis >= 0)
        {
            sensBtnAxis = -1;
            sensBtnDir = 0;
            SaveMapping();
        }
    }

    // Mirror the video by flipping the texture mapping on the screen material.
    void ApplyFlips()
    {
        var r = GetComponent<Renderer>();
        if (r == null)
            return;
        Material m = r.material;
        m.mainTextureScale = new Vector2(flipX ? -1f : 1f, flipY ? -1f : 1f);
        m.mainTextureOffset = new Vector2(flipX ? 1f : 0f, flipY ? 1f : 0f);
    }

    void SaveMapping()
    {
        for (int i = 0; i < InputCount; i++)
        {
            PlayerPrefs.SetInt(MapPrefKey + i, axisMap[i]);
            PlayerPrefs.SetInt(InvPrefKey + i, axisInv[i] ? 1 : 0);
            PlayerPrefs.SetInt(SensPrefKey + i, axisSens[i]);
        }
        PlayerPrefs.Save();
    }

    Vector2 ToPanelPoint(Vector3 world)
    {
        Vector3 l = panel.InverseTransformPoint(world);
        return new Vector2(l.x + RefWidth * 0.5f, l.y + RefHeight * 0.5f);
    }

    void OpenDropdown(int axis)
    {
        CloseDropdown();
        dropdownAxis = axis;

        float h = MapOptions.Length * RowH;
        float top = mapCells[axis].yMax;
        if (top - h < 8f)
            top = h + 8f;
        dropdownRect = new Rect(CellX, top - h, CellW, h);

        dropdown = new GameObject("ChannelDropdown");
        dropdown.transform.SetParent(panel, false);
        var bg = dropdown.AddComponent<Image>();
        bg.color = new Color(0.06f, 0.06f, 0.1f, 0.97f);
        bg.raycastTarget = false;
        Place(bg.rectTransform, dropdownRect.x, dropdownRect.y, dropdownRect.width, dropdownRect.height);

        for (int r = 0; r < MapOptions.Length; r++)
        {
            optionBgs[r] = MakeImage(dropdown.transform, "Row" + r, Color.clear);
            Place(optionBgs[r].rectTransform, 0f, h - (r + 1) * RowH, CellW, RowH);

            optionTexts[r] = MakeText(dropdown.transform, "RowText" + r, 34, TextAnchor.MiddleLeft);
            Place(optionTexts[r].rectTransform, 14f, h - (r + 1) * RowH, CellW - 28f, RowH);
            optionTexts[r].text = MapLabel(MapOptions[r]);
        }
    }

    void CloseDropdown()
    {
        if (dropdown != null)
            Destroy(dropdown);
        dropdown = null;
        dropdownAxis = -1;
    }

    int RowAt(Vector2 p)
    {
        if (!dropdownRect.Contains(p))
            return -1;
        return Mathf.Clamp((int)((dropdownRect.yMax - p.y) / RowH), 0, MapOptions.Length - 1);
    }

    void SelectOption(int row)
    {
        int m = MapOptions[row];
        axisMap[dropdownAxis] = m;
        // a channel can only be driven by one input: steal it if taken
        if (m != 0)
            for (int i = 0; i < InputCount; i++)
                if (i != dropdownAxis && axisMap[i] == m)
                    axisMap[i] = 0;
        SaveMapping();
    }

    void UpdateDropdownHover()
    {
        if (dropdown == null)
            return;
        bool fresh = Time.frameCount - hoverFrame <= 2;
        int hoverRow = fresh ? RowAt(ToPanelPoint(hoverPoint)) : -1;
        for (int r = 0; r < MapOptions.Length; r++)
        {
            optionBgs[r].color = r == hoverRow
                ? new Color(1f, 1f, 1f, 0.18f)
                : Color.clear;
            optionTexts[r].color = MapOptions[r] == axisMap[dropdownAxis]
                ? new Color(1f, 1f, 0.35f)
                : Color.white;
        }
    }

    void UpdateMapTexts()
    {
        for (int i = 0; i < InputCount; i++)
        {
            string label = MapLabel(axisMap[i]);
            mapTexts[i].text = axisMap[i] == 0
                ? string.Format("<color=#777777>{0}</color>", label)
                : label;

            invBgs[i].color = axisInv[i]
                ? new Color(1f, 0.8f, 0.2f, 0.35f)
                : new Color(1f, 1f, 1f, 0.1f);
            invTexts[i].color = axisInv[i]
                ? new Color(1f, 0.9f, 0.4f)
                : new Color(1f, 1f, 1f, 0.45f);

            sensTexts[i].text = axisSens[i] + "%";
            sensTexts[i].color = axisSens[i] == 100
                ? new Color(1f, 1f, 1f, 0.45f)
                : Color.white;
        }

        rotText.text = "ROT " + (screenRot * 90) + "°";
        rotText.color = screenRot == 0 ? new Color(1f, 1f, 1f, 0.45f) : Color.white;
        flipXBg.color = flipX ? new Color(1f, 0.8f, 0.2f, 0.35f) : new Color(1f, 1f, 1f, 0.12f);
        flipXText.color = flipX ? new Color(1f, 0.9f, 0.4f) : new Color(1f, 1f, 1f, 0.45f);
        flipYBg.color = flipY ? new Color(1f, 0.8f, 0.2f, 0.35f) : new Color(1f, 1f, 1f, 0.12f);
        flipYText.color = flipY ? new Color(1f, 0.9f, 0.4f) : new Color(1f, 1f, 1f, 0.45f);
    }

    static string MapLabel(int map)
    {
        return map == 0 ? "--" : "CH" + map;
    }

    // ---------------------------------------------------------- IP editor --

    void HandleIpEditor(Vector2 rightStick, bool rightOk)
    {
        bool a = rightOk && ReadButton(XRNode.RightHand, CommonUsages.primaryButton);
        bool b = rightOk && ReadButton(XRNode.RightHand, CommonUsages.secondaryButton);
        bool aDown = a && !prevA;
        bool bDown = b && !prevB;
        prevA = a;
        prevB = b;

        // On device: B summons the Quest system keyboard.
        if (TouchScreenKeyboard.isSupported)
        {
            HandleSystemKeyboard(bDown);
            UpdateIpLine();
            return;
        }

        // No system keyboard (editor play mode): thumbstick octet editor.
        if (!editing)
        {
            if (bDown)
            {
                ParseCurrentHost();
                octetIndex = 3;
                editing = true;
            }
        }
        else
        {
            if (bDown)                     // cancel
            {
                editing = false;
            }
            else if (aDown)                // save + reconnect
            {
                editing = false;
                if (stream != null)
                    stream.SetHost(string.Format("{0}.{1}.{2}.{3}",
                        octets[0], octets[1], octets[2], octets[3]));
            }
            else
            {
                // stick left/right: choose octet (debounced)
                if (Mathf.Abs(rightStick.x) > 0.6f && Time.time >= nextStickX)
                {
                    octetIndex = Mathf.Clamp(octetIndex + (rightStick.x > 0f ? 1 : -1), 0, 3);
                    nextStickX = Time.time + 0.3f;
                }
                else if (Mathf.Abs(rightStick.x) <= 0.6f)
                {
                    nextStickX = 0f;
                }

                // stick up/down: change octet (repeats while held)
                if (Mathf.Abs(rightStick.y) > 0.6f && Time.time >= nextStickY)
                {
                    int delta = rightStick.y > 0f ? 1 : -1;
                    octets[octetIndex] = (octets[octetIndex] + delta + 256) % 256;
                    nextStickY = Time.time + (nextStickY == 0f ? 0.35f : 0.09f);
                }
                else if (Mathf.Abs(rightStick.y) <= 0.6f)
                {
                    nextStickY = 0f;
                }
            }
        }

        UpdateIpLine();
    }

    void HandleSystemKeyboard(bool openRequested)
    {
        if (keyboard == null)
        {
            if (openRequested)
                keyboard = TouchScreenKeyboard.Open(CurrentHost(), TouchScreenKeyboardType.URL,
                    false, false, false, false, "Camera IP address");
            return;
        }

        switch (keyboard.status)
        {
            case TouchScreenKeyboard.Status.Done:
                string host;
                if (TryParseIp(keyboard.text, out host))
                {
                    if (stream != null)
                        stream.SetHost(host);
                }
                else
                {
                    ipError = "not a valid IP: \"" + keyboard.text.Trim() + "\"";
                    ipErrorUntil = Time.time + 4f;
                }
                keyboard = null;
                break;
            case TouchScreenKeyboard.Status.Canceled:
            case TouchScreenKeyboard.Status.LostFocus:
                keyboard = null;
                break;
        }
    }

    string CurrentHost()
    {
        try { return new Uri(stream.streamAddress).Host; }
        catch (Exception) { return "192.168.4.1"; }
    }

    static bool TryParseIp(string text, out string host)
    {
        host = null;
        if (string.IsNullOrEmpty(text))
            return false;
        string[] parts = text.Trim().Split('.');
        if (parts.Length != 4)
            return false;
        var nums = new int[4];
        for (int i = 0; i < 4; i++)
        {
            int n;
            if (!int.TryParse(parts[i].Trim(), out n) || n < 0 || n > 255)
                return false;
            nums[i] = n;
        }
        host = string.Format("{0}.{1}.{2}.{3}", nums[0], nums[1], nums[2], nums[3]);
        return true;
    }

    void ParseCurrentHost()
    {
        octets[0] = 192; octets[1] = 168; octets[2] = 4; octets[3] = 1;
        if (stream == null)
            return;
        try
        {
            string[] parts = new Uri(stream.streamAddress).Host.Split('.');
            if (parts.Length == 4)
                for (int i = 0; i < 4; i++)
                    octets[i] = Mathf.Clamp(int.Parse(parts[i]), 0, 255);
        }
        catch (Exception) { }
    }

    void UpdateIpLine()
    {
        if (keyboard != null && keyboard.status == TouchScreenKeyboard.Status.Visible)
        {
            ipText.text = string.Format("<b>IP</b>  <color=#ffff55>{0}</color>  <color=#ffff55>TYPING...</color>",
                keyboard.text);
            hintText.text = "type the camera IP on the keyboard, then press enter";
        }
        else if (Time.time < ipErrorUntil)
        {
            string address = stream != null ? stream.streamAddress : "";
            ipText.text = string.Format("<b>IP</b>  <color=#aaaaaa>{0}</color>  <color=#ff5555>{1}</color>",
                address, ipError);
            hintText.text = "press B on the right controller to try again";
        }
        else if (editing)
        {
            string line = "<b>IP</b>  ";
            for (int i = 0; i < 4; i++)
            {
                line += i == octetIndex
                    ? string.Format("<color=#ffff55><b>{0}</b></color>", octets[i])
                    : octets[i].ToString();
                if (i < 3) line += ".";
            }
            ipText.text = line + "  <color=#ffff55>EDITING</color>";
            hintText.text = "stick left/right: pick octet    stick up/down: change    A: save + reconnect    B: cancel";
        }
        else
        {
            string address = stream != null ? stream.streamAddress : "";
            ipText.text = string.Format("<b>IP</b>  <color=#aaaaaa>{0}</color>", address);
            hintText.text = TouchScreenKeyboard.isSupported
                ? "B (right): type a new IP        laser + trigger on a channel box: map servos"
                : "B (right): edit the IP        laser + trigger on a channel box: map servos";
        }
    }
}

/// <summary>
/// Sits on the panel's collider object; PanelGrabber routes laser hovers and
/// trigger clicks here so UI clicks win over grabbing.
/// </summary>
/// Implemented by any world-space panel that wants laser + trigger UI clicks
/// routed to it by PanelGrabber (via LaserUiProxy). StatusPanel and JukeboxPanel
/// both implement this.
public interface ILaserUi
{
    bool UiInteractive(Vector3 world);
    void UiHover(Vector3 world);
    void UiClick(Vector3 world);
    void UiDrag(Vector3 world);
    void UiRelease();
}

public class LaserUiProxy : MonoBehaviour
{
    public ILaserUi owner;

    public bool Interactive(Vector3 worldPoint)
    {
        return owner != null && owner.UiInteractive(worldPoint);
    }

    public void Hover(Vector3 worldPoint)
    {
        if (owner != null)
            owner.UiHover(worldPoint);
    }

    public void Click(Vector3 worldPoint)
    {
        if (owner != null)
            owner.UiClick(worldPoint);
    }

    public void Drag(Vector3 worldPoint)
    {
        if (owner != null)
            owner.UiDrag(worldPoint);
    }

    public void Release()
    {
        if (owner != null)
            owner.UiRelease();
    }
}
