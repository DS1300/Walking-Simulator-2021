using System.Collections;
using System.Collections.Generic;
using UnityEngine;

[DefaultExecutionOrder(10000)]
[RequireComponent(typeof(CharacterController))]
public class PickupMovementGuard : MonoBehaviour
{
    [Min(.01f)] public float clearance = .04f;
    [Min(1f)] public float objectWatchRadius = 5f;
    [Min(10f)] public float reservedHeight = 256f;

    struct BodyState
    {
        public Rigidbody body;
        public Vector3 position;
        public Quaternion rotation;
        public Bounds bounds;
    }

    CharacterController controller;
    float PlayerRadius { get { return controller.radius * Mathf.Max(Mathf.Abs(transform.lossyScale.x), Mathf.Abs(transform.lossyScale.z)); } }
    Bounds PlayerBounds
    {
        get
        {
            float height = Mathf.Max(PlayerRadius * 2f, controller.height * Mathf.Abs(transform.lossyScale.y));
            return new Bounds(transform.TransformPoint(controller.center), new Vector3(PlayerRadius * 2f, height, PlayerRadius * 2f));
        }
    }
    readonly Collider[] nearby = new Collider[128];
    readonly List<BodyState> bodies = new List<BodyState>();
    readonly HashSet<Rigidbody> found = new HashSet<Rigidbody>();
    readonly WaitForFixedUpdate afterPhysics = new WaitForFixedUpdate();
    readonly Dictionary<Rigidbody, float> released = new Dictionary<Rigidbody, float>();
    readonly List<Rigidbody> expired = new List<Rigidbody>();

    PlayerController player;

    void Awake()
    {
        controller = GetComponent<CharacterController>();
        player = GetComponent<PlayerController>();
    }

    void OnEnable() { StartCoroutine(CheckAfterPhysics()); }

    void OnDisable()
    {
        StopAllCoroutines();
        bodies.Clear();
        released.Clear();
    }

    public void AllowRelease(Rigidbody body)
    {
        if (body) released[body] = Time.time + .25f;
    }

    bool IgnoreBody(Rigidbody body, bool allowHeld = true)
    {
        if (!body) return true;
        var grab = GetComponent<GrabRotate>();
        if (allowHeld && grab && grab.Holds(body)) return true;
        if (PickupPlayerCollision.AllowsPassage(body))
        {
            body.GetComponent<PickupPlayerCollision>().Apply();
            return true;
        }
        float until;
        if (released.TryGetValue(body, out until) && Time.time < until) return true;
        foreach (var part in body.GetComponentsInChildren<Collider>())
            if (part.attachedRigidbody == body && Physics.GetIgnoreCollision(part, controller)) return true;
        return false;
    }

    public static bool IsPickup(Collider collider)
    {
        if (!collider || collider.isTrigger) return false;
        Rigidbody body = collider.attachedRigidbody;
        if (!body || body.isKinematic) return false;
        if (GrabRotate.CanPickUp(collider)) return true;
        foreach (var part in body.GetComponentsInChildren<Collider>())
            if (part.attachedRigidbody == body && GrabRotate.CanPickUp(part)) return true;
        return false;
    }

    Collider[] Query(Vector3 centre, float radius, out int count)
    {
        Vector3 top = new Vector3(centre.x, PlayerBounds.max.y, centre.z);
        Vector3 bottom = new Vector3(centre.x, PlayerBounds.min.y - reservedHeight, centre.z);
        count = Physics.OverlapCapsuleNonAlloc(top, bottom, radius, nearby, ~0, QueryTriggerInteraction.Ignore);
        if (count < nearby.Length) return nearby;
        var all = Physics.OverlapCapsule(top, bottom, radius, ~0, QueryTriggerInteraction.Ignore);
        count = all.Length;
        return all;
    }

    static Bounds BodyBounds(Rigidbody body)
    {
        var bounds = new Bounds(body.position, Vector3.zero);
        bool first = true;
        foreach (var part in body.GetComponentsInChildren<Collider>())
        {
            if (!part.enabled || part.isTrigger || part.attachedRigidbody != body) continue;
            if (first) { bounds = part.bounds; first = false; }
            else bounds.Encapsulate(part.bounds);
        }
        return bounds;
    }

    // A bridge or floor above the object still provides legitimate support.
    bool FloorSeparates(Vector3 feet, Bounds objectBounds)
    {
        float length = feet.y - objectBounds.max.y;
        if (length <= clearance) return false;
        var hits = Physics.RaycastAll(feet + Vector3.up * clearance, Vector3.down,
            length, ~0, QueryTriggerInteraction.Ignore);
        foreach (var hit in hits)
            if (hit.collider != controller && !hit.collider.transform.IsChildOf(transform) &&
                !IsPickup(hit.collider) && hit.normal.y > .5f) return true;
        return false;
    }

    bool OverPlayer(Bounds bounds)
    {
        if (bounds.min.y > PlayerBounds.max.y) return false;
        Vector3 centre = PlayerBounds.center;
        float radius = PlayerRadius + controller.skinWidth + clearance;
        bounds.Expand(new Vector3(radius * 2f, 0f, radius * 2f));
        return centre.x > bounds.min.x && centre.x < bounds.max.x &&
            centre.z > bounds.min.z && centre.z < bounds.max.z;
    }

    public Vector3 FilterMovement(Vector3 movement)
    {
        if (!enabled || !controller || !controller.enabled) return movement;
        // On a ladder the player hangs on the ladder, not on a prop below it; blocking here pinned them mid-climb.
        if (player && player.status == Status.climbingLadder) return movement;
        Vector3 normal;
        float fraction = MovementFraction(movement, out normal);
        if (fraction >= 1f) return movement;
        Vector3 horizontal = new Vector3(movement.x, 0f, movement.z);
        Vector3 remainder = horizontal * (1f - fraction);
        remainder -= normal * Mathf.Min(0f, Vector3.Dot(remainder, normal));
        Vector3 sliding = horizontal * fraction + remainder;
        if (normal == Vector3.zero) sliding = horizontal * fraction;
        sliding.y = movement.y;
        // Sweep the whole adjusted motion again so sliding cannot cut through another corner.
        float slideFraction = MovementFraction(sliding, out normal);
        sliding.x *= slideFraction;
        sliding.z *= slideFraction;
        return sliding;
    }

    public CollisionFlags Move(Vector3 movement)
    {
        float step = controller.stepOffset;
        Vector3 centre = PlayerBounds.center;
        Vector3 feet = new Vector3(centre.x, PlayerBounds.min.y, centre.z);
        int count;
        var colliders = Query(centre, PlayerRadius + controller.skinWidth + clearance + movement.magnitude, out count);
        bool nearPickup = false;
        for (int i = 0; i < count; i++)
        {
            var hit = colliders[i];
            if (!IsPickup(hit) || IgnoreBody(hit.attachedRigidbody, false)) continue;
            if (!FloorSeparates(feet, BodyBounds(hit.attachedRigidbody))) { nearPickup = true; break; }
        }
        try
        {
            if (nearPickup) controller.stepOffset = 0f;
            return controller.Move(FilterMovement(movement));
        }
        finally { controller.stepOffset = step; }
    }

    static Vector3 FaceNormal(Bounds bounds, Vector3 point)
    {
        float x = Mathf.Min(Mathf.Abs(point.x - bounds.min.x), Mathf.Abs(point.x - bounds.max.x));
        float z = Mathf.Min(Mathf.Abs(point.z - bounds.min.z), Mathf.Abs(point.z - bounds.max.z));
        if (x < z) return point.x < bounds.center.x ? Vector3.left : Vector3.right;
        return point.z < bounds.center.z ? Vector3.back : Vector3.forward;
    }

    float MovementFraction(Vector3 movement, out Vector3 normal)
    {
        normal = Vector3.zero;
        Vector3 horizontal = new Vector3(movement.x, 0f, movement.z);
        float distance = horizontal.magnitude;
        if (distance < .00001f) return 1f;
        Vector3 centre = PlayerBounds.center;
        Vector3 feet = new Vector3(centre.x, PlayerBounds.min.y, centre.z);
        int count;
        var colliders = Query(centre + horizontal * .5f, PlayerRadius + distance + clearance + controller.skinWidth, out count);
        float fraction = 1f;
        found.Clear();
        for (int i = 0; i < count; i++)
        {
            var collider = colliders[i];
            if (!IsPickup(collider) || !found.Add(collider.attachedRigidbody) || IgnoreBody(collider.attachedRigidbody, false)) continue;
            Bounds bounds = BodyBounds(collider.attachedRigidbody);
            if (bounds.min.y > PlayerBounds.max.y + Mathf.Max(0f, movement.y)) continue;
            if (FloorSeparates(feet + movement, bounds)) continue;
            bool supportedNow = FloorSeparates(feet, bounds);
            bounds.Expand(new Vector3((PlayerRadius + controller.skinWidth + clearance) * 2f, 0f,
                (PlayerRadius + controller.skinWidth + clearance) * 2f));
            bounds.center = new Vector3(bounds.center.x, centre.y, bounds.center.z);
            bounds.size = new Vector3(bounds.size.x, 2f, bounds.size.z);
            if (bounds.Contains(centre))
            {
                if (supportedNow && bounds.Contains(centre + horizontal))
                {
                    fraction = 0f;
                    normal = Vector3.zero;
                    continue;
                }
                // Never pin the player inside a footprint that moved or was spawned around them.
                Vector3 away = FaceNormal(bounds, centre);
                if (Vector3.Dot(horizontal, away) >= -.00001f) continue;
                fraction = 0f;
                normal = away;
                continue;
            }
            float hitDistance;
            if (bounds.IntersectRay(new Ray(centre, horizontal / distance), out hitDistance))
            {
                float hitFraction = Mathf.Clamp01((hitDistance - .005f) / distance);
                if (hitFraction < fraction)
                {
                    fraction = hitFraction;
                    normal = FaceNormal(bounds, centre + horizontal.normalized * hitDistance);
                }
            }
        }
        return fraction;
    }

    void FixedUpdate()
    {
        if (!controller || !controller.enabled) return;
        expired.Clear();
        foreach (var entry in released)
            if (!entry.Key || Time.time >= entry.Value) expired.Add(entry.Key);
        foreach (var body in expired) released.Remove(body);
        bodies.Clear();
        found.Clear();
        int count;
        var colliders = Query(PlayerBounds.center, objectWatchRadius, out count);
        Vector3 feet = new Vector3(PlayerBounds.center.x, PlayerBounds.min.y, PlayerBounds.center.z);
        for (int i = 0; i < count; i++)
        {
            if (!IsPickup(colliders[i])) continue;
            Rigidbody body = colliders[i].attachedRigidbody;
            if (!found.Add(body) || IgnoreBody(body)) continue;
            Bounds bounds = BodyBounds(body);
            // Above the feet, let native contacts handle the torso and head.
            if (bounds.min.y > feet.y + clearance) continue;
            if (OverPlayer(bounds) && !FloorSeparates(feet, bounds)) continue;
            bodies.Add(new BodyState { body = body, position = body.position, rotation = body.rotation, bounds = bounds });
            Bounds next = bounds;
            next.center += body.velocity * Time.fixedDeltaTime;
            Vector3 travel = new Vector3(body.velocity.x, 0f, body.velocity.z) * Time.fixedDeltaTime;
            Bounds forbidden = new Bounds(PlayerBounds.center, new Vector3(
                bounds.size.x + (PlayerRadius + controller.skinWidth + clearance) * 2f,
                2f, bounds.size.z + (PlayerRadius + controller.skinWidth + clearance) * 2f));
            Vector3 origin = new Vector3(bounds.center.x, forbidden.center.y, bounds.center.z);
            float hitDistance;
            bool crossing = travel.sqrMagnitude > .000001f && forbidden.IntersectRay(
                new Ray(origin, travel.normalized), out hitDistance) && hitDistance <= travel.magnitude;
            if ((OverPlayer(next) || (crossing && next.min.y <= PlayerBounds.max.y)) && !FloorSeparates(feet, next))
            {
                Vector3 velocity = body.velocity;
                velocity.x = 0f;
                velocity.z = 0f;
                body.velocity = velocity;
            }
            if (body.angularVelocity.sqrMagnitude > .0001f)
            {
                Quaternion rotation = Quaternion.AngleAxis(body.angularVelocity.magnitude * Time.fixedDeltaTime * Mathf.Rad2Deg,
                    body.angularVelocity.normalized);
                Bounds rotated = new Bounds(body.position + rotation * (bounds.center - body.position), Vector3.zero);
                for (int corner = 0; corner < 8; corner++)
                {
                    Vector3 point = bounds.center + Vector3.Scale(bounds.extents, new Vector3(
                        (corner & 1) == 0 ? -1f : 1f, (corner & 2) == 0 ? -1f : 1f, (corner & 4) == 0 ? -1f : 1f));
                    rotated.Encapsulate(body.position + rotation * (point - body.position));
                }
                if (OverPlayer(rotated) && !FloorSeparates(feet, rotated)) body.angularVelocity = Vector3.zero;
            }
        }
    }

    IEnumerator CheckAfterPhysics()
    {
        while (true)
        {
            yield return afterPhysics;
            if (!controller || !controller.enabled) continue;
            Vector3 feet = new Vector3(PlayerBounds.center.x, PlayerBounds.min.y, PlayerBounds.center.z);
            foreach (var state in bodies)
            {
                if (!state.body || IgnoreBody(state.body)) continue;
                Bounds bounds = BodyBounds(state.body);
                if (bounds.min.y > feet.y + clearance) continue;
                if (!OverPlayer(bounds) || FloorSeparates(feet, bounds)) continue;
                // Reject an object's move into the player's reserved space, not the player's pose.
                state.body.position = state.position;
                state.body.rotation = state.rotation;
                state.body.velocity = new Vector3(0f, state.body.velocity.y, 0f);
                state.body.angularVelocity = Vector3.zero;
            }
        }
    }
}
