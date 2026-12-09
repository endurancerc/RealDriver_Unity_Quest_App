using UnityEngine;

/// <summary>
/// Makes an object grabbable-and-turnable with the laser: point at it, hold the
/// trigger, and sweep the laser around the wheel's face to spin it about its
/// column axis. Added at runtime by SteeringWheelInstaller, which also gives it
/// a MeshCollider so the laser can hit it.
/// </summary>
public class SteeringWheel : MonoBehaviour
{
    [Tooltip("Local axis the wheel spins about. Zero = auto-detect from mesh (thin axis of the disc).")]
    public Vector3 spinAxisLocal = Vector3.zero;

    [Tooltip("Maximum turn from centre in degrees (each direction).")]
    public float maxAngle = 450f;

    Vector3 axisWorld;
    Vector3 basisU, basisV;
    float lastPointerAngle;
    float totalAngle;
    bool turning;

    /// <summary>Current turn as -1..1 over the full lock range (0 = centred).</summary>
    public float NormalizedAngle
    {
        get { return maxAngle > 0f ? Mathf.Clamp(totalAngle / maxAngle, -1f, 1f) : 0f; }
    }

    void Awake()
    {
        if (spinAxisLocal == Vector3.zero)
            spinAxisLocal = AutoSpinAxis();
    }

    // The wheel is a thin disc: its normal is the local axis with the smallest
    // mesh extent, which is the axis it should spin around.
    Vector3 AutoSpinAxis()
    {
        var mf = GetComponent<MeshFilter>();
        if (mf == null || mf.sharedMesh == null)
            return Vector3.up;
        Vector3 e = mf.sharedMesh.bounds.size;
        if (e.x <= e.y && e.x <= e.z) return Vector3.right;
        if (e.y <= e.x && e.y <= e.z) return Vector3.up;
        return Vector3.forward;
    }

    public bool BeginTurn(Ray ray)
    {
        axisWorld = transform.TransformDirection(spinAxisLocal).normalized;
        basisU = Vector3.Normalize(Vector3.ProjectOnPlane(
            Mathf.Abs(Vector3.Dot(axisWorld, Vector3.up)) > 0.9f ? Vector3.right : Vector3.up,
            axisWorld));
        basisV = Vector3.Cross(axisWorld, basisU);

        float a;
        if (!PointerAngle(ray, out a))
            return false;
        lastPointerAngle = a;
        turning = true;
        return true;
    }

    public void UpdateTurn(Ray ray)
    {
        if (!turning)
            return;
        float a;
        if (!PointerAngle(ray, out a))
            return;

        float delta = Mathf.DeltaAngle(lastPointerAngle, a);
        lastPointerAngle = a;

        float clamped = Mathf.Clamp(totalAngle + delta, -maxAngle, maxAngle);
        float applied = clamped - totalAngle;
        totalAngle = clamped;
        transform.Rotate(axisWorld, applied, Space.World);
    }

    public void EndTurn()
    {
        turning = false;
    }

    // Angle of the laser's hit on the wheel plane, around the wheel centre.
    bool PointerAngle(Ray ray, out float degrees)
    {
        degrees = 0f;
        var plane = new Plane(axisWorld, transform.position);
        float enter;
        if (!plane.Raycast(ray, out enter))
            return false;
        Vector3 v = ray.GetPoint(enter) - transform.position;
        degrees = Mathf.Atan2(Vector3.Dot(v, basisV), Vector3.Dot(v, basisU)) * Mathf.Rad2Deg;
        return true;
    }
}
