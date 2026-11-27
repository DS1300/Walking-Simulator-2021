using UnityEngine;

// Pushes loose props off a fallen log so they do not stay lying on it: sideways, away from the log's length.
// The object the player is holding is left alone.
[RequireComponent(typeof(Collider))]
public class PropRepelSurface : MonoBehaviour
{
    [Tooltip("Sideways push on props touching the log (m/s²). Above ~6 it beats friction, so props slide off.")]
    public float push = 12f;

    private Vector3 axis, center;
    private static GrabRotate grab;

    void Awake()
    {
        var meshCollider = GetComponent<MeshCollider>();
        Bounds bounds = meshCollider != null && meshCollider.sharedMesh != null
            ? meshCollider.sharedMesh.bounds : new Bounds(Vector3.zero, Vector3.one);
        // The log runs along the longest side of its mesh.
        Vector3 size = bounds.size;
        Vector3 local = size.x >= size.y && size.x >= size.z ? Vector3.right
            : size.y >= size.z ? Vector3.up : Vector3.forward;
        axis = transform.TransformDirection(local).normalized;
        center = transform.TransformPoint(bounds.center);
        if (grab == null) grab = FindObjectOfType<GrabRotate>();
    }

    void OnCollisionStay(Collision collision)
    {
        Rigidbody body = collision.rigidbody;
        if (body == null || body.isKinematic || (grab != null && grab.Holds(body))) return;
        Vector3 offset = body.worldCenterOfMass - center;
        Vector3 away = Vector3.ProjectOnPlane(offset - Vector3.Project(offset, axis), Vector3.up);
        if (away.sqrMagnitude < .0001f) away = Vector3.ProjectOnPlane(Vector3.Cross(axis, Vector3.up), Vector3.up);
        body.AddForce(away.normalized * push, ForceMode.Acceleration);
    }
}
