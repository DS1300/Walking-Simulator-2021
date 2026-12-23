using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace WalkingSimulator.Presentation
{
    // Opening cutscene seen through the player's own camera (no body or hands): sitting at the wheel, the engine dies,
    // the headlights go off, the driver opens the door, gets out to the left, steps back to the door and shuts it,
    // then walks to the start view. The motion is paced first; the sounds are placed on it (the door clip is split
    // into its opening and its slam). Then the main objective is shown in the middle of the screen with the notes
    // counter under it; the objective fades and the counter glides back to its corner. Controls stay held until then.
    // Uses real time, so it also runs while OpeningStory holds gameplay; the pause menu freezes it and its sounds.
    public sealed class CarArrivalCutscene : MonoBehaviour
    {
        [Tooltip("Car frame at the model origin, +Z front, +X right, scale in meters.")]
        public Transform carModel;
        public Transform driverDoor;
        public Light[] headlights = new Light[0];
        [Tooltip("Lamp glass whose emission is switched off with the headlights.")]
        public Renderer[] lampRenderers = new Renderer[0];

        [Header("Eye positions in meters, car space (x right, y up, z forward)")]
        public Vector3 seatEye = new Vector3(-.45f, 1.1f, .36f);
        public Vector3 doorwayEye = new Vector3(-1.3f, 1.02f, .15f);
        public Vector3 steppedAwayEye = new Vector3(-2.25f, 1.06f, -.3f);
        public Vector3 closingDoorEye = new Vector3(-2.3f, 1.06f, -.2f);

        [Header("Timing (seconds from the start of the cutscene)")]
        public float engineSound = .3f;
        [Tooltip("Where the engine dies inside the engine clip.")]
        public float engineStopsInClip = 2.3f;
        public bool switchOffHeadlights = false;
        public float headlightsOff = 3.1f;
        public float turnToDoor = 3.8f;
        public float doorOpens = 5.3f;
        public float doorOpenTime = 1.1f;
        [Range(10f, 80f)] public float doorAngle = 62f;
        public float getOut = 6f;
        public float stepAway = 7.7f;
        public float faceDoor = 9.2f;
        public float doorShuts = 10.6f;
        public float doorShutTime = .5f;
        public float walkToStart = 11.6f;
        public float walkTime = 2.6f;

        [Header("Door clip sections")]
        public float openClipStart = .35f;
        public float openClipLength = 1.3f;
        [Tooltip("Where the slam is inside the door clip; it lands when the door finishes shutting.")]
        public float slamInClip = 4.6f;
        public float slamLeadIn = .4f;

        [Header("Objective")]
        public string objective = "Main Objective: Collect all the notes";
        public float objectiveScale = 1.9f;
        public float counterScale = 1.5f;
        public float objectiveHold = 2.8f;
        public float counterMoveTime = 1.3f;

        static readonly string[] HeldTypes = { "MouseLook", "HeadBob", "CameraZoom", "LockMouse", "CrosshairGUI", "PlayerController", "PlayerInput", "PlayerMovement", "GrabRotate" };
        static readonly int EmissionColor = Shader.PropertyToID("_EmissionColor");

        // Real time that only advances while the game is not paused.
        float clock;
        bool wasPaused;
        readonly List<AudioSource> sounds = new List<AudioSource>();

        void Update()
        {
            bool paused = PauseMenu.paused;
            if (paused != wasPaused)
            {
                wasPaused = paused;
                sounds.RemoveAll(s => s == null);
                foreach (var s in sounds) if (paused) s.Pause(); else s.UnPause();
            }
            // Capped so the loading hitches right after the scene activates (more so after a skip) do not jump ahead.
            if (!paused) clock += Mathf.Min(Time.unscaledDeltaTime, .1f);
        }

        [Header("Natural motion")]
        [Tooltip("Seconds the head turns ahead of the body moving.")]
        public float headLead = .3f;
        [Tooltip("Slow idle drift of the head in degrees (pitch, yaw, roll).")]
        public Vector3 headDrift = new Vector3(1.2f, 1.8f, .6f);
        [Tooltip("Walking pace to the start view; the walk takes longer than walkTime if the distance needs it.")]
        public float walkSpeed = 1.25f;
        [Tooltip("Meters walked per footstep and the vertical head bob of each step.")]
        public float stepLength = .75f;
        public float stepBob = .03f;

        // Look is stored as pitch/yaw/roll angles in car space so the path can be splined without stops.
        struct Key
        {
            public float time;
            public Vector3 position;
            public Vector3 look;
        }

        // Hermite spline through all keys with time-scaled tangents: one continuous motion, no stop at every key.
        static Vector3 Spline(Key[] keys, float t, System.Func<Key, Vector3> value)
        {
            int n = keys.Length;
            if (t <= keys[0].time) return value(keys[0]);
            if (t >= keys[n - 1].time) return value(keys[n - 1]);
            int i = 0;
            while (t > keys[i + 1].time) i++;
            float dt = Mathf.Max(.01f, keys[i + 1].time - keys[i].time);
            float s = (t - keys[i].time) / dt;
            Vector3 p0 = value(keys[i]), p1 = value(keys[i + 1]);
            Vector3 m0 = Tangent(keys, i, value) * dt, m1 = Tangent(keys, i + 1, value) * dt;
            float s2 = s * s, s3 = s2 * s;
            return (2f * s3 - 3f * s2 + 1f) * p0 + (s3 - 2f * s2 + s) * m0 + (-2f * s3 + 3f * s2) * p1 + (s3 - s2) * m1;
        }

        static Vector3 Tangent(Key[] keys, int i, System.Func<Key, Vector3> value)
        {
            if (i == 0 || i == keys.Length - 1) return Vector3.zero;
            Vector3 a = value(keys[i - 1]), b = value(keys[i]), c = value(keys[i + 1]);
            // A key that holds still (same value as a neighbour) keeps a zero tangent, so the hold does not drift.
            if ((b - a).sqrMagnitude < 1e-6f || (c - b).sqrMagnitude < 1e-6f) return Vector3.zero;
            return (c - a) / Mathf.Max(.01f, keys[i + 1].time - keys[i - 1].time);
        }

        static float Signed(float angle) { return Mathf.Repeat(angle + 180f, 360f) - 180f; }

        public IEnumerator Play(CarArrivalAudio arrival)
        {
            var cam = Camera.main;
            if (cam == null || carModel == null) yield break;
            CameraFade.StartAlphaFade(new Color(0f, 0f, 0f, 0f), false, 0f);

            var camTransform = cam.transform;
            var parent = camTransform.parent;
            var localPosition = camTransform.localPosition;
            var localRotation = camTransform.localRotation;
            var localScale = camTransform.localScale;
            // HeadBob holds the camera at its midpoint height in play, so the view ends there, not at the edit height.
            var bob = cam.GetComponent<HeadBob>();
            if (bob != null) localPosition.y = bob.midpoint;
            var finalPosition = parent != null ? parent.TransformPoint(localPosition) : localPosition;
            var finalRotation = camTransform.rotation;
            float nearClip = cam.nearClipPlane;
            cam.nearClipPlane = .03f;

            var held = new List<Behaviour>();
            var player = cam.GetComponentInParent<CharacterController>();
            foreach (var root in new[] { cam.gameObject, player != null ? player.gameObject : null })
                if (root != null)
                    foreach (var b in root.GetComponentsInChildren<Behaviour>())
                        if (b.enabled && System.Array.IndexOf(HeldTypes, b.GetType().Name) >= 0) { b.enabled = false; held.Add(b); }

            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;

            var notes = FindObjectOfType<Notes>();
            var counter = notes != null ? notes.counter : null;
            float counterAlpha = counter != null ? counter.alpha : 1f;
            if (counter != null) counter.alpha = 0f;

            camTransform.SetParent(null, true);
            var car = carModel;
            float scale = car.lossyScale.y;
            System.Func<Vector3, Vector3> point = p => car.position + car.right * p.x * scale + car.up * p.y * scale + car.forward * p.z * scale;
            var carLook = Quaternion.LookRotation(car.forward, car.up);
            System.Func<float, float, Vector3> look = (pitch, yaw) => new Vector3(pitch, yaw, 0f);
            var finalEuler = (Quaternion.Inverse(carLook) * finalRotation).eulerAngles;
            var finalLook = new Vector3(Signed(finalEuler.x), Signed(finalEuler.y), Signed(finalEuler.z));
            // Unwrap the final yaw next to the previous key so the head takes the short way round.
            finalLook.y = 34f + Signed(finalLook.y - 34f);
            float walkDuration = Mathf.Max(walkTime, Vector3.Distance(point(closingDoorEye), finalPosition) / Mathf.Max(.1f, walkSpeed));
            var keys = new[]
            {
                new Key { time = 0f, position = point(seatEye), look = look(5f, 0f) },
                new Key { time = turnToDoor, position = point(seatEye), look = look(5f, -3f) },
                new Key { time = turnToDoor + 1.3f, position = point(seatEye), look = look(9f, -38f) },
                new Key { time = getOut, position = point(seatEye), look = look(9f, -45f) },
                new Key { time = stepAway, position = point(doorwayEye), look = look(6f, -58f) },
                new Key { time = faceDoor, position = point(steppedAwayEye), look = look(6f, -30f) },
                new Key { time = doorShuts - .3f, position = point(closingDoorEye), look = look(12f, 38f) },
                new Key { time = walkToStart, position = point(closingDoorEye), look = look(10f, 34f) },
                new Key { time = walkToStart + walkDuration, position = finalPosition, look = finalLook },
            };
            System.Func<Key, Vector3> keyPosition = key => key.position;
            System.Func<Key, Vector3> keyLook = key => key.look;
            Vector3 lastPosition = point(seatEye);
            float walked = 0f, gait = 0f;

            var closedDoor = driverDoor != null ? driverDoor.localRotation : Quaternion.identity;
            var lightLevels = new float[headlights.Length];
            for (int i = 0; i < headlights.Length; i++) lightLevels[i] = headlights[i] != null ? headlights[i].intensity : 0f;
            var source = arrival != null ? arrival.GetComponent<SfxAudioSource>() : null;
            if (source != null) sounds.Add(source.GetComponent<AudioSource>());
            bool engineStarted = false, openPlayed = false, slamPlayed = false, lightsDone = false;
            float end = walkToStart + walkDuration;
            float start = clock;

            while (true)
            {
                float t = clock - start;

                if (!engineStarted && t >= engineSound)
                {
                    engineStarted = true;
                    if (source != null && arrival.engineOff != null) source.Play(arrival.engineOff, arrival.engineLevel);
                }
                if (!openPlayed && t >= doorOpens - .15f)
                {
                    openPlayed = true;
                    PlaySection(arrival, openClipStart, openClipLength);
                }
                if (!slamPlayed && t >= doorShuts + doorShutTime - slamLeadIn)
                {
                    slamPlayed = true;
                    PlaySection(arrival, slamInClip - slamLeadIn, -1f);
                }

                if (switchOffHeadlights && !lightsDone && t >= headlightsOff)
                {
                    float k = Mathf.Clamp01((t - headlightsOff) / .2f);
                    for (int i = 0; i < headlights.Length; i++) if (headlights[i] != null) headlights[i].intensity = lightLevels[i] * (1f - k);
                    if (k >= 1f)
                    {
                        lightsDone = true;
                        foreach (var h in headlights) if (h != null) h.enabled = false;
                        var block = new MaterialPropertyBlock();
                        foreach (var r in lampRenderers)
                            if (r != null) { r.GetPropertyBlock(block); block.SetColor(EmissionColor, Color.black); r.SetPropertyBlock(block); }
                    }
                }

                if (driverDoor != null)
                {
                    float open = Smooth(Mathf.Clamp01((t - doorOpens) / doorOpenTime));
                    float shut = Mathf.Clamp01((t - doorShuts) / doorShutTime);
                    float angle = doorAngle * open * (1f - shut * shut);
                    driverDoor.localRotation = closedDoor * Quaternion.Euler(0f, angle, 0f);
                }

                var position = Spline(keys, t, keyPosition);
                // The head leads the body a little, then settles exactly on the final view.
                var angles = Spline(keys, Mathf.Min(t + headLead, end), keyLook);
                float settle = Mathf.Clamp01((end - t) / 1.2f);
                angles += (1f - gait) * Vector3.Scale(headDrift, new Vector3(Mathf.PerlinNoise(t * .35f, 1.7f) - .5f,
                    Mathf.PerlinNoise(4.3f, t * .3f) - .5f, Mathf.PerlinNoise(t * .25f, 8.1f) - .5f) * 2f) * settle;

                // Footsteps follow the distance actually walked; the gait fades in and out with the speed.
                float frame = Mathf.Max(Time.unscaledDeltaTime, 1e-4f);
                float speed = PauseMenu.paused ? 0f : Vector3.ProjectOnPlane(position - lastPosition, Vector3.up).magnitude / frame;
                lastPosition = position;
                walked += speed * frame;
                gait = Mathf.MoveTowards(gait, Mathf.Clamp01(speed / .6f) * settle, frame * 3f);
                float phase = walked / stepLength * Mathf.PI;
                position += Vector3.up * (Mathf.Abs(Mathf.Sin(phase)) - .5f) * stepBob * gait;
                // A small dip when the engine dies and a slow breath while seated.
                float stop = engineSound + engineStopsInClip;
                if (t > stop && t < stop + .6f) position -= car.up * Mathf.Sin((t - stop) / .6f * Mathf.PI) * .012f * scale;
                if (t < getOut) position += car.up * Mathf.Sin(t * 1.4f) * .003f * scale;
                camTransform.SetPositionAndRotation(position, carLook * Quaternion.Euler(angles.x, angles.y, angles.z));

                if (t >= end) break;
                yield return null;
            }

            if (driverDoor != null) driverDoor.localRotation = closedDoor;
            camTransform.SetParent(parent, false);
            camTransform.localPosition = localPosition;
            camTransform.localRotation = localRotation;
            camTransform.localScale = localScale;
            cam.nearClipPlane = nearClip;

            if (counter != null) yield return ShowObjective(counter, counterAlpha);
            foreach (var b in held) if (b != null) b.enabled = true;
        }

        // The objective and a copy of the counter appear large in the middle; the objective fades, the copy glides and
        // shrinks onto the real counter, which then takes over.
        IEnumerator ShowObjective(TMP_Text counter, float counterAlpha)
        {
            var canvas = counter.canvas != null ? counter.canvas.rootCanvas : null;
            if (canvas == null) { counter.alpha = counterAlpha; yield break; }
            var canvasRect = (RectTransform)canvas.transform;
            float baseSize = counter.fontSize;

            var title = Copy(counter, canvasRect, "Objective Text");
            title.text = objective;
            title.fontSize = baseSize * objectiveScale;
            var flying = Copy(counter, canvasRect, "Objective Counter");
            flying.text = counter.text;
            flying.fontSize = baseSize * counterScale;

            var center = canvasRect.TransformPoint(canvasRect.rect.center);
            float lineGap = title.fontSize * .75f * canvasRect.lossyScale.y;
            title.rectTransform.position = center + Vector3.up * lineGap;
            var flyStart = center - Vector3.up * lineGap;
            flying.rectTransform.position = flyStart;

            counter.ForceMeshUpdate();
            var flyEnd = counter.rectTransform.TransformPoint(counter.textBounds.center);

            yield return FadeTexts(0f, 1f, .6f, title, flying);
            yield return Wait(objectiveHold);
            yield return FadeTexts(1f, 0f, .6f, title);
            float start = clock;
            while (true)
            {
                float u = Smooth(Mathf.Clamp01((clock - start) / counterMoveTime));
                flying.rectTransform.position = Vector3.Lerp(flyStart, flyEnd, u);
                flying.fontSize = Mathf.Lerp(baseSize * counterScale, baseSize, u);
                flying.alpha = Mathf.Lerp(1f, counterAlpha, u);
                if (u >= 1f) break;
                yield return null;
            }
            counter.alpha = counterAlpha;
            Destroy(title.gameObject);
            Destroy(flying.gameObject);
        }

        static TMP_Text Copy(TMP_Text source, RectTransform canvasRect, string name)
        {
            var copy = Instantiate(source.gameObject, canvasRect).GetComponent<TMP_Text>();
            copy.name = name;
            var rect = copy.rectTransform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
            rect.sizeDelta = new Vector2(canvasRect.rect.width * .9f, source.fontSize * 3f);
            copy.alignment = TextAlignmentOptions.Center;
            copy.enableWordWrapping = false;
            copy.alpha = 0f;
            return copy;
        }

        IEnumerator Wait(float time)
        {
            float start = clock;
            while (clock - start < time) yield return null;
        }

        IEnumerator FadeTexts(float from, float to, float time, params TMP_Text[] texts)
        {
            float start = clock;
            while (true)
            {
                float u = Mathf.Clamp01((clock - start) / time);
                foreach (var t in texts) t.alpha = Mathf.Lerp(from, to, u);
                if (u >= 1f) yield break;
                yield return null;
            }
        }

        void PlaySection(CarArrivalAudio arrival, float from, float length)
        {
            if (arrival == null || arrival.carDoor == null) return;
            var go = new GameObject("Door Sound");
            go.transform.position = driverDoor != null ? driverDoor.position : transform.position;
            var source = go.AddComponent<AudioSource>();
            source.spatialBlend = 1f;
            source.rolloffMode = AudioRolloffMode.Logarithmic;
            source.clip = arrival.carDoor;
            source.volume = arrival.doorLevel * AudioPreferences.SfxVolume;
            source.time = Mathf.Clamp(from, 0f, arrival.carDoor.length - .05f);
            source.Play();
            sounds.Add(source);
            StartCoroutine(StopSection(source, length < 0f ? arrival.carDoor.length - from : length));
        }

        IEnumerator StopSection(AudioSource source, float length)
        {
            float start = clock;
            float volume = source.volume;
            while (clock - start < length)
            {
                float left = length - (clock - start);
                if (left < .12f) source.volume = volume * left / .12f;
                yield return null;
            }
            Destroy(source.gameObject);
        }

        static float Smooth(float x) { return x * x * (3f - 2f * x); }
    }
}
