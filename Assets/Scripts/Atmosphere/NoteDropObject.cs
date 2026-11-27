using System.Collections;
using UnityEngine;

// Drops a hidden object from this transform's position the moment a specific note is read in the world and closed,
// e.g. the child's ball falling onto the grave after "A Mother's Grief". Happens once.
// While it falls, a short look takes the camera to the grave below and holds it there.
public class NoteDropObject : MonoBehaviour
{
    public Notes notes;
    [Tooltip("Index of the note in Notes.pages.")]
    public int noteIndex;
    [Tooltip("Kept inactive in the scene until the drop.")]
    public Rigidbody dropObject;
    public Vector3 spin = new Vector3(2f, 0f, 1.5f);

    [Header("Look at the grave")]
    [Tooltip("Takes the camera during the drop; empty skips the look.")]
    public ShadowEncounterView view;
    [Min(.05f)] public float lookDuration = .55f;
    [Min(0f)] public float holdTime = 2.2f;

    bool dropped;

    void OnEnable()
    {
        if (notes != null) notes.NoteClosed += OnNoteClosed;
    }

    void OnDisable()
    {
        if (notes != null) notes.NoteClosed -= OnNoteClosed;
    }

    void OnNoteClosed(int index, bool openedInWorld)
    {
        if (dropped || index != noteIndex || !openedInWorld || dropObject == null) return;
        dropped = true;
        // The grave is where the ball will land: straight below the drop point.
        Vector3 grave = transform.position + Vector3.down * 2f;
        if (Physics.Raycast(transform.position, Vector3.down, out var hit, 20f, ~0, QueryTriggerInteraction.Ignore)) grave = hit.point;

        dropObject.transform.position = transform.position;
        dropObject.gameObject.SetActive(true);
        dropObject.velocity = Vector3.zero;
        dropObject.angularVelocity = spin;
        if (view != null) StartCoroutine(LookAtGrave(grave));
    }

    IEnumerator LookAtGrave(Vector3 grave)
    {
        float giveUp = Time.time + 1f;
        while (!view.TakeControl())
        {
            if (Time.time > giveUp) yield break;
            yield return null;
        }
        var target = new GameObject("Ball Drop Look Target").transform;
        target.position = grave;
        yield return view.LookAt(target, lookDuration);
        yield return new WaitForSeconds(holdTime);
        Destroy(target.gameObject);
        view.Release();
    }
}
