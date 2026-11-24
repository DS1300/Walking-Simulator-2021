using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class GrabRotate : MonoBehaviour
{
    public Transform Destination;
    public float RayLength = 3f;
    public float rotationSpeed = 10f;
    [Tooltip("Lower = the object drags further behind the camera.")]
    public float followStrength = 10f;
    [Tooltip("Max catch-up speed after a fast turn (m/s).")]
    public float followMaxSpeed = 14f;
    [Tooltip("Released objects keep their swing speed, capped to this (m/s).")]
    public float maxThrowSpeed = 7f;
    [Tooltip("Higher = slow swings release more gently.")]
    public float throwSoftness = 4f;

    const float ArcStep = 45f; // degrees per step when swinging around the player

    private Camera playerCam;
    private Rigidbody grabbedobjects;
    private Quaternion viewRotation;
    private MouseLook[] mouseLook;
    private bool[] mouseEnabled;
    private bool rotating;
    private bool oldGravity;
    private float oldDrag, oldAngularDrag, oldMaxAngularVelocity;
    private RigidbodyInterpolation oldInterpolation;
    private CollisionDetectionMode oldCollisionMode;
    private readonly List<Collider[]> ignoredCollisions = new List<Collider[]>();
    private Vector3 carryVelocity, lastPlayerPosition;
    private bool trackingPlayer, trackingBob;
    private HeadBob headBob;
    private HoldFollow.FrameSignal hold, bob;
    private HoldFollow.FrameRotation view;
    private Vector3 lastBobOffset, clearance;
    private float lastFrameTime;
    private CharacterController playerCollider;
    private Collider[] heldColliders;


public bool Holds(Rigidbody body) { return body && grabbedobjects == body; }

    // Read-only state used by the contextual tutorial.
    public bool IsHolding { get { return grabbedobjects != null; } }
    public bool IsRotating { get { return rotating; } }

    public static bool CanPickUp(Collider collider)
    {
        return collider != null && collider.CompareTag("Interact") &&
            collider.attachedRigidbody != null && !collider.attachedRigidbody.isKinematic;
    }

    void Start()
    {
        playerCam = Camera.main;
        headBob = playerCam ? playerCam.GetComponent<HeadBob>() : null;
        mouseLook = GetComponentsInChildren<MouseLook>();
        mouseEnabled = new bool[mouseLook.Length];
    }

    void Update()
    {
        lastFrameTime = Time.time;
        if (Time.timeScale == 0f) { SetRotation(false); return; }
        if (playerCam == null || Destination == null) return;

        if (grabbedobjects == null && Input.GetMouseButtonDown(0))
        {
            Ray playerAim = playerCam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0));
            RaycastHit hit;
            if (Physics.Raycast(playerAim, out hit, RayLength, ~0, QueryTriggerInteraction.Ignore)
                && CanPickUp(hit.collider))
                PickUp(hit.rigidbody);
        }

        if (grabbedobjects == null) { SetRotation(false); return; }
        if (!Input.GetMouseButton(0)) { Release(true); return; }
        SetRotation(Input.GetKey(KeyCode.R));
        if (rotating)
        {
            Vector2 rotationInput = Vector2.ClampMagnitude(new Vector2(
                -Input.GetAxis("Mouse X"), Input.GetAxis("Mouse Y")) * rotationSpeed, 30f);
            Quaternion cam = playerCam.transform.rotation;
            Quaternion held = Quaternion.RotateTowards(grabbedobjects.rotation, cam * viewRotation, 60f);
            held = Quaternion.AngleAxis(rotationInput.x, playerCam.transform.up)
                * Quaternion.AngleAxis(rotationInput.y, playerCam.transform.right) * held;
            held = Quaternion.RotateTowards(grabbedobjects.rotation, held, 60f);
            viewRotation = Quaternion.Inverse(cam) * held;
        }
    }

    void PickUp(Rigidbody body)
    {

        grabbedobjects = body;
        playerCollider = GetComponent<CharacterController>();
        heldColliders = body.GetComponentsInChildren<Collider>();
        oldGravity = body.useGravity;
        oldDrag = body.drag;
        oldAngularDrag = body.angularDrag;
        oldMaxAngularVelocity = body.maxAngularVelocity;
        oldInterpolation = body.interpolation;
        oldCollisionMode = body.collisionDetectionMode;
        // Rotation is kept relative to the view, so the object turns with the player.
        viewRotation = Quaternion.Inverse(playerCam.transform.rotation) * body.rotation;
        trackingPlayer = false;
        trackingBob = false;
        hold = new HoldFollow.FrameSignal();
        bob = new HoldFollow.FrameSignal();
        view = new HoldFollow.FrameRotation();
        carryVelocity = Vector3.zero;
        clearance = Vector3.zero;
        body.useGravity = false;
        body.drag = 0f;
        body.angularDrag = 12f;
        body.maxAngularVelocity = 12f;
        body.interpolation = RigidbodyInterpolation.Interpolate;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        var pickupAudio = body.GetComponent<WalkingSimulator.Presentation.PickupImpactAudio>();
        if (pickupAudio != null) pickupAudio.PlayPickup();
        // Large props keep physical contact with the player while held as well as after release.
        if (!PickupPlayerCollision.AllowsPassage(body)) return;
        foreach (var held in body.GetComponentsInChildren<Collider>())
            foreach (var player in GetComponentsInChildren<Collider>())
                if (held != player && !Physics.GetIgnoreCollision(held, player))
                {
                    Physics.IgnoreCollision(held, player, true);
                    ignoredCollisions.Add(new Collider[] { held, player });
                }
    }

    void FixedUpdate()
    {

        if (grabbedobjects == null || Destination == null) return;
        // The player moves in FixedUpdate too, so carry its exact step to stay in sync with its interpolation.
        Vector3 playerPosition = transform.position;
        carryVelocity = trackingPlayer
            ? Vector3.ClampMagnitude((playerPosition - lastPlayerPosition) / Time.fixedDeltaTime, 12f)
            : Vector3.zero;
        lastPlayerPosition = playerPosition;
        trackingPlayer = true;
        // Camera turn and head bob only change once per frame, so predict them for when this step is shown.
        float shownAt = Time.fixedTime + Time.fixedDeltaTime;
        hold.Sample(Destination.position - playerPosition, lastFrameTime, Time.frameCount);
        view.Sample(playerCam.transform.rotation, lastFrameTime, Time.frameCount);
        Vector3 destination = playerPosition + hold.At(shownAt);
        Vector3 carry = carryVelocity;
        Transform head = playerCam.transform;
        if (headBob && headBob.enabled && head.parent)
        {
            // Bob along with the head like the walk. Turning is left to the spring, which gives the drag.
            bob.Sample(head.parent.TransformVector(Vector3.up * (head.localPosition.y - headBob.midpoint)),
                lastFrameTime, Time.frameCount);
            Vector3 bobOffset = bob.At(shownAt);
            if (trackingBob)
                carry += (bobOffset - lastBobOffset) / Time.fixedDeltaTime;
            lastBobOffset = bobOffset;
            trackingBob = true;
        }
        Vector3 spin = HoldFollow.AngularVelocity(grabbedobjects.rotation, view.At(shownAt) * viewRotation, 10f, 12f);
        Quaternion next = spin.sqrMagnitude > 0f
            ? Quaternion.AngleAxis(spin.magnitude * Time.fixedDeltaTime * Mathf.Rad2Deg, spin.normalized) * grabbedobjects.rotation
            : grabbedobjects.rotation;
        // Hold the centre of mass, which is what the body spins around, so it rotates in place
        // whatever the model's pivot. Rigidbody.velocity is the centre's velocity too.
        Vector3 center = grabbedobjects.worldCenterOfMass;
        Vector3 pivotFromCenter = Quaternion.Inverse(grabbedobjects.rotation) * (grabbedobjects.position - center);
        // The carried velocity adds this step's movement back.
        Vector3 target = destination - carry * Time.fixedDeltaTime;
        // Props that collide with the player step away for the coming rotation instead of locking it.
        // Out quickly, back slowly, so rotating does not make them jump around.
        if (playerCollider && heldColliders != null && !PickupPlayerCollision.AllowsPassage(grabbedobjects))
        {
            Vector3 need = PlayerClearance(target + next * pivotFromCenter, next);
            float rate = need.sqrMagnitude > clearance.sqrMagnitude ? 4f : 1f;
            clearance = Vector3.MoveTowards(clearance, need, rate * Time.fixedDeltaTime);
            target += clearance;
        }
        Vector3 offset = target - center;
        if (offset.sqrMagnitude > 16f) { Release(false); return; }
        Vector3 chase = HoldFollow.ArcTarget(center, target, playerCam.transform.position, ArcStep);
        grabbedobjects.velocity = HoldFollow.Velocity(center, chase, carry, followStrength, followMaxSpeed);
        if (playerCollider && !PickupPlayerCollision.AllowsPassage(grabbedobjects) &&
            NeedsFootClearance(grabbedobjects.position, next))
        {
            Vector3 velocity = grabbedobjects.velocity;
            velocity.y = Mathf.Min(0f, velocity.y);
            grabbedobjects.velocity = velocity;
        }
        grabbedobjects.angularVelocity = spin;
    }

    // Offset that keeps the prop clear of the player with this rotation: straight away from the player
    // (never sideways or up), plus the feet clearance.
    Vector3 PlayerClearance(Vector3 target, Quaternion rotation)
    {
        Vector3 away = Vector3.ProjectOnPlane(target - transform.position, Vector3.up);
        away = away.sqrMagnitude > .0001f ? away.normalized : transform.forward;
        float distance = 0f;
        if (TouchesPlayer(target, rotation))
        {
            float low = 0f, high = 1.5f;
            for (int i = 0; i < 8; i++)
            {
                float middle = (low + high) * .5f;
                if (TouchesPlayer(target + away * middle, rotation)) low = middle;
                else high = middle;
            }
            distance = high + .03f;
        }
        Vector3 cleared = target + away * distance;
        return ClearFeet(cleared, rotation) - target;
    }

    bool TouchesPlayer(Vector3 position, Quaternion rotation)
    {
        Quaternion inverse = Quaternion.Inverse(grabbedobjects.rotation);
        foreach (var part in heldColliders)
        {
            if (!part || !part.enabled || part.isTrigger || part.attachedRigidbody != grabbedobjects) continue;
            Vector3 local = inverse * (part.transform.position - grabbedobjects.position);
            Quaternion localRotation = inverse * part.transform.rotation;
            Vector3 direction;
            float distance;
            if (Physics.ComputePenetration(part, position + rotation * local, rotation * localRotation,
                playerCollider, playerCollider.transform.position, playerCollider.transform.rotation,
                out direction, out distance)) return true;
        }
        return false;
    }

    Bounds HeldBounds(Vector3 position, Quaternion rotation)
    {
        Bounds result = new Bounds(position, Vector3.zero);
        bool first = true;
        Quaternion delta = rotation * Quaternion.Inverse(grabbedobjects.rotation);
        foreach (var part in heldColliders)
        {
            if (!part || !part.enabled || part.isTrigger || part.attachedRigidbody != grabbedobjects) continue;
            Bounds bounds = part.bounds;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = bounds.center + Vector3.Scale(bounds.extents,
                    new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
                Vector3 point = position + delta * (corner - grabbedobjects.position);
                if (first) { result = new Bounds(point, Vector3.zero); first = false; }
                else result.Encapsulate(point);
            }
        }
        return result;
    }

    bool NeedsFootClearance(Vector3 position, Quaternion rotation)
    {
        return (ClearFeet(position, rotation) - position).sqrMagnitude > .000001f;
    }

    Vector3 ClearFeet(Vector3 position, Quaternion rotation)
    {
        Bounds bounds = HeldBounds(position, rotation);
        Bounds player = playerCollider.bounds;
        if (bounds.min.y > player.min.y + playerCollider.stepOffset + .1f) return position;
        float x = bounds.extents.x + player.extents.x + playerCollider.skinWidth + .08f;
        float z = bounds.extents.z + player.extents.z + playerCollider.skinWidth + .08f;
        Vector3 offset = bounds.center - player.center;
        if (Mathf.Abs(offset.x) >= x || Mathf.Abs(offset.z) >= z) return position;
        Vector3 direction = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
        float reach = Mathf.Abs(direction.x) * x + Mathf.Abs(direction.z) * z;
        float current = Vector3.Dot(offset, direction);
        // Move the hold target, never the object itself, out of the player's support area.
        return position + direction * (reach - current + .02f);
    }

    void SetRotation(bool value)
    {
        if (rotating == value || mouseLook == null) return;
        for (int i = 0; i < mouseLook.Length; i++)
        {
            if (value) { mouseEnabled[i] = mouseLook[i].enabled; mouseLook[i].enabled = false; }
            else mouseLook[i].enabled = mouseEnabled[i];
        }
        rotating = value;
    }

    void Release(bool allowThrow)
    {
        trackingPlayer = false;
        SetRotation(false);
        RestoreCollisions(ignoredCollisions.ToArray());
        ignoredCollisions.Clear();
        if (grabbedobjects == null) return;
        var guard = GetComponent<PickupMovementGuard>();
        if (guard) guard.AllowRelease(grabbedobjects);
        grabbedobjects.useGravity = oldGravity;
        grabbedobjects.drag = oldDrag;
        grabbedobjects.angularDrag = oldAngularDrag;
        grabbedobjects.maxAngularVelocity = oldMaxAngularVelocity;
        grabbedobjects.interpolation = oldInterpolation;
        // The object keeps its swing speed, so a harder flick throws further.
        Vector3 velocity = allowThrow ? ThrowVelocity(SwingRelease(grabbedobjects.velocity))
            : Vector3.ClampMagnitude(grabbedobjects.velocity, 2f);
        grabbedobjects.velocity = velocity;
        // Fast throws keep continuous collision so they do not pass through walls.
        if (velocity.sqrMagnitude <= 4f)
            grabbedobjects.collisionDetectionMode = oldCollisionMode;
        grabbedobjects.angularVelocity = Vector3.zero;
        grabbedobjects = null;
        heldColliders = null;
    }

    static void RestoreCollisions(Collider[][] pairs)
    {
        foreach (var pair in pairs)
            if (pair[0] != null && pair[1] != null && !PickupPlayerCollision.AllowsPassage(pair[0].attachedRigidbody))
                Physics.IgnoreCollision(pair[0], pair[1], false);
    }

    // Slow swings let go gently and fast flicks throw: the swing speed is eased in, the walk is kept as is.
    Vector3 SwingRelease(Vector3 velocity)
    {
        Vector3 swing = velocity - carryVelocity;
        float speed = swing.magnitude;
        if (speed < .001f) return carryVelocity;
        return carryVelocity + swing / speed * (speed * speed / (speed + Mathf.Max(.01f, throwSoftness)));
    }

    Vector3 ThrowVelocity(Vector3 velocity)
    {
        velocity = Vector3.ClampMagnitude(velocity, Mathf.Max(0f, maxThrowSpeed));
        float speed = velocity.magnitude;
        if (playerCollider && !PickupPlayerCollision.AllowsPassage(grabbedobjects))
        {
            // Reject momentum toward the player's capsule without changing the release position.
            Bounds bounds = playerCollider.bounds;
            float radius = Mathf.Max(bounds.extents.x, bounds.extents.z);
            Vector3 axisPoint = bounds.center;
            float halfAxis = Mathf.Max(0f, bounds.extents.y - radius);
            axisPoint.y = Mathf.Clamp(grabbedobjects.worldCenterOfMass.y,
                bounds.center.y - halfAxis, bounds.center.y + halfAxis);
            Vector3 outward = grabbedobjects.worldCenterOfMass - axisPoint;
            if (outward.sqrMagnitude < .0001f) outward = transform.forward;
            outward.Normalize();
            float radialSpeed = Vector3.Dot(velocity, outward);
            float clearanceSpeed = speed * .25f;
            if (radialSpeed < clearanceSpeed)
                velocity += outward * (clearanceSpeed - radialSpeed);
        }
        return Vector3.ClampMagnitude(velocity, Mathf.Max(0f, maxThrowSpeed));
    }

    void OnDisable()
    {
        Release(false);

    }
}
