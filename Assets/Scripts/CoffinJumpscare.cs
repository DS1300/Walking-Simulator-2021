using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using WalkingSimulator.Presentation;

// Coffin beside the first cabin. The lid glows faintly; clicking it opens it a little like any door, right
// where the player stands. The skeleton inside (a ragdoll) was leaning on the lid: its weight knocks the lid
// open as it topples onto the player and knocks them down with the skull in their face. They shove it
// aside and get back up while its eyes die out. Plays once.
public class CoffinJumpscare : MonoBehaviour
{
    [Header("Coffin")]
    public Transform coffin;
    public Transform lid;
    [Tooltip("Hinge point of the lid; its up axis is the hinge axis.")]
    public Transform lidHinge;
    [Range(40f, 170f)] public float lidOpenAngle = 112f;
    [Min(.05f)] public float lidOpenTime = .2f;
    public Renderer[] lidGlow;
    [Range(0f, 2f)] public float glowIntensity = .35f;
    [Min(0f)] public float glowPulseSpeed = .4f;

    [Header("Skeleton")]
    public Transform skeletonRoot;
    public Rigidbody[] ragdoll;
    public Rigidbody skull;
    public Rigidbody chest;
    public Renderer[] eyes;
    public Light eyeLight;
    [ColorUsage(false, true)] public Color eyeColor = new Color(4f, .08f, .04f);
    public float eyeLightIdle = .8f;
    public float eyeLightFlare = 3f;

    [Header("Player")]
    public PlayerController player;
    public Camera viewCamera;
    [Min(.5f)] public float interactDistance = 2f;
    [Tooltip("The lid can only be opened from in front of it: at most this many degrees off the coffin's open side.")]
    [Range(5f, 90f)] public float maxOpenAngle = 25f;
    [Tooltip("The skeleton falls towards the player, but at most this many degrees away from the coffin's open side.")]
    [Range(0f, 70f)] public float maxFallSideAngle = 40f;

    [Header("Timing (seconds)")]
    [Tooltip("The player pulls the lid open this far, like any door, before the skeleton's weight takes over.")]
    [Range(0f, 20f)] public float crackAngle = 7f;
    public float crackTime = .1f;
    [Tooltip("Lean of the skeleton, degrees, at which the lid is fully knocked open.")]
    [Range(2f, 30f)] public float lidFreeLean = 10f;
    [Tooltip("Tipping speed the skeleton already has when the lid gives way, degrees per second.")]
    public float toppleStartSpeed = 30f;
    public float burstTime = .45f;
    [Range(10f, 70f)] public float toppleAngle = 38f;
    public float fallDuration = .55f;
    public float lieDuration = 1.9f;
    public float shoveDuration = .55f;
    public float sitUpDuration = 1.15f;
    public float standDuration = 1.35f;
    public float fallStart = .1f;

    [Header("Fall")]
    [Tooltip("How far back the player lands, metres.")]
    public float fallBack = .9f;
    [Tooltip("The player never lands further than this from the coffin's centre, so the skeleton still reaches them.")]
    public float maxLandingDistance = 2.05f;
    public float stumbleBack = .3f;
    public float lyingEyeHeight = .2f;
    [Tooltip("Distance of the skull from the eyes while it lies on the player.")]
    public float skullDistance = .3f;
    public float guideStrength = 70f;
    public float guideDamping = 13f;
    public float maxGuideAcceleration = 45f;

    [Header("Audio")]
    public EncounterAudio sounds;
    public EncounterSound lidBurst = new EncounterSound();
    public EncounterSound sting = new EncounterSound();
    public EncounterSound boneRattle = new EncounterSound();
    public EncounterSound bodyFall = new EncounterSound();
    public EncounterSound impactBoom = new EncounterSound();
    public EncounterSound breath = new EncounterSound();
    public EncounterSound shoveRattle = new EncounterSound();
    [Tooltip("Music is lowered from the moment the sting starts.")]
    [Range(0f, 1f)] public float musicLevel = .06f;
    public float musicDuckSeconds = 8f;

    static readonly string[] HeldTypes = { "MouseLook", "HeadBob", "LockMouse", "CrosshairGUI",
        "PlayerController", "PlayerInput", "PlayerMovement", "GrabRotate" };
    static readonly List<CoffinJumpscare> active = new List<CoffinJumpscare>();
    static readonly int EmissionColor = Shader.PropertyToID("_EmissionColor");
    static readonly int Intensity = Shader.PropertyToID("_Intensity");

    public bool Played { get; private set; }
    public bool CanInteract
    {
        get
        {
            return !Played && !PauseMenu.paused && Time.timeScale > 0f && !ShadowEncounterView.InUse &&
                (grab == null || !grab.IsHolding) && (journal == null || !journal.IsReading) && InFront();
        }
    }

    bool InFront()
    {
        Vector3 centre = coffin.GetComponent<Renderer>().bounds.center;
        Vector3 openSide = Vector3.ProjectOnPlane(lid.GetComponent<Renderer>().bounds.center - centre, Vector3.up);
        Vector3 toPlayer = Vector3.ProjectOnPlane(viewCamera.transform.position - centre, Vector3.up);
        return Vector3.Angle(openSide, toPlayer) <= maxOpenAngle;
    }

    // Used by CrosshairGUI to show the hand while the coffin is targeted.
    public static CoffinJumpscare Targeted(Collider collider)
    {
        if (collider == null) return null;
        foreach (var scare in active)
            if (scare.coffin != null && collider.transform.IsChildOf(scare.coffin)) return scare;
        return null;
    }

    GrabRotate grab;
    Notes journal;
    MaterialPropertyBlock block;
    float glowLevel = 1f;
    float eyeLevel;
    float eyeGlow = 1f;
    float lidAngle;
    float lean;
    Vector3 lidStartPosition;
    Quaternion lidStartRotation;

    // camera pose, driven while the scene plays
    Vector3 camPosition;
    float pitch, yaw, roll;
    float shake;
    float noiseSeed;
    bool guiding;
    bool drivingCamera;
    Vector3 skullTarget, chestTarget;

    void OnEnable() { active.Add(this); }
    void OnDisable() { active.Remove(this); }

    void Start()
    {
        grab = FindObjectOfType<GrabRotate>();
        journal = FindObjectOfType<Notes>();
        lidStartPosition = lid.position;
        lidStartRotation = lid.rotation;
        foreach (var body in ragdoll) body.isKinematic = true;
        var playerCollider = player.GetComponent<CharacterController>();
        foreach (var body in ragdoll)
            foreach (var part in body.GetComponents<Collider>())
            {
                if (playerCollider != null) Physics.IgnoreCollision(part, playerCollider);
                foreach (var coffinCollider in coffin.GetComponentsInChildren<Collider>())
                    Physics.IgnoreCollision(part, coffinCollider);
            }
        eyeLevel = eyeLightIdle;
        noiseSeed = Random.value * 100f;
    }

    void Update()
    {
        UpdateGlow();
        UpdateEyes();
        if (CanInteract && Input.GetMouseButtonDown(0) && IsAimedAt()) StartCoroutine(Play());
    }

    bool IsAimedAt()
    {
        Ray aim = viewCamera.ViewportPointToRay(new Vector3(.5f, .5f, 0f));
        RaycastHit hit;
        return Physics.Raycast(aim, out hit, interactDistance, GrabRotate.InteractionLayers, QueryTriggerInteraction.Ignore) &&
            Targeted(hit.collider) == this;
    }

    void UpdateGlow()
    {
        if (block == null) block = new MaterialPropertyBlock();
        float pulse = .75f + .25f * Mathf.Sin(Time.time * glowPulseSpeed * 2f * Mathf.PI);
        block.Clear();
        block.SetFloat(Intensity, glowLevel * glowIntensity * pulse);
        foreach (var glow in lidGlow)
        {
            if (glow == null) continue;
            glow.SetPropertyBlock(block);
            glow.enabled = glowLevel > 0f;
        }
    }

    void UpdateEyes()
    {
        float flicker = .88f + .12f * Mathf.PerlinNoise(Time.time * 9f, noiseSeed);
        // no light through the closed lid: it would give the skeleton away
        if (eyeLight != null)
        {
            eyeLight.intensity = Played ? eyeLevel * eyeGlow * flicker : 0f;
            eyeLight.enabled = eyeLight.intensity > 0f;
        }
        if (block == null) block = new MaterialPropertyBlock();
        block.Clear();
        block.SetColor(EmissionColor, eyeColor * eyeGlow * Mathf.Lerp(1f, 1.6f, eyeLevel / eyeLightFlare) * flicker);
        foreach (var eye in eyes) if (eye != null) eye.SetPropertyBlock(block);
    }

    IEnumerator Play()
    {
        Played = true;
        // the eye light must not pop in and out with the per-object light limit
        if (eyeLight != null) eyeLight.renderMode = LightRenderMode.ForcePixel;

        // the player opens it a crack, like any door, still in control; the crosshair stays hidden until they are up again
        var crosshairs = new List<Behaviour>();
        foreach (var crosshair in FindObjectsOfType<CrosshairGUI>())
            if (crosshair.enabled)
            {
                crosshair.enabled = false;
                crosshairs.Add(crosshair);
            }
        yield return Crack();

        // the skeleton's weight takes over: take the player
        Transform cam = viewCamera.transform;
        Transform camParent = cam.parent;
        Vector3 camLocalPosition = cam.localPosition;
        Quaternion camLocalRotation = cam.localRotation;
        float nearClip = viewCamera.nearClipPlane;
        var held = new List<Behaviour>();
        foreach (var behaviour in player.GetComponentsInChildren<Behaviour>())
            if (behaviour.enabled && System.Array.IndexOf(HeldTypes, behaviour.GetType().Name) >= 0)
            {
                behaviour.enabled = false;
                held.Add(behaviour);
            }
        cam.SetParent(null, true);
        viewCamera.nearClipPlane = .02f;

        // a frame facing the coffin from where the player stands; it falls towards them, out of the open side
        Bounds coffinBounds = coffin.GetComponent<Renderer>().bounds;
        Bounds lidBounds = lid.GetComponent<Renderer>().bounds;
        Vector3 openSide = Vector3.ProjectOnPlane(lidBounds.center - coffinBounds.center, Vector3.up).normalized;
        Vector3 toPlayer = Vector3.ProjectOnPlane(cam.position - coffinBounds.center, Vector3.up);
        Vector3 towardsPlayer = Vector3.RotateTowards(openSide, toPlayer.normalized, maxFallSideAngle * Mathf.Deg2Rad, 0f);
        Vector3 forward = -towardsPlayer;
        Vector3 right = Vector3.Cross(Vector3.up, forward);
        float baseYaw = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
        Vector3 ground = GroundBelow(cam.position);
        Vector3 stand = cam.position;
        Vector3 landing = new Vector3(coffinBounds.center.x, ground.y, coffinBounds.center.z) +
            towardsPlayer * Mathf.Min(toPlayer.magnitude + fallBack, maxLandingDistance);
        Vector3 startEuler = cam.eulerAngles;
        camPosition = cam.position;
        pitch = -Mathf.DeltaAngle(0f, startEuler.x);
        yaw = Mathf.DeltaAngle(baseYaw, startEuler.y);
        roll = 0f;
        StartCoroutine(DriveCamera(cam, baseYaw));
        // look at the upper part of the lid, where a face would be
        Vector3 toLid = lidBounds.center + Vector3.up * lidBounds.extents.y * .55f - stand;
        float lidPitch = Mathf.Atan2(toLid.y, new Vector2(toLid.x, toLid.z).magnitude) * Mathf.Rad2Deg;

        // its weight knocks the lid open as it comes out: wood crack + sting + bones, the music drops right now
        sounds.Play(lidBurst);
        sounds.PlaySting(sting);
        sounds.Play(boneRattle);
        SoundtrackPlayback.DuckFor(musicDuckSeconds, musicLevel);
        var topple = StartCoroutine(Topple(towardsPlayer));
        StartCoroutine(BurstLid());
        StartCoroutine(FadeGlow());
        eyeLevel = eyeLightFlare;
        shake = .5f;
        Vector3 lying = landing + Vector3.up * lyingEyeHeight + right * .12f;
        float lyingPitch = 28f, lyingYaw = -8f, lyingRoll = 13f;
        skullTarget = lying + Look(baseYaw, lyingPitch, lyingYaw) * skullDistance;
        chestTarget = lying + forward * .45f + Vector3.up * .1f;
        Collider body = BodyCollider(lying, forward);
        // flinch, then stumble back while it tips out
        yield return Move(stand - forward * .06f + Vector3.up * .01f, lidPitch + 4f, 0f, 0f, fallStart, Ease.Out);
        yield return Move(stand - forward * stumbleBack + Vector3.up * .02f, lidPitch + 14f, -5f, 3f,
            Mathf.Max(.01f, burstTime - fallStart), Ease.InOut);
        yield return topple;

        // it comes off its feet onto the player, who goes down under it
        guiding = true;
        StartCoroutine(Guide());
        yield return FallWithSkeleton(lying, baseYaw, lyingPitch, lyingYaw, lyingRoll);

        // impact: back on the ground, skull in the face
        sounds.Play(bodyFall);
        sounds.Play(impactBoom);
        sounds.Play(breath);
        shake = 1f;
        StartCoroutine(Struggle(lying, lyingPitch, lyingYaw, lyingRoll));
        yield return new WaitForSeconds(lieDuration);
        guiding = false;

        // shove it aside
        float side = Random.value < .5f ? -1f : 1f;
        Shove(side * right, forward);
        sounds.Play(shoveRattle);
        shake = .35f;
        Destroy(body.gameObject, 1.5f);

        // in one go: shove it off, sit up looking at it, and stand up where they stood, still looking at the bones
        // while the eyes die out
        Vector3 sitting = landing + forward * .15f + Vector3.up * .78f;
        StartCoroutine(EyesOut(shoveDuration + sitUpDuration, standDuration));
        yield return Recover(
            new[] { camPosition, lying + right * side * .05f + Vector3.up * .04f, sitting, stand },
            new[] { pitch, 18f, -24f, 0f },
            new[] { yaw, lyingYaw + side * 22f, side * 30f, 0f },
            new[] { roll, -side * 6f, 2f, 0f },
            new[] { 0f, shoveDuration, shoveDuration + sitUpDuration, shoveDuration + sitUpDuration + standDuration },
            stand, baseYaw);
        shake = 0f;
        drivingCamera = false;
        yield return null;

        // hand the player back where they stand now
        Quaternion view = cam.rotation;
        Vector3 look = cam.forward;
        look.y = 0f;
        var controller = player.GetComponent<CharacterController>();
        if (controller != null) controller.enabled = false;
        player.transform.position += stand - camParent.TransformPoint(camLocalPosition);
        if (controller != null) controller.enabled = true;
        if (look.sqrMagnitude > .001f) player.transform.rotation = Quaternion.LookRotation(look);
        cam.SetParent(camParent, false);
        cam.localPosition = camLocalPosition;
        cam.localRotation = camLocalRotation;
        cam.rotation = view;
        viewCamera.nearClipPlane = nearClip;
        foreach (var mouseLook in player.GetComponentsInChildren<MouseLook>(true)) mouseLook.MatchCurrentRotation();
        var movement = player.GetComponent<PlayerMovement>();
        if (movement != null) movement.ForgetPreviousTransforms();
        foreach (var behaviour in held) if (behaviour != null) behaviour.enabled = true;
        foreach (var crosshair in crosshairs) if (crosshair != null) crosshair.enabled = true;
    }

    IEnumerator EyesOut(float delay, float seconds)
    {
        yield return new WaitForSeconds(delay);
        float elapsed = 0f;
        while (elapsed < seconds)
        {
            elapsed += Time.deltaTime;
            eyeGlow = 1f - Mathf.SmoothStep(0f, 1f, elapsed / seconds);
            yield return null;
        }
        eyeGlow = 0f;
    }

    // ---------- camera ----------

    enum Ease { Out, InOut, Fall }

    static Vector3 Look(float baseYaw, float p, float y)
    {
        return Quaternion.Euler(-p, baseYaw + y, 0f) * Vector3.forward;
    }

    IEnumerator Move(Vector3 position, float toPitch, float toYaw, float toRoll, float seconds, Ease ease)
    {
        Vector3 fromPosition = camPosition;
        float fromPitch = pitch, fromYaw = yaw, fromRoll = roll;
        float elapsed = 0f;
        while (elapsed < seconds)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / Mathf.Max(.01f, seconds));
            float move = Shape(t, ease);
            // the head leads the body a little, like a real person turning and moving
            float head = Shape(Mathf.Clamp01(t * 1.25f), ease == Ease.Fall ? Ease.Out : ease);
            camPosition = Vector3.LerpUnclamped(fromPosition, position, move);
            pitch = Mathf.LerpUnclamped(fromPitch, toPitch, head);
            yaw = Mathf.LerpUnclamped(fromYaw, toYaw, head);
            roll = Mathf.LerpUnclamped(fromRoll, toRoll, move);
            yield return null;
        }
    }

    IEnumerator FallWithSkeleton(Vector3 lying, float baseYaw, float endPitch, float endYaw, float endRoll)
    {
        Vector3 start = camPosition;
        Vector3 forward = Look(baseYaw, 0f, 0f);
        Collider skullCollider = skull.GetComponent<Collider>();
        float startHeadY = skull.transform.position.y;
        float drop = Mathf.Max(.01f, startHeadY - skullTarget.y);
        float startPitch = pitch, startYaw = yaw, startRoll = roll;
        float progress = 0f, progressSpeed = 0f;
        float elapsed = 0f;
        do
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / Mathf.Max(.01f, fallDuration));
            Vector3 head = skull.transform.position;
            float headDrop = Mathf.Clamp01((startHeadY - head.y) / drop);
            float follow = Mathf.SmoothDamp(progress, Mathf.Max(progress, headDrop), ref progressSpeed, .045f);
            progress = Mathf.Max(t * t, follow);
            camPosition = Vector3.Lerp(start, lying, progress);

            // Keep the near side of the moving skull ahead of the eyes as it swings out.
            Bounds headBounds = skullCollider.bounds;
            float depthRadius = Mathf.Abs(forward.x) * headBounds.extents.x +
                Mathf.Abs(forward.z) * headBounds.extents.z;
            float clearance = Mathf.Max(depthRadius + viewCamera.nearClipPlane + .05f, skullDistance);
            float depth = Vector3.Dot(headBounds.center - camPosition, forward);
            float retreat = Mathf.Max(0f, clearance - depth);
            float landingBlend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.78f, 1f, t));
            camPosition -= forward * (retreat * (1f - landingBlend));

            Vector3 direction = head - camPosition;
            float horizontal = new Vector2(direction.x, direction.z).magnitude;
            float aimPitch = Mathf.Atan2(direction.y, horizontal) * Mathf.Rad2Deg;
            float aimYaw = Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg - baseYaw;
            float acquire = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, .27f, t));
            aimPitch = Mathf.LerpAngle(startPitch, aimPitch, acquire);
            aimYaw = Mathf.LerpAngle(startYaw, aimYaw, acquire);
            float settle = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.68f, 1f, t));
            pitch = Mathf.LerpAngle(aimPitch, endPitch, settle);
            yaw = Mathf.LerpAngle(aimYaw, endYaw, settle);
            roll = Mathf.Lerp(startRoll, endRoll, progress);
            yield return null;
        } while (elapsed < fallDuration);
    }

    static float Shape(float t, Ease ease)
    {
        switch (ease)
        {
            case Ease.Out: return 1f - (1f - t) * (1f - t);
            case Ease.Fall: return t * t;   // speeds up like a real fall and stops hard on the ground
            default: return t * t * (3f - 2f * t);
        }
    }

    // One smooth path through the key poses: it only comes to rest at the end, the moves flow into each other.
    // The last pose keeps looking at the bones wherever they settle.
    IEnumerator Recover(Vector3[] positions, float[] pitches, float[] yaws, float[] rolls, float[] times,
        Vector3 stand, float baseYaw)
    {
        int last = times.Length - 1;
        float elapsed = 0f;
        while (elapsed < times[last])
        {
            elapsed += Time.deltaTime;
            Vector3 toHeap = chest.position - stand;
            yaws[last] = Mathf.DeltaAngle(baseYaw, Mathf.Atan2(toHeap.x, toHeap.z) * Mathf.Rad2Deg);
            pitches[last] = Mathf.Clamp(Mathf.Atan2(toHeap.y, new Vector2(toHeap.x, toHeap.z).magnitude) * Mathf.Rad2Deg, -55f, 0f);
            float time = Mathf.Min(elapsed, times[last]);
            int i = 0;
            while (i < last - 1 && time > times[i + 1]) i++;
            float h = times[i + 1] - times[i];
            float s = (time - times[i]) / h;
            camPosition = Hermite(positions, times, i, s, h);
            pitch = Hermite(pitches, times, i, s, h);
            yaw = Hermite(yaws, times, i, s, h);
            roll = Hermite(rolls, times, i, s, h);
            yield return null;
        }
    }

    // cubic Hermite between key i and i + 1; at the inner keys the speed carries on, at the first and last it is zero
    static Vector3 Hermite(Vector3[] k, float[] t, int i, float s, float h)
    {
        return new Vector3(Hermite(System.Array.ConvertAll(k, v => v.x), t, i, s, h),
            Hermite(System.Array.ConvertAll(k, v => v.y), t, i, s, h),
            Hermite(System.Array.ConvertAll(k, v => v.z), t, i, s, h));
    }

    static float Hermite(float[] k, float[] t, int i, float s, float h)
    {
        int last = k.Length - 1;
        float m0 = i == 0 ? 0f : (k[i + 1] - k[i - 1]) / (t[i + 1] - t[i - 1]);
        float m1 = i + 1 == last ? 0f : (k[i + 2] - k[i]) / (t[i + 2] - t[i]);
        float s2 = s * s, s3 = s2 * s;
        return (2f * s3 - 3f * s2 + 1f) * k[i] + (s3 - 2f * s2 + s) * h * m0 +
            (-2f * s3 + 3f * s2) * k[i + 1] + (s3 - s2) * h * m1;
    }

    IEnumerator DriveCamera(Transform cam, float baseYaw)
    {
        drivingCamera = true;
        float time = 0f;
        while (drivingCamera)
        {
            time += Time.deltaTime;
            shake = Mathf.MoveTowards(shake, 0f, Time.deltaTime * 1.4f);
            // panicked breathing and a shaking head, strongest right after the hits
            float breath = Mathf.Sin(time * 5.2f) * .006f;
            float s = shake * shake;
            Vector3 jitter = new Vector3(Noise(time * 23f, 0f), Noise(time * 23f, 1f), Noise(time * 23f, 2f)) * .035f * s;
            float drift = Noise(time * .7f, 3f);
            cam.position = camPosition + Vector3.up * breath + jitter;
            cam.rotation = Quaternion.Euler(-(pitch + drift * 1.5f + Noise(time * 19f, 4f) * 6f * s),
                baseYaw + yaw + Noise(time * .6f, 5f) * 2f + Noise(time * 17f, 6f) * 6f * s,
                roll + Noise(time * 15f, 7f) * 4f * s);
            yield return null;
        }
    }

    float Noise(float t, float channel) { return Mathf.PerlinNoise(t, noiseSeed + channel * 13.7f) * 2f - 1f; }

    // small panicked head moves while pinned under the skeleton
    IEnumerator Struggle(Vector3 lying, float p, float y, float r)
    {
        float elapsed = 0f;
        while (elapsed < lieDuration)
        {
            elapsed += Time.deltaTime;
            camPosition = lying + Vector3.up * Mathf.Sin(elapsed * 7f) * .006f;
            pitch = p + Mathf.Sin(elapsed * 2.1f) * 3f;
            yaw = y + Mathf.Sin(elapsed * 1.3f + 1f) * 6f;
            roll = r;
            if (elapsed > .5f && elapsed < .6f) shake = .6f;
            yield return null;
        }
    }

    // ---------- lid ----------

    void SetLid(float angle)
    {
        lidAngle = angle;
        Quaternion turn = Quaternion.AngleAxis(angle, lidHinge.up);
        lid.position = lidHinge.position + turn * (lidStartPosition - lidHinge.position);
        lid.rotation = turn * lidStartRotation;
    }

    // the player pulls the lid open a crack, gaining speed like any door being opened
    IEnumerator Crack()
    {
        float elapsed = 0f;
        while (elapsed < crackTime)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / crackTime);
            SetLid(crackAngle * t * t);
            yield return null;
        }
    }

    // the skeleton's lean shoves the lid ahead of it; it hits its stop and bounces back a little
    IEnumerator BurstLid()
    {
        float from = lidAngle;
        float free = Mathf.Min(lidFreeLean, toppleAngle);
        while (lean < free)
        {
            float push = lean / free;
            SetLid(Mathf.Lerp(from, lidOpenAngle, 1f - (1f - push) * (1f - push)));
            yield return null;
        }
        float elapsed = 0f;
        while (elapsed < lidOpenTime * 1.5f)
        {
            elapsed += Time.deltaTime;
            float t = elapsed / lidOpenTime;
            SetLid(lidOpenAngle * (1f - .12f * Mathf.Sin(Mathf.Min(1f, t / 1.5f) * Mathf.PI) * Mathf.Exp(-t)));
            yield return null;
        }
    }

    IEnumerator FadeGlow()
    {
        while (glowLevel > 0f)
        {
            glowLevel = Mathf.MoveTowards(glowLevel, 0f, Time.deltaTime * 4f);
            yield return null;
        }
    }

    // ---------- skeleton ----------

    // Stiff at first and already moving (it was leaning on the lid), it tips forward around its feet, faster
    // and faster, and goes limp.
    IEnumerator Topple(Vector3 towardsPlayer)
    {
        Bounds b = skull.GetComponent<Collider>().bounds;
        foreach (var body in ragdoll) b.Encapsulate(body.GetComponent<Collider>().bounds);
        Vector3 pivot = new Vector3(b.center.x, b.min.y, b.center.z) + towardsPlayer * .12f;
        Vector3 axis = Vector3.Cross(Vector3.up, towardsPlayer).normalized;
        Quaternion startRotation = skeletonRoot.rotation;
        Vector3 startPosition = skeletonRoot.position;
        float acceleration = 2f * (toppleAngle - toppleStartSpeed * burstTime) / (burstTime * burstTime);
        float elapsed = 0f;
        while (elapsed < burstTime)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Min(elapsed, burstTime);
            lean = toppleStartSpeed * t + .5f * acceleration * t * t;
            Quaternion turn = Quaternion.AngleAxis(lean, axis);
            skeletonRoot.position = pivot + turn * (startPosition - pivot);
            skeletonRoot.rotation = turn * startRotation;
            yield return null;
        }
        // let go with the speed it already has
        Vector3 spin = axis * ((toppleStartSpeed + acceleration * burstTime) * Mathf.Deg2Rad);
        foreach (var body in ragdoll)
        {
            body.isKinematic = false;
            body.velocity = Vector3.Cross(spin, body.worldCenterOfMass - pivot);
            body.angularVelocity = spin;
        }
    }

    // Springs pull the skull and chest onto the player, the limbs follow by themselves.
    IEnumerator Guide()
    {
        var wait = new WaitForFixedUpdate();
        while (guiding)
        {
            Pull(skull, skullTarget);
            Pull(chest, chestTarget);
            yield return wait;
        }
    }

    void Pull(Rigidbody body, Vector3 target)
    {
        Vector3 acceleration = (target - body.worldCenterOfMass) * guideStrength - body.velocity * guideDamping;
        body.AddForce(Vector3.ClampMagnitude(acceleration, maxGuideAcceleration), ForceMode.Acceleration);
    }

    void Shove(Vector3 aside, Vector3 forward)
    {
        skull.AddForce(aside * 3.2f + Vector3.up * 1.4f + forward * .4f, ForceMode.VelocityChange);
        chest.AddForce(aside * 2.6f + Vector3.up * 1.2f + forward * .6f, ForceMode.VelocityChange);
    }

    // Stands in for the player's body on the ground so the skeleton drapes over it.
    Collider BodyCollider(Vector3 lying, Vector3 forward)
    {
        var holder = new GameObject("Coffin Jumpscare Player Body");
        holder.transform.position = lying + forward * .7f - Vector3.up * .06f;
        holder.transform.rotation = Quaternion.LookRotation(Vector3.up, forward);
        var capsule = holder.AddComponent<CapsuleCollider>();
        capsule.direction = 1;
        capsule.radius = .17f;
        capsule.height = 1.6f;
        var playerCollider = player.GetComponent<CharacterController>();
        if (playerCollider != null) Physics.IgnoreCollision(capsule, playerCollider);
        return capsule;
    }

    Vector3 GroundBelow(Vector3 from)
    {
        var hits = Physics.RaycastAll(from, Vector3.down, 4f, ~0, QueryTriggerInteraction.Ignore);
        System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
        foreach (var hit in hits)
        {
            if (hit.collider.GetComponentInParent<PlayerController>() != null) continue;
            if (hit.rigidbody != null && System.Array.IndexOf(ragdoll, hit.rigidbody) >= 0) continue;
            return hit.point;
        }
        return from - Vector3.up * 1.6f;
    }
}
