using UnityEngine;
using UnityEngine.XR;

/// <summary>
/// Point-and-grab for panels: each controller shows a laser; while it points
/// at a GrabbablePanel, holding the trigger grabs it, and the panel then
/// follows the hand's position and rotation until the trigger is released.
/// Attach to the camera rig root ([BuildingBlock] Camera Rig).
/// </summary>
public class PanelGrabber : MonoBehaviour
{
    [Tooltip("Maximum grab distance in meters.")]
    public float maxDistance = 20f;

    [Tooltip("Laser length when not pointing at anything, meters.")]
    public float idleLaserLength = 3f;

    class Hand
    {
        public XRNode node;
        public string anchorName;
        public Transform anchor;
        public LineRenderer laser;
        public Transform held;
        public Matrix4x4 grabOffset;
        public bool prevTrigger;
        public LaserUiProxy uiDrag;
        public ResizablePanel resizing;
        public SteeringWheel wheel;
    }

    readonly Hand[] hands =
    {
        new Hand { node = XRNode.LeftHand, anchorName = "LeftControllerAnchor" },
        new Hand { node = XRNode.RightHand, anchorName = "RightControllerAnchor" },
    };

    static readonly Color IdleColor = new Color(1f, 1f, 1f, 0.25f);
    static readonly Color HoverColor = new Color(1f, 1f, 0.3f, 0.9f);
    static readonly Color HeldColor = new Color(0.3f, 1f, 0.5f, 0.9f);
    static readonly Color ResizeColor = new Color(0.3f, 0.9f, 1f, 0.9f);

    void Update()
    {
        foreach (var h in hands)
            UpdateHand(h);
    }

    void UpdateHand(Hand h)
    {
        if (h.anchor == null)
        {
            var go = GameObject.Find(h.anchorName);
            if (go == null)
                return;
            h.anchor = go.transform;
            h.laser = BuildLaser(h.anchor);
        }

        bool trigger = ReadButton(h.node, CommonUsages.triggerButton);
        // trigger + grip together is the camera rotate/pan gesture
        // (PlayerLocomotion), so it must not start grabs or clicks here
        bool triggerDown = trigger && !h.prevTrigger
            && !ReadButton(h.node, CommonUsages.gripButton);
        h.prevTrigger = trigger;

        // Active UI drag (e.g. sensitivity slider) keeps priority while held.
        if (h.uiDrag != null)
        {
            if (!trigger)
            {
                h.uiDrag.Release();
                h.uiDrag = null;
            }
            else
            {
                RaycastHit dragHit;
                if (Physics.Raycast(h.anchor.position, h.anchor.forward, out dragHit, maxDistance)
                    && dragHit.collider.GetComponent<LaserUiProxy>() == h.uiDrag)
                {
                    h.uiDrag.Drag(dragHit.point);
                    SetLaser(h, dragHit.distance, HoverColor);
                }
                else
                {
                    SetLaser(h, idleLaserLength, HoverColor);
                }
                return;
            }
        }

        // Active steering-wheel turn keeps priority while the trigger is held.
        if (h.wheel != null)
        {
            if (!trigger)
            {
                h.wheel.EndTurn();
                h.wheel = null;
            }
            else
            {
                var ray = new Ray(h.anchor.position, h.anchor.forward);
                h.wheel.UpdateTurn(ray);
                float len = Vector3.Distance(h.anchor.position, h.wheel.transform.position);
                SetLaser(h, len, HeldColor);
                return;
            }
        }

        // Active corner resize keeps priority while the trigger is held.
        if (h.resizing != null)
        {
            if (!trigger)
            {
                h.resizing.EndResize();
                h.resizing = null;
            }
            else
            {
                var surface = new Plane(h.resizing.transform.up, h.resizing.transform.position);
                var ray = new Ray(h.anchor.position, h.anchor.forward);
                float enter;
                if (surface.Raycast(ray, out enter) && enter <= maxDistance * 2f)
                {
                    Vector3 point = ray.GetPoint(enter);
                    h.resizing.UpdateResize(point);
                    SetLaser(h, enter, ResizeColor);
                }
                else
                {
                    SetLaser(h, idleLaserLength, ResizeColor);
                }
                return;
            }
        }

        if (h.held != null)
        {
            if (!trigger)
            {
                h.held = null;
            }
            else
            {
                Matrix4x4 m = h.anchor.localToWorldMatrix * h.grabOffset;
                h.held.SetPositionAndRotation(m.GetColumn(3), m.rotation);
                SetLaser(h, Vector3.Distance(h.anchor.position, h.held.position), HeldColor);
                return;
            }
        }

        // Not holding: hover test.
        GrabbablePanel target = null;
        float laserLen = idleLaserLength;
        RaycastHit hit;
        if (Physics.Raycast(h.anchor.position, h.anchor.forward, out hit, maxDistance))
        {
            // UI elements (channel dropdowns) win over grabbing.
            var ui = hit.collider.GetComponent<LaserUiProxy>();
            if (ui != null && ui.Interactive(hit.point))
            {
                ui.Hover(hit.point);
                SetLaser(h, hit.distance, HoverColor);
                if (triggerDown)
                {
                    ui.Click(hit.point);
                    h.uiDrag = ui;
                }
                return;
            }

            // Steering wheel: grab-and-turn.
            var sw = hit.collider.GetComponent<SteeringWheel>();
            if (sw != null)
            {
                SetLaser(h, hit.distance, HoverColor);
                if (triggerDown)
                {
                    var ray = new Ray(h.anchor.position, h.anchor.forward);
                    if (sw.BeginTurn(ray))
                        h.wheel = sw;
                }
                return;
            }

            // Corner handle cubes win over body-grabbing.
            var handle = hit.collider.GetComponent<CornerHandle>();
            if (handle != null && handle.owner != null)
            {
                handle.Hover();
                SetLaser(h, hit.distance, ResizeColor);
                if (triggerDown)
                {
                    handle.owner.BeginResize(handle);
                    h.resizing = handle.owner;
                }
                return;
            }

            target = hit.collider.GetComponentInParent<GrabbablePanel>();
            if (target != null)
                laserLen = hit.distance;
        }

        if (target != null && HeldByOtherHand(h, target.transform))
            target = null;

        SetLaser(h, laserLen, target != null ? HoverColor : IdleColor);

        if (triggerDown && target != null)
        {
            h.held = target.transform;
            h.grabOffset = h.anchor.worldToLocalMatrix * h.held.localToWorldMatrix;
        }
    }

    bool HeldByOtherHand(Hand h, Transform t)
    {
        foreach (var other in hands)
            if (other != h && other.held == t)
                return true;
        return false;
    }

    static LineRenderer BuildLaser(Transform anchor)
    {
        var go = new GameObject("PanelLaser");
        go.transform.SetParent(anchor, false);
        var lr = go.AddComponent<LineRenderer>();
        lr.useWorldSpace = false;
        lr.positionCount = 2;
        lr.SetPosition(0, Vector3.zero);
        lr.SetPosition(1, Vector3.forward * 3f);
        lr.startWidth = 0.004f;
        lr.endWidth = 0.002f;
        // Canvas default material uses UI/Default: always in builds, stereo-safe.
        lr.material = Canvas.GetDefaultCanvasMaterial();
        lr.startColor = IdleColor;
        lr.endColor = IdleColor;
        return lr;
    }

    static void SetLaser(Hand h, float length, Color color)
    {
        if (h.laser == null)
            return;
        h.laser.SetPosition(1, Vector3.forward * length);
        h.laser.startColor = color;
        h.laser.endColor = color;
    }

    static bool ReadButton(XRNode node, InputFeatureUsage<bool> usage)
    {
        bool pressed = false;
        InputDevice device = InputDevices.GetDeviceAtXRNode(node);
        if (device.isValid)
            device.TryGetFeatureValue(usage, out pressed);
        return pressed;
    }
}
