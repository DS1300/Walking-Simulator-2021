using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Rendering;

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
    [Tooltip("Faint self-light on the held object so it never turns fully black against the light.")]
    [Range(0f, .3f)] public float heldGlow = .06f;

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
    private bool trackingPlayer, trackingEye;
    private HoldFollow.FrameSignal hold, eye;
    private HoldFollow.FrameRotation view;
    private Vector3 clearance, shownDestination;
    private float lastFrameTime, shownTime, lastEyeHeight;
    private int shownFrame;
    private CharacterController playerCollider;
    private Collider[] heldColliders;
    private float lastPlayerHeight, transitionUntil;
    private bool inTransition, wasKinematic, snapOnce;
    private PlayerController player;
    private PlayerMovement playerMovement;
    private Transform cameraLevel;
    private Vector3 lastCameraLevel;
    private Vector3 localOffset;
    private Quaternion localTurn = Quaternion.identity;
    private readonly List<Collider[]> transitionIgnored = new List<Collider[]>();
    private static readonly Dictionary<Texture, float> textureBrightness = new Dictionary<Texture, float>();
    private readonly List<Renderer> glowRenderers = new List<Renderer>();
    private readonly List<Material[]> glowOriginals = new List<Material[]>();


public bool Holds(Rigidbody body) { return body && grabbedobjects == body; }

    // Read-only state used by the contextual tutorial.
    public bool IsHolding { get { return grabbedobjects != null; } }
    public bool IsRotating { get { return rotating; } }

    // Interaction rays see through the invisible walls that only block the player.
    public static int InteractionLayers { get { return ~LayerMask.GetMask("Player Blocker"); } }

    public static bool CanPickUp(Collider collider)
    {
        return collider != null && collider.CompareTag("Interact") &&
            collider.attachedRigidbody != null && !collider.attachedRigidbody.isKinematic;
    }

    void Start()
    {
        playerCam = Camera.main;
        mouseLook = GetComponentsInChildren<MouseLook>();
        mouseEnabled = new bool[mouseLook.Length];
        player = GetComponent<PlayerController>();
        // Props must not rest on the invisible vault boxes (they hung in the air and vaulting onto them launched
        // the player), so pickups (Default layer) pass through them and fall to the real surface.
        // They land on "Prop Surface" colliders (the real shape of those logs), which the player ignores.
        int vault = LayerMask.NameToLayer("Vault");
        if (vault >= 0) Physics.IgnoreLayerCollision(0, vault, true);
        int propSurface = LayerMask.NameToLayer("Prop Surface");
        if (propSurface >= 0) Physics.IgnoreLayerCollision(gameObject.layer, propSurface, true);
        playerMovement = GetComponent<PlayerMovement>();
        var level = GetComponentInChildren<AnimateCameraLevel>();
        if (level != null) cameraLevel = level.transform;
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
            if (Physics.Raycast(playerAim, out hit, RayLength, InteractionLayers, QueryTriggerInteraction.Ignore)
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

    // Crouching, standing up and vaulting move the body in uneven physics steps while the camera eases smoothly, so
    // the physics follow shook the object. During those moves it is held kinematic and rigid with the camera, then
    // handed back to the physics follow.
    void LateUpdate()
    {
        if (grabbedobjects == null || Destination == null || playerCam == null) return;
        if (playerCollider && playerCollider.height != lastPlayerHeight)
        {
            lastPlayerHeight = playerCollider.height;
            transitionUntil = Time.time + .6f;
        }
        // Standing up keeps easing the camera after the capsule is resized, so the hold lasts while the camera
        // level is still moving. Falls and jumps (off a branch) are held the same way.
        if (cameraLevel != null)
        {
            if ((cameraLevel.localPosition - lastCameraLevel).sqrMagnitude > 1e-8f)
                transitionUntil = Mathf.Max(transitionUntil, Time.time + .15f);
            lastCameraLevel = cameraLevel.localPosition;
        }
        // Any ground loss counts: at a log's edge the ground check flickers while the player drops, and the physics
        // follow shook during it. The hold lasts a moment after landing.
        bool airborne = playerMovement != null && !playerMovement.grounded;
        if (airborne) transitionUntil = Mathf.Max(transitionUntil, Time.time + .25f);
        bool moving = airborne || Time.time < transitionUntil || (player != null &&
            (player.status == Status.vaulting || player.status == Status.sliding ||
             player.status == Status.climbingLedge || player.status == Status.grabbedLedge));
        if (moving && !inTransition)
        {
            inTransition = true;
            // Taken from the pose on screen (the interpolated transform), not the physics pose, which is up to a
            // step ahead and made the object jump when the move started.
            Quaternion camNow = playerCam.transform.rotation;
            Transform shown = grabbedobjects.transform;
            Vector3 shownCenter = shown.position + shown.rotation * grabbedobjects.centerOfMass;
            localOffset = Quaternion.Inverse(camNow) * (shownCenter - Destination.position);
            localTurn = Quaternion.Inverse(camNow) * shown.rotation * Quaternion.Inverse(viewRotation);
            wasKinematic = grabbedobjects.isKinematic;
            grabbedobjects.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            grabbedobjects.isKinematic = true;
            grabbedobjects.interpolation = RigidbodyInterpolation.None;
            // A kinematic prop would shove the player's capsule, so they ignore each other for the move.
            foreach (var held in grabbedobjects.GetComponentsInChildren<Collider>())
                foreach (var own in GetComponentsInChildren<Collider>())
                    if (held != own && !Physics.GetIgnoreCollision(held, own))
                    {
                        Physics.IgnoreCollision(held, own, true);
                        transitionIgnored.Add(new Collider[] { held, own });
                    }
        }
        else if (!moving && inTransition)
        {
            EndTransition();
            return;
        }
        if (!inTransition) return;
        float ease = 1f - Mathf.Exp(-12f * Time.deltaTime);
        localOffset = Vector3.Lerp(localOffset, Vector3.zero, ease);
        localTurn = Quaternion.Slerp(localTurn, Quaternion.identity, ease);
    }

    void OnEnable() { RenderPipelineManager.beginCameraRendering += PlaceForRender; }

    // Rigid with the camera; only the leftover offset from the physics hold is eased out, in camera space. Placed just
    // before the camera renders, after every script (head bob too) has moved it, so it never lags a frame.
    void PlaceForRender(ScriptableRenderContext context, Camera camera)
    {
        if (camera != playerCam || grabbedobjects == null || Destination == null) return;
        if (inTransition || snapOnce)
        {
            Transform body = grabbedobjects.transform;
            Quaternion cam = playerCam.transform.rotation;
            body.rotation = cam * localTurn * viewRotation;
            body.position = Destination.position + cam * localOffset - body.rotation * grabbedobjects.centerOfMass;
        }
        // The hold point as it is shown, for the physics follow's height.
        shownDestination = Destination.position;
        shownTime = Time.time;
        shownFrame = Time.frameCount;
    }

    void EndTransition()
    {
        if (!inTransition) return;
        inTransition = false;
        // Until the first physics step places it, the object is still placed with the camera each frame; left alone it
        // showed last frame's pose, a centimetre behind while walking.
        snapOnce = true;
        foreach (var pair in transitionIgnored)
            if (pair[0] != null && pair[1] != null) Physics.IgnoreCollision(pair[0], pair[1], false);
        transitionIgnored.Clear();
        if (grabbedobjects == null) return;
        grabbedobjects.isKinematic = wasKinematic;
        grabbedobjects.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        grabbedobjects.interpolation = RigidbodyInterpolation.Interpolate;
        // Hand back moving with the player's walk only (a landing's fall speed made it swing for a second).
        grabbedobjects.velocity = Vector3.ProjectOnPlane(carryVelocity, Vector3.up);
        // The player clearance eases back slowly by design; a stale one from before the move made the object drift
        // fore and aft for a second, so it restarts (it moves out quickly if still needed).
        clearance = Vector3.zero;
        grabbedobjects.angularVelocity = Vector3.zero;
    }

    void PickUp(Rigidbody body)
    {

        grabbedobjects = body;
        playerCollider = GetComponent<CharacterController>();
        lastPlayerHeight = playerCollider ? playerCollider.height : 0f;
        transitionUntil = 0f;
        inTransition = false;
        snapOnce = false;
        AddGlow(body);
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
        trackingEye = false;
        shownFrame = 0;
        hold = new HoldFollow.FrameSignal();
        eye = new HoldFollow.FrameSignal();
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
        float lastCarryY = carryVelocity.y;
        carryVelocity = trackingPlayer
            ? Vector3.ClampMagnitude((playerPosition - lastPlayerPosition) / Time.fixedDeltaTime, 12f)
            : Vector3.zero;
        // Kerbs and stairs lift the player in a single step while the camera smooths it out; the physics follow
        // overshot that jump and shook, so the object is held with the camera through it like a crouch.
        if (trackingPlayer && Mathf.Abs(carryVelocity.y - lastCarryY) > 1.5f)
            transitionUntil = Mathf.Max(transitionUntil, Time.time + .25f);
        lastPlayerPosition = playerPosition;
        trackingPlayer = true;
        // Camera turn and head bob only change once per frame, so predict them for when this step is shown.
        float shownAt = Time.fixedTime + Time.fixedDeltaTime;
        hold.Sample(Destination.position - playerPosition, lastFrameTime, Time.frameCount);
        view.Sample(playerCam.transform.rotation, lastFrameTime, Time.frameCount);
        Vector3 destination = playerPosition + hold.At(shownAt);
        Vector3 carry = carryVelocity;
        // Height follows the hold point as shown, not the body: on slopes and stairs the body moves up and down in
        // uneven steps that HeadBob smooths out of the camera, and following the body shook the object against the view.
        // The shown height (walk bob included) is smooth, so it predicts well. Turning is left to the spring (the drag).
        if (shownFrame > 0)
        {
            eye.Sample(shownDestination, shownTime, shownFrame);
            float eyeHeight = eye.At(shownAt).y;
            destination.y = eyeHeight;
            carry.y = trackingEye ? (eyeHeight - lastEyeHeight) / Time.fixedDeltaTime : 0f;
            lastEyeHeight = eyeHeight;
            trackingEye = true;
        }
        // While crouching, standing up, vaulting or falling, LateUpdate carries the object with the camera. The
        // signals above keep being sampled so the hand-back to this follow starts from current values.
        if (inTransition) return;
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
        if (snapOnce)
        {
            // First step after a crouch, stand-up or fall: the body is put where the follow would have kept it (one
            // step behind the hold point, which the interpolation shows in time with the camera) and moves with the
            // player. Starting from the last shown pose instead made it dip a centimetre and then creep back.
            snapOnce = false;
            Transform shown = grabbedobjects.transform;
            shown.position = target - shown.rotation * grabbedobjects.centerOfMass;
            PushOutOfWorld();
            grabbedobjects.velocity = carry;
        }
        else grabbedobjects.velocity = HoldFollow.Velocity(center, chase, carry, followStrength, followMaxSpeed);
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

    // While held with the camera the object is kinematic and can end up inside a log or wall; released there, a
    // concave collider never pushed it out and it sank in. Moves it out along the shortest way before physics resumes.
    void PushOutOfWorld()
    {
        Transform body = grabbedobjects.transform;
        Collider[] nearby = new Collider[16];
        Physics.SyncTransforms();
        for (int pass = 0; pass < 4; pass++)
        {
            Vector3 push = Vector3.zero;
            foreach (var part in heldColliders)
            {
                if (!part || !part.enabled || part.isTrigger || part.attachedRigidbody != grabbedobjects) continue;
                Bounds bounds = part.bounds;
                int count = Physics.OverlapBoxNonAlloc(bounds.center, bounds.extents, nearby, Quaternion.identity,
                    Physics.AllLayers, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < count; i++)
                {
                    Collider other = nearby[i];
                    if (other.attachedRigidbody == grabbedobjects || other.attachedRigidbody != null && !other.attachedRigidbody.isKinematic
                        || other.transform.IsChildOf(transform)
                        || Physics.GetIgnoreLayerCollision(part.gameObject.layer, other.gameObject.layer)
                        || Physics.GetIgnoreCollision(part, other)) continue;
                    Vector3 direction;
                    float distance;
                    if (Physics.ComputePenetration(part, part.transform.position, part.transform.rotation,
                        other, other.transform.position, other.transform.rotation, out direction, out distance))
                        push += direction * (distance + .005f);
                }
            }
            if (push.sqrMagnitude < 1e-8f) return;
            body.position += push;
            Physics.SyncTransforms();
        }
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
        RemoveGlow();
        EndTransition();
        RestoreCollisions(ignoredCollisions.ToArray());
        ignoredCollisions.Clear();
        if (grabbedobjects == null) return;
        PushOutOfWorld();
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

    // Held objects get temporary material copies with a faint emission of their own texture; released ones get
    // their original materials back. Materials that already glow are left alone.
    void AddGlow(Rigidbody body)
    {
        if (heldGlow <= 0f) return;
        foreach (var renderer in body.GetComponentsInChildren<Renderer>())
        {
            if (renderer is ParticleSystemRenderer) continue;
            var originals = renderer.sharedMaterials;
            var copies = new Material[originals.Length];
            bool changed = false;
            for (int i = 0; i < originals.Length; i++)
            {
                var source = originals[i];
                copies[i] = source;
                if (source == null || !source.HasProperty("_EmissionColor") || source.IsKeywordEnabled("_EMISSION")) continue;
                var copy = new Material(source) { name = source.name + " (Held)" };
                copy.EnableKeyword("_EMISSION");
                Texture baseMap = source.HasProperty("_BaseMap") ? source.GetTexture("_BaseMap")
                    : source.HasProperty("_MainTex") ? source.GetTexture("_MainTex") : null;
                if (copy.HasProperty("_EmissionMap")) copy.SetTexture("_EmissionMap", baseMap);
                Color tint = source.HasProperty("_BaseColor") ? source.GetColor("_BaseColor")
                    : source.HasProperty("_Color") ? source.GetColor("_Color") : Color.white;
                // Scaled by the surface's own brightness, so dark wood and bright bone get the same faint lift.
                float brightness = Brightness(baseMap) * Mathf.Max(.05f, tint.grayscale);
                copy.SetColor("_EmissionColor", tint * Mathf.Min(1.5f, heldGlow * 2f / Mathf.Max(brightness, .04f)));
                copies[i] = copy;
                changed = true;
            }
            if (!changed) continue;
            glowRenderers.Add(renderer);
            glowOriginals.Add(originals);
            renderer.sharedMaterials = copies;
        }
    }

    // Average brightness of a texture (cached): drawn small on the GPU and read back once.
    static float Brightness(Texture texture)
    {
        if (texture == null) return 1f;
        float value;
        if (textureBrightness.TryGetValue(texture, out value)) return value;
        var rt = RenderTexture.GetTemporary(16, 16, 0, RenderTextureFormat.ARGB32);
        Graphics.Blit(texture, rt);
        var previous = RenderTexture.active;
        RenderTexture.active = rt;
        var read = new Texture2D(16, 16, TextureFormat.RGBA32, false);
        read.ReadPixels(new Rect(0, 0, 16, 16), 0, 0);
        RenderTexture.active = previous;
        RenderTexture.ReleaseTemporary(rt);
        float sum = 0f;
        foreach (var c in read.GetPixels()) sum += c.grayscale;
        Destroy(read);
        value = sum / 256f;
        textureBrightness[texture] = value;
        return value;
    }

    void RemoveGlow()
    {
        for (int i = 0; i < glowRenderers.Count; i++)
        {
            var renderer = glowRenderers[i];
            if (renderer == null) continue;
            foreach (var material in renderer.sharedMaterials)
                if (material != null && System.Array.IndexOf(glowOriginals[i], material) < 0) Destroy(material);
            renderer.sharedMaterials = glowOriginals[i];
        }
        glowRenderers.Clear();
        glowOriginals.Clear();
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
        RenderPipelineManager.beginCameraRendering -= PlaceForRender;
        Release(false);

    }
}
