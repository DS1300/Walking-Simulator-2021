using UnityEngine;

// Camera motion for vaulting, so it reads like a person going over a low wall instead of a camera on rails:
// a small dip as the hands push off, the head turned down toward the obstacle and rolled toward the hand that carries
// the weight, and a knee bend with a slight nod on landing. Everything runs through one spring, so the moves overlap
// and settle with a little give. Sits between the lean animator and the camera and only changes its own local pose.
public class VaultCameraMotion : MonoBehaviour
{
    [Header("Take-off")]
    [Tooltip("How far the head dips as the hands push off (metres).")]
    public float takeOffDip = .05f;

    [Header("Over the obstacle")]
    [Tooltip("Head tilt down toward the obstacle (degrees).")]
    public float lookDown = 10f;
    [Tooltip("Roll toward the hand that carries the weight (degrees). The side changes at random.")]
    public float handRoll = 5f;

    [Header("Landing")]
    [Tooltip("How far the head drops when the feet land (metres).")]
    public float landingDip = .08f;
    [Tooltip("Forward nod on landing (degrees).")]
    public float landingNod = 4f;

    [Header("Spring")]
    [Tooltip("Higher = the head follows faster.")]
    public float stiffness = 70f;
    [Tooltip("Lower = more overshoot and give.")]
    public float damping = 12f;

    PlayerController player;
    bool vaulting;
    // Spring channels: x = pitch (degrees), y = height (metres), z = roll (degrees).
    Vector3 pose, poseVelocity, poseTarget;

    void Start()
    {
        player = GetComponentInParent<PlayerController>();
    }

    void LateUpdate()
    {
        if (player == null) return;
        bool nowVaulting = player.status == Status.vaulting;
        if (nowVaulting && !vaulting) TakeOff();
        else if (!nowVaulting && vaulting) Land();
        vaulting = nowVaulting;

        // Small steps keep the spring steady at low frame rates.
        float time = Time.deltaTime;
        while (time > 0f)
        {
            float step = Mathf.Min(time, 1f / 120f);
            poseVelocity += (stiffness * (poseTarget - pose) - damping * poseVelocity) * step;
            pose += poseVelocity * step;
            time -= step;
        }

        float heightScale = transform.parent ? transform.parent.lossyScale.y : 1f;
        transform.localPosition = Vector3.up * (pose.y / Mathf.Max(heightScale, .0001f));
        transform.localRotation = Quaternion.Euler(pose.x, 0f, pose.z);
    }

    void TakeOff()
    {
        float side = Random.value < .5f ? -1f : 1f;
        poseTarget = new Vector3(lookDown, 0f, side * handRoll);
        poseVelocity.y -= Kick(takeOffDip);
    }

    void Land()
    {
        poseTarget = Vector3.zero;
        poseVelocity.y -= Kick(landingDip);
        poseVelocity.x += Kick(landingNod);
    }

    // Start speed that makes the spring travel about this far before it swings back.
    float Kick(float distance)
    {
        return distance * Mathf.Sqrt(stiffness) * 1.4f;
    }
}
