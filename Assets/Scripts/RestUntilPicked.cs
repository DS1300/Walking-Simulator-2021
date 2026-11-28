using UnityEngine;

// Keeps a pickup frozen exactly where it was placed (e.g. cups or books on a shelf) until the player
// picks it up; from then on it is a normal physics object.
[RequireComponent(typeof(Rigidbody))]
public class RestUntilPicked : MonoBehaviour
{
    Rigidbody body;
    GrabRotate grab;
    RigidbodyConstraints original;

    void Awake()
    {
        body = GetComponent<Rigidbody>();
        original = body.constraints;
        body.constraints = RigidbodyConstraints.FreezeAll;
    }

    void Start() { grab = FindObjectOfType<GrabRotate>(); }

    void Update()
    {
        if (grab == null || !grab.Holds(body)) return;
        body.constraints = original;
        enabled = false;
    }
}
