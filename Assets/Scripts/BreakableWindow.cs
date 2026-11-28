using System.Linq;
using UnityEngine;
using WalkingSimulator.Presentation;

// Window pane that shatters when a thrown heavy pickup (one with WindowBreaker) hits it. Shards fly off and jagged
// shards stay around the frame; the pane's collider then only blocks the player (Player Blocker layer), so objects
// and interaction rays pass but the player still cannot vault through.
public class BreakableWindow : MonoBehaviour
{
    [Tooltip("Impact speed (m/s) that breaks the pane.")]
    public float breakSpeed = 2.5f;
    [Tooltip("Speed (m/s) a heavy object held in the hand must be swung at to break the pane.")]
    public float heldBreakSpeed = 3f;
    [Min(0)] public int shardCount = 20;
    [Min(3)] public int frameTeeth = 16;
    public AudioClip[] breakSounds;
    [Range(0f, 1f)] public float breakVolume = .8f;

    bool broken;
    GrabRotate grab;
    Collider pane;
    Rigidbody lastHeld;
    Vector3 lastPosition;

    void Start()
    {
        grab = FindObjectOfType<GrabRotate>();
        pane = GetComponent<Collider>();
    }

    // A held object is kinematic and sends no collisions, so swings are checked by hand.
    void FixedUpdate()
    {
        if (broken || grab == null || !grab.IsHolding) { lastHeld = null; return; }
        var held = FindObjectsOfType<WindowBreaker>().Select(w => w.GetComponentInParent<Rigidbody>()).FirstOrDefault(b => b != null && grab.Holds(b));
        if (held == null) { lastHeld = null; return; }
        Vector3 position = held.worldCenterOfMass;
        if (held == lastHeld)
        {
            Vector3 velocity = (position - lastPosition) / Time.fixedDeltaTime;
            Bounds hit = pane.bounds;
            hit.Expand(.06f);
            if (velocity.magnitude >= heldBreakSpeed && held.GetComponentsInChildren<Collider>().Any(c => c.bounds.Intersects(hit)))
                Break(pane.ClosestPoint(position), velocity);
        }
        lastHeld = held;
        lastPosition = position;
    }

    void OnCollisionEnter(Collision collision)
    {
        var body = collision.rigidbody;
        if (broken || body == null || body.GetComponentInParent<WindowBreaker>() == null) return;
        if (collision.relativeVelocity.magnitude < breakSpeed) return;
        if (grab != null && grab.Holds(body)) return;
        Break(collision.GetContact(0).point, body.velocity);
    }

    void Break(Vector3 point, Vector3 push)
    {
        broken = true;
        var glassRenderer = GetComponent<MeshRenderer>();
        // static panes are merged into one big batch mesh at runtime; the collider keeps the original pane mesh
        var meshCollider = GetComponent<MeshCollider>();
        var mesh = meshCollider != null && meshCollider.sharedMesh != null ? meshCollider.sharedMesh : GetComponent<MeshFilter>().sharedMesh;
        // the pane material is almost invisible on small pieces: shards get a more opaque, glossy copy
        Material glass = new Material(glassRenderer.sharedMaterial);
        if (glass.HasProperty("_BaseColor")) { Color tint = glass.GetColor("_BaseColor"); tint.a = Mathf.Max(tint.a, .6f); glass.SetColor("_BaseColor", tint); }
        if (glass.HasProperty("_Smoothness")) glass.SetFloat("_Smoothness", .95f);
        glassRenderer.enabled = false;
        int blocker = LayerMask.NameToLayer("Player Blocker");
        if (blocker >= 0) gameObject.layer = blocker;

        Bounds b = mesh.bounds;
        // panes are scaled cubes: judge the axes by their real size
        // real size of each local axis, measured in world space (lossyScale is wrong under rotated parents)
        Vector3 real = new Vector3(transform.TransformVector(Vector3.right * b.size.x).magnitude,
            transform.TransformVector(Vector3.up * b.size.y).magnitude, transform.TransformVector(Vector3.forward * b.size.z).magnitude);
        int thin = real.x <= real.y && real.x <= real.z ? 0 : real.y <= real.z ? 1 : 2;
        int a = (thin + 1) % 3, c = (thin + 2) % 3;
        System.Func<float, float, Vector3> at = (u, v) =>
        {
            Vector3 p = b.center;
            p[a] = b.min[a] + u * b.size[a];
            p[c] = b.min[c] + v * b.size[c];
            return p;
        };

        // jagged shards left in the frame: triangles from each edge pointing inwards
        var verts = new System.Collections.Generic.List<Vector3>();
        var tris = new System.Collections.Generic.List<int>();
        float minSide = Mathf.Min(real[a], real[c]);
        for (int edge = 0; edge < 4; edge++)
            for (int i = 0; i < frameTeeth; i++)
            {
                float t0 = i / (float)frameTeeth, t1 = (i + 1) / (float)frameTeeth, tm = Mathf.Lerp(t0, t1, Random.Range(.3f, .7f));
                // mostly long thin spikes, some short stubs
                float depth = (Random.value < .7f ? Random.Range(.25f, .48f) : Random.Range(.06f, .15f)) * minSide;
                float half = (t1 - t0) * Random.Range(.25f, .5f);
                t0 = Mathf.Max(t0, tm - half); t1 = Mathf.Min(t1, tm + half);
                // Leave a visible gap between neighboring edges, using the entire shard base.
                float edgeLength = edge < 2 ? real[a] : real[c];
                float cornerGap = minSide * .04f;
                float cornerClearance = Mathf.Min(t0, 1f - t1) * edgeLength - cornerGap;
                if (cornerClearance <= 0f) continue;
                depth = Mathf.Min(depth, cornerClearance);
                float du = Mathf.Min(depth / real[a], .45f), dv = Mathf.Min(depth / real[c], .45f);
                Vector3 p0, p1, tip;
                if (edge == 0) { p0 = at(t0, 0); p1 = at(t1, 0); tip = at(tm, dv); }
                else if (edge == 1) { p0 = at(t0, 1); p1 = at(t1, 1); tip = at(tm, 1 - dv); }
                else if (edge == 2) { p0 = at(0, t0); p1 = at(0, t1); tip = at(du, tm); }
                else { p0 = at(1, t0); p1 = at(1, t1); tip = at(1 - du, tm); }
                // front and back faces get their own vertices so their normals do not cancel out (NaN lighting)
                int n = verts.Count;
                verts.AddRange(new[] { p0, p1, tip, p0, p1, tip });
                tris.AddRange(new[] { n, n + 1, n + 2, n + 3, n + 5, n + 4 });
            }
        var frame = new Mesh();
        frame.SetVertices(verts);
        frame.SetTriangles(tris, 0);
        frame.RecalculateNormals();
        // UVs and tangents: the glass shader uses a normal map and returns NaN (bloom streaks) without them
        frame.SetUVs(0, verts.Select(p => new Vector2((p[a] - b.min[a]) / b.size[a], (p[c] - b.min[c]) / b.size[c])).ToList());
        frame.RecalculateTangents();
        var left = new GameObject("Window Shards");
        left.transform.SetParent(transform, false);
        left.AddComponent<MeshFilter>().sharedMesh = frame;
        left.AddComponent<MeshRenderer>().sharedMaterial = glass;

        // flying shards
        for (int i = 0; i < shardCount; i++)
        {
            float size = Random.Range(.05f, .16f);
            var shard = new Mesh();
            Vector3 q1 = new Vector3(size, 0f, Random.Range(-.3f, .3f) * size), q2 = new Vector3(Random.Range(.2f, .8f) * size, 0f, size);
            shard.vertices = new[] { Vector3.zero, q1, q2, Vector3.zero, q1, q2 };
            shard.triangles = new[] { 0, 1, 2, 3, 5, 4 };
            shard.RecalculateNormals();
            shard.uv = shard.vertices.Select(p => new Vector2(p.x / size, p.z / size)).ToArray();
            shard.RecalculateTangents();
            var go = new GameObject("Glass Shard");
            go.transform.position = transform.TransformPoint(at(Random.value, Random.value));
            go.transform.rotation = Random.rotation;
            go.AddComponent<MeshFilter>().sharedMesh = shard;
            go.AddComponent<MeshRenderer>().sharedMaterial = glass;
            var box = go.AddComponent<BoxCollider>();
            box.center = new Vector3(size * .5f, 0f, size * .5f);
            box.size = new Vector3(size, .004f, size);
            var rb = go.AddComponent<Rigidbody>();
            rb.mass = .05f;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            rb.velocity = Vector3.ClampMagnitude(push * .4f, 3f) + Random.insideUnitSphere * 1.5f;
            rb.angularVelocity = Random.insideUnitSphere * 10f;
            Destroy(rb, 6f);
        }

        if (breakSounds != null && breakSounds.Length > 0)
        {
            var clip = breakSounds[Random.Range(0, breakSounds.Length)];
            if (clip != null) AudioSource.PlayClipAtPoint(clip, point, breakVolume * AudioPreferences.SfxVolume);
        }
    }
}
