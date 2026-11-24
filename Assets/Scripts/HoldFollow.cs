using UnityEngine;

// Follow helpers for objects held with GrabRotate.
public static class HoldFollow
{
    // A value that only changes once per frame, read in FixedUpdate and predicted ahead.
    public struct FrameSignal
    {
        Vector3 value, previous;
        float time, previousTime;
        int frame;

        public void Sample(Vector3 current, float lastFrameTime, int frameCount)
        {
            if (frameCount == frame)
                return;

            previous = frame > 0 ? value : current;
            previousTime = frame > 0 ? time : lastFrameTime;
            value = current;
            time = lastFrameTime;
            frame = frameCount;
        }

        public Vector3 At(float moment)
        {
            float span = time - previousTime;
            if (span <= 0f)
                return value;

            return Vector3.LerpUnclamped(previous, value, 1f + Mathf.Clamp(moment - time, 0f, .05f) / span);
        }
    }

    public struct FrameRotation
    {
        Quaternion value, previous;
        float time, previousTime;
        int frame;

        public void Sample(Quaternion current, float lastFrameTime, int frameCount)
        {
            if (frameCount == frame)
                return;

            previous = frame > 0 ? value : current;
            previousTime = frame > 0 ? time : lastFrameTime;
            value = current;
            time = lastFrameTime;
            frame = frameCount;
        }

        public Quaternion At(float moment)
        {
            float span = time - previousTime;
            if (span <= 0f)
                return value;

            return Quaternion.SlerpUnclamped(previous, value, 1f + Mathf.Clamp(moment - time, 0f, .05f) / span);
        }
    }

    // When the object lags far behind a turn, chase around the player instead of through them.
    public static Vector3 ArcTarget(Vector3 position, Vector3 target, Vector3 pivot, float maxStep)
    {
        Vector3 from = Vector3.ProjectOnPlane(position - pivot, Vector3.up);
        Vector3 to = Vector3.ProjectOnPlane(target - pivot, Vector3.up);

        if (from.sqrMagnitude < .01f || to.sqrMagnitude < .01f)
            return target;

        float angle = Vector3.SignedAngle(from, to, Vector3.up);
        if (Mathf.Abs(angle) <= maxStep)
            return target;

        Vector3 direction = Quaternion.AngleAxis(Mathf.Sign(angle) * maxStep, Vector3.up) * from.normalized;
        float radius = Mathf.Max(from.magnitude, to.magnitude);
        return pivot + direction * radius + Vector3.up * (target.y - pivot.y);
    }

    public static Vector3 Velocity(Vector3 position, Vector3 target, Vector3 carry, float strength, float maxSpeed)
    {
        return carry + Vector3.ClampMagnitude((target - position) * strength, maxSpeed);
    }

    public static Vector3 AngularVelocity(Quaternion current, Quaternion target, float strength, float maxSpeed)
    {
        float angle;
        Vector3 axis;
        (target * Quaternion.Inverse(current)).ToAngleAxis(out angle, out axis);

        if (angle > 180f)
            angle -= 360f;

        if (angle * angle < .01f || axis.sqrMagnitude < .0001f)
            return Vector3.zero;

        return Vector3.ClampMagnitude(axis.normalized * angle * Mathf.Deg2Rad * strength, maxSpeed);
    }
}
