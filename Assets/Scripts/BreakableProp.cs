using UnityEngine;
using WalkingSimulator.Presentation;

// Swaps a prop for its broken version when it hits something hard enough.
// Only after it was dropped or thrown: a prop still held by the player never breaks.
[RequireComponent(typeof(Rigidbody))]
public class BreakableProp : MonoBehaviour
{
    public GameObject brokenVersion;

    [Tooltip("Impact speed (m/s) that breaks it. A drop from about knee height is enough.")]
    public float breakSpeed = 3.5f;

    [Tooltip("Scale the broken pieces were modelled at (0.01 for the Destructible Objects pack).")]
    public float modelScale = .01f;

    [Tooltip("How hard the pieces fly apart.")]
    public float scatter = .6f;

    public AudioClip[] breakSounds;
    [Range(0f, 1f)] public float breakVolume = .6f;

    Rigidbody body;
    GrabRotate grab;
    bool broken;

    void Awake()
    {
        body = GetComponent<Rigidbody>();
        grab = FindObjectOfType<GrabRotate>();
    }

    void OnCollisionEnter(Collision collision)
    {
        if (broken || brokenVersion == null || collision.relativeVelocity.magnitude < breakSpeed)
            return;

        if (grab != null && grab.Holds(body))
            return;

        Break(collision.GetContact(0).point);
    }

    void Break(Vector3 point)
    {
        broken = true;

        GameObject pieces = Instantiate(brokenVersion, transform.position, transform.rotation);
        pieces.transform.localScale = transform.lossyScale / modelScale;

        foreach (Rigidbody piece in pieces.GetComponentsInChildren<Rigidbody>())
        {
            piece.velocity = body.velocity;
            piece.angularVelocity = body.angularVelocity;
            piece.AddExplosionForce(scatter, point, .5f, .05f, ForceMode.VelocityChange);
        }

        if (breakSounds != null && breakSounds.Length > 0)
        {
            AudioClip clip = breakSounds[Random.Range(0, breakSounds.Length)];
            if (clip != null)
                AudioSource.PlayClipAtPoint(clip, point, breakVolume * AudioPreferences.SfxVolume);
        }

        gameObject.SetActive(false);
    }
}
