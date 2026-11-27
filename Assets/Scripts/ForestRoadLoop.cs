using UnityEngine;

namespace WalkingSimulator.Presentation
{
    public class ForestRoadLoop : MonoBehaviour
    {
        public Transform[] roadSections;
        public Transform[] wheels = new Transform[0];
        public float speed = 4f;
        public float sectionLength = 80f;
        public float wheelRadius = .45f;

        [Header("Car body motion")]
        [Tooltip("Sways on its suspension; empty uses the root of the wheels (the car with its headlights).")]
        public Transform carBody;
        [Tooltip("How much the speed drifts up and down, as a fraction of the speed.")]
        [Range(0f, .5f)] public float speedVariation = .15f;
        [Tooltip("Nose lift in degrees per m/s² of acceleration.")]
        public float accelerationPitch = 1.2f;
        public float idleBounce = .006f;
        public float idleRoll = .35f;
        [Tooltip("Seconds between road bumps (random in this range).")]
        public Vector2 bumpInterval = new Vector2(3.5f, 8f);
        public float bumpDepth = .035f;
        public float bumpPitch = 1.3f;
        public float bumpRoll = .8f;

        private Vector3[] startingPositions;
        private float distance;
        private float windDistance;
        private float time, currentSpeed, acceleration;
        private float nextBump, bumpStart = -10f, bumpSide;
        private Vector3 bodyPosition;
        private Quaternion bodyRotation;

        void Start()
        {
            startingPositions = new Vector3[roadSections.Length];
            for (int i = 0; i < roadSections.Length; i++) startingPositions[i] = roadSections[i].localPosition;
            if (carBody == null && wheels.Length > 0 && wheels[0] != null) carBody = wheels[0].root;
            if (carBody != null) { bodyPosition = carBody.localPosition; bodyRotation = carBody.localRotation; }
            currentSpeed = speed;
            nextBump = Random.Range(bumpInterval.x, bumpInterval.y);
        }

        void Update()
        {
            if (PlayerPrefs.GetInt(GamePreferences.Prefix + "ReducedMotion", 0) == 1) return;
            float dt = Time.unscaledDeltaTime;
            time += dt;

            // The driver eases on and off the throttle; the road speed follows it.
            float targetSpeed = speed * (1f + speedVariation * (Mathf.PerlinNoise(time * .09f, 3.3f) - .5f) * 2f);
            float previous = currentSpeed;
            currentSpeed = Mathf.Lerp(currentSpeed, targetSpeed, 1f - Mathf.Exp(-dt * 1.5f));
            acceleration = Mathf.Lerp(acceleration, (currentSpeed - previous) / Mathf.Max(dt, 1e-4f), 1f - Mathf.Exp(-dt * 4f));

            float travel = currentSpeed * dt;
            windDistance += travel;
            Shader.SetGlobalVector("_CTI_WindPositionOffset", transform.TransformVector(Vector3.forward * windDistance));
            distance = Mathf.Repeat(distance + travel, sectionLength * roadSections.Length);
            for (int i = 0; i < roadSections.Length; i++)
            {
                Vector3 position = startingPositions[i];
                position.z = Mathf.Repeat(position.z - distance + sectionLength, sectionLength * roadSections.Length) - sectionLength;
                roadSections[i].localPosition = position;
            }
            foreach (var wheel in wheels)
                if (wheel != null) wheel.Rotate(Vector3.right, travel / Mathf.Max(.1f, wheelRadius) * Mathf.Rad2Deg, Space.Self);

            MoveBody();
        }

        // Suspension: a light idle wobble, nose lift when speeding up, and now and then a pothole
        // that dips the front first and then the rear, settling with a damped bounce.
        void MoveBody()
        {
            if (carBody == null) return;
            if (time >= nextBump)
            {
                bumpStart = time;
                bumpSide = Random.Range(-1f, 1f);
                nextBump = time + Random.Range(bumpInterval.x, bumpInterval.y);
            }
            float b = time - bumpStart;
            float front = Bump(b), rear = Bump(b - .28f);

            float lift = (Mathf.PerlinNoise(time * 1.6f, 7.1f) - .5f) * 2f * idleBounce - (front + rear) * .5f * bumpDepth;
            float pitch = -acceleration * accelerationPitch + (Mathf.PerlinNoise(time * 1.3f, 2.2f) - .5f) * idleRoll
                + (front - rear) * bumpPitch;
            float roll = (Mathf.PerlinNoise(9.4f, time * 1.1f) - .5f) * 2f * idleRoll + (front + rear) * .5f * bumpSide * bumpRoll;

            carBody.localPosition = bodyPosition + Vector3.up * lift;
            carBody.localRotation = bodyRotation * Quaternion.Euler(pitch, 0f, roll);
        }

        static float Bump(float t)
        {
            if (t < 0f || t > 1.6f) return 0f;
            return Mathf.Exp(-t * 4f) * Mathf.Sin(t * 16f);
        }

        void OnDisable()
        {
            Shader.SetGlobalVector("_CTI_WindPositionOffset", Vector4.zero);
            if (carBody != null) { carBody.localPosition = bodyPosition; carBody.localRotation = bodyRotation; }
        }
    }
}
