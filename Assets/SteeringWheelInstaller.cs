using System.Collections;
using UnityEngine;

/// <summary>
/// Finds the car's steering wheel at startup and makes it interactive: adds a
/// MeshCollider (so the laser can hit it) and a SteeringWheel component (so
/// PanelGrabber can turn it). Attach to the camera rig root.
/// </summary>
public class SteeringWheelInstaller : MonoBehaviour
{
    [Tooltip("Name of the steering-wheel object in the car model.")]
    public string wheelObjectName = "SteeringWheel";

    IEnumerator Start()
    {
        yield return new WaitForSeconds(0.5f);

        GameObject wheel = GameObject.Find(wheelObjectName);
        if (wheel == null)
        {
            Debug.LogWarning("SteeringWheelInstaller: '" + wheelObjectName + "' not found.");
            yield break;
        }

        // Box collider from the mesh's local bounds: reliable regardless of
        // whether the imported mesh is CPU-readable (a MeshCollider needs a
        // readable mesh; a box does not).
        if (wheel.GetComponent<Collider>() == null)
        {
            var box = wheel.AddComponent<BoxCollider>();
            var mf = wheel.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null)
            {
                box.center = mf.sharedMesh.bounds.center;
                box.size = mf.sharedMesh.bounds.size;
            }
        }

        if (wheel.GetComponent<SteeringWheel>() == null)
            wheel.AddComponent<SteeringWheel>();

        Debug.Log("SteeringWheelInstaller: wheel ready, collider bounds "
            + wheel.GetComponent<Collider>().bounds.size);
    }
}
