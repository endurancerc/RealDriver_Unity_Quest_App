using UnityEngine;
using UnityEngine.XR;

/// <summary>
/// Camera rig movement, all relative to where the player is looking.
/// Left controller:
///   grip + stick            = walk horizontally (height never changes)
///   grip + trigger + stick  = rotate the view (left/right = yaw, up/down = pitch)
/// Right controller:
///   grip + trigger + stick  = pan the view (left/right = strafe, up/down = elevate)
/// Attach to the camera rig root ([BuildingBlock] Camera Rig).
/// </summary>
public class PlayerLocomotion : MonoBehaviour
{
    [Tooltip("Walk / pan speed in meters per second at full stick deflection.")]
    public float speed = 2f;

    [Tooltip("Stick deflections smaller than this are ignored.")]
    public float deadzone = 0.15f;

    [Tooltip("Require the left grip to be held for the stick to move the player.")]
    public bool requireGrip = true;

    [Tooltip("View rotation speed in degrees per second at full stick deflection.")]
    public float rotateSpeed = 60f;

    void Update()
    {
        Transform head = Camera.main != null ? Camera.main.transform : transform;

        InputDevice left = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
        if (left.isValid)
        {
            Vector2 stick = ReadStick(left);
            if (stick.magnitude >= deadzone)
            {
                bool grip = ReadBool(left, CommonUsages.gripButton);
                bool trigger = ReadBool(left, CommonUsages.triggerButton);
                if (grip && trigger)
                    RotateView(head, stick);
                else if (grip || !requireGrip)
                    Walk(head, stick);
            }
        }

        InputDevice right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
        if (right.isValid)
        {
            Vector2 stick = ReadStick(right);
            if (stick.magnitude >= deadzone
                && ReadBool(right, CommonUsages.gripButton)
                && ReadBool(right, CommonUsages.triggerButton))
                PanView(head, stick);
        }
    }

    void Walk(Transform head, Vector2 stick)
    {
        Vector3 forward = head.forward;
        forward.y = 0f;
        Vector3 right = head.right;
        right.y = 0f;
        if (forward.sqrMagnitude < 1e-4f)
            return;

        Vector3 move = forward.normalized * stick.y + right.normalized * stick.x;
        transform.position += move * (speed * Time.deltaTime);
    }

    // Rotate the rig around the head so the view pivots in place:
    // stick left/right = yaw, stick up/down = pitch.
    void RotateView(Transform head, Vector2 stick)
    {
        float step = rotateSpeed * Time.deltaTime;
        if (Mathf.Abs(stick.x) > 0f)
            transform.RotateAround(head.position, Vector3.up, stick.x * step);
        if (Mathf.Abs(stick.y) > 0f)
            transform.RotateAround(head.position, head.right, -stick.y * step);
    }

    // Shift the view without turning: stick left/right = strafe,
    // stick up/down = raise/lower.
    void PanView(Transform head, Vector2 stick)
    {
        Vector3 right = head.right;
        right.y = 0f;
        if (right.sqrMagnitude < 1e-4f)
            right = Vector3.right;

        Vector3 move = right.normalized * stick.x + Vector3.up * stick.y;
        transform.position += move * (speed * Time.deltaTime);
    }

    static Vector2 ReadStick(InputDevice device)
    {
        Vector2 v;
        return device.TryGetFeatureValue(CommonUsages.primary2DAxis, out v) ? v : Vector2.zero;
    }

    static bool ReadBool(InputDevice device, InputFeatureUsage<bool> usage)
    {
        bool b;
        return device.TryGetFeatureValue(usage, out b) && b;
    }
}
