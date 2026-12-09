using System.Collections;
using UnityEngine;

/// <summary>
/// The woman model ships as a Humanoid rig whose animator controller is
/// missing, so she freezes in her bind pose with arms raised. This re-aims her
/// arm bones to hang down at her sides each frame. Both the bone direction AND
/// its twist (roll) are controlled, so the upper arm doesn't spiral - roll is
/// locked to the character's forward axis as captured from the bind pose.
/// Attach to the camera rig; it finds the bones by name.
/// </summary>
public class PoseArmsDown : MonoBehaviour
{
    [Tooltip("How far the upper arms splay out from the body (0 = straight down).")]
    public float upperArmSplay = 0.22f;

    [Tooltip("Slight forward tilt of the arms.")]
    public float forwardTilt = 0.12f;

    [Tooltip("Elbow bend: how far the forearms swing forward.")]
    public float elbowForward = 0.28f;

    Transform root;

    class Seg
    {
        public Transform bone;
        public Vector3 localAim;   // bone-local direction to the child (bind)
        public Vector3 localRef;   // bone-local direction of root.forward (bind)
    }
    Seg upperL, upperR, lowerL, lowerR;

    IEnumerator Start()
    {
        yield return new WaitForSeconds(0.6f);

        Transform uL = Find("upperarm_l"), uR = Find("upperarm_r");
        Transform lL = Find("lowerarm_l"), lR = Find("lowerarm_r");
        Transform hL = Find("hand_l"), hR = Find("hand_r");
        if (uL == null)
            yield break;
        root = uL.root;

        upperL = Make(uL, lL); upperR = Make(uR, lR);
        lowerL = Make(lL, hL); lowerR = Make(lR, hR);
    }

    Seg Make(Transform bone, Transform child)
    {
        if (bone == null || child == null)
            return null;
        return new Seg
        {
            bone = bone,
            localAim = bone.InverseTransformDirection((child.position - bone.position).normalized),
            localRef = bone.InverseTransformDirection(root.forward),
        };
    }

    static Transform Find(string name)
    {
        var go = GameObject.Find(name);
        return go != null ? go.transform : null;
    }

    void LateUpdate()
    {
        if (root == null)
            return;

        Vector3 down = -root.up;
        Vector3 fwd = root.forward;
        Vector3 side = root.right;

        // upper arms: down, splayed out, a touch forward
        Aim(upperL, down - side * upperArmSplay + fwd * forwardTilt);
        Aim(upperR, down + side * upperArmSplay + fwd * forwardTilt);

        // forearms: down with a relaxed forward elbow bend
        Aim(lowerL, down + fwd * elbowForward);
        Aim(lowerR, down + fwd * elbowForward);
    }

    // Orient the bone so its aim axis points along 'desired' and its roll stays
    // locked to root.forward, matching how it was rolled in the bind pose.
    void Aim(Seg s, Vector3 desired)
    {
        if (s == null)
            return;

        // target frame: aim -> desired, ref -> root.forward (made perpendicular)
        Vector3 wa = desired.normalized;
        Vector3 refDir = root.forward;
        Vector3 wr = refDir - wa * Vector3.Dot(refDir, wa);
        if (wr.sqrMagnitude < 1e-5f)
        {
            refDir = root.up;
            wr = refDir - wa * Vector3.Dot(refDir, wa);
        }
        Quaternion qWorld = Quaternion.LookRotation(wa, wr.normalized);

        // bind frame in the bone's local space
        Vector3 la = s.localAim;
        Vector3 lr = s.localRef - la * Vector3.Dot(s.localRef, la);
        if (lr.sqrMagnitude < 1e-5f)
            return;
        Quaternion qLocal = Quaternion.LookRotation(la, lr.normalized);

        s.bone.rotation = qWorld * Quaternion.Inverse(qLocal);
    }
}
