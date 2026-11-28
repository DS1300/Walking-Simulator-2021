using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// A coffin whose lid opens like the jumpscare coffin's (same glow, same opening sound), with nothing jumping out.
// Click the glowing lid up close: it gives a little, then swings open, hits its stop and bounces back a little.
public class OpenableCoffin : MonoBehaviour
{
    [Header("Coffin")]
    public Transform coffin;
    public Transform lid;
    [Tooltip("Hinge point of the lid; its up axis is the hinge axis.")]
    public Transform lidHinge;
    [Range(40f, 170f)] public float lidOpenAngle = 155f;
    [Range(0f, 20f)] public float crackAngle = 7f;
    public float crackTime = .1f;
    [Min(.05f)] public float lidOpenTime = .35f;
    [Min(.5f)] public float interactDistance = .95f;

    [Header("Glow")]
    public Renderer[] lidGlow;
    [Range(0f, 2f)] public float glowIntensity = .35f;
    [Min(0f)] public float glowPulseSpeed = .4f;

    [Header("Audio")]
    public AudioSource audioSource;
    public AudioClip openSound;
    [Range(0f, 1f)] public float openVolume = 1f;

    static readonly List<OpenableCoffin> active = new List<OpenableCoffin>();
    static readonly int Intensity = Shader.PropertyToID("_Intensity");

    public bool Opened { get; private set; }
    public bool CanInteract
    {
        get
        {
            return !Opened && !PauseMenu.paused && Time.timeScale > 0f && !ShadowEncounterView.InUse &&
                (grab == null || !grab.IsHolding) && (journal == null || !journal.IsReading);
        }
    }

    // Used by CrosshairGUI to show the hand while the coffin is targeted.
    public static OpenableCoffin Targeted(Collider collider)
    {
        if (collider == null) return null;
        foreach (var openable in active)
            if (openable.coffin != null && collider.transform.IsChildOf(openable.coffin)) return openable;
        return null;
    }

    [Header("Player")]
    [Tooltip("The player's camera; the main camera when empty.")]
    public Camera viewCamera;

    GrabRotate grab;
    Notes journal;
    MaterialPropertyBlock block;
    float glowLevel = 1f;
    float lidAngle;
    Vector3 lidStartPosition;
    Quaternion lidStartRotation;

    void OnEnable() { active.Add(this); }
    void OnDisable() { active.Remove(this); }

    void Start()
    {
        if (viewCamera == null) viewCamera = Camera.main;
        grab = FindObjectOfType<GrabRotate>();
        journal = FindObjectOfType<Notes>();
        lidStartPosition = lid.position;
        lidStartRotation = lid.rotation;
    }

    void Update()
    {
        UpdateGlow();
        if (CanInteract && Input.GetMouseButtonDown(0) && IsAimedAt()) StartCoroutine(Open());
    }

    bool IsAimedAt()
    {
        if (viewCamera == null) return false;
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

    void SetLid(float angle)
    {
        lidAngle = angle;
        Quaternion turn = Quaternion.AngleAxis(angle, lidHinge.up);
        lid.position = lidHinge.position + turn * (lidStartPosition - lidHinge.position);
        lid.rotation = turn * lidStartRotation;
    }

    IEnumerator Open()
    {
        Opened = true;
        if (audioSource != null && openSound != null) audioSource.PlayOneShot(openSound, openVolume);
        // it gives a little, like any door being pulled
        float elapsed = 0f;
        while (elapsed < crackTime)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / crackTime);
            SetLid(crackAngle * t * t);
            glowLevel = 1f - t * .5f;
            yield return null;
        }
        // swings open, hits its stop and bounces back a little
        float from = lidAngle;
        elapsed = 0f;
        while (elapsed < lidOpenTime * 2.5f)
        {
            elapsed += Time.deltaTime;
            float t = elapsed / lidOpenTime;
            glowLevel = Mathf.MoveTowards(glowLevel, 0f, Time.deltaTime * 4f);
            SetLid(t < 1f ? Mathf.Lerp(from, lidOpenAngle, 1f - (1f - t) * (1f - t) * (1f - t))
                : lidOpenAngle * (1f - .12f * Mathf.Sin(Mathf.Min(1f, (t - 1f) / 1.5f) * Mathf.PI) * Mathf.Exp(-(t - 1f))));
            yield return null;
        }
        glowLevel = 0f;
    }
}
