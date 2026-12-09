using System.Collections;
using UnityEngine;

/// <summary>
/// Teleports the camera rig at startup so the player's head sits in the
/// car's driver seat, facing the same way as the car. Attach to the camera
/// rig root ([BuildingBlock] Camera Rig). Runs once after tracking settles;
/// normal locomotion applies afterwards.
/// </summary>
public class StartAtDriverSeat : MonoBehaviour
{
    [Tooltip("Name of the anchor object inside the car model (the steering wheel places the driver reliably; the Seats pivot sits at the car's origin).")]
    public string seatObjectName = "SteeringWheel";

    [Tooltip("Eye position relative to the anchor object, in the car's local axes (x right, y up, z forward).")]
    public Vector3 seatOffset = new Vector3(0f, 0.35f, -0.45f);

    [Tooltip("Extra yaw in degrees if the car model's forward axis doesn't match its visual front.")]
    public float yawAdjust = 0f;

    IEnumerator Start()
    {
        yield return new WaitForSeconds(0.5f);

        GameObject seat = GameObject.Find(seatObjectName);
        Transform head = Camera.main != null ? Camera.main.transform : null;
        if (seat == null || head == null)
            yield break;

        Transform car = seat.transform.root;

        // face the car's way first (rotating moves the head), then translate
        float yawDelta = Mathf.DeltaAngle(head.eulerAngles.y, car.eulerAngles.y + yawAdjust);
        transform.RotateAround(head.position, Vector3.up, yawDelta);

        Vector3 target = seat.transform.position + car.rotation * seatOffset;
        transform.position += target - head.position;
    }
}
