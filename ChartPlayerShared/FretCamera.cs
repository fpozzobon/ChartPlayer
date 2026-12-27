using System;
using System.Numerics;

namespace ChartPlayer
{
    public enum EHighwayCameraMode
    {
        Dynamic,
        FixedAnchor,
        FullNeck
    }

    public class FretCamera : Camera3D
    {
        public float CameraDistance { get; private set; } = 70;
        public float FocusDist { get; set; } = 600;
        public EHighwayCameraMode Mode { get; set; } = EHighwayCameraMode.Dynamic;
        public float FixedMinFret { get; set; } = 1;
        public float FixedMaxFret { get; set; } = 12;

        const float MaxFret = 24.0f;
        const float DefaultAnchorWidth = 4.0f;
        const float MinSpanFrets = 9.0f;
        const float MarginFrets = 2.0f;
        const float PositionSmoothTime = 0.85f;
        const float DistanceSmoothTime = 1.15f;

        float smoothedTargetPositionFret = MinSpanFrets * 0.5f;
        float smoothedTargetDistance = 77.0f;
        float positionFret = MinSpanFrets * 0.5f;
        float positionVelocity = 0.0f;
        float distanceVelocity = 0.0f;

        public FretCamera()
        {
            Position = new Vector3(0, 0, 5);
            Up = Vector3.UnitY;
            Forward = new Vector3(0, 0, -1);
            FieldOfView = (float)Math.PI / 4.0f;
        }

        static float SafeFinite(float value, float fallback)
        {
            return (float.IsNaN(value) || float.IsInfinity(value)) ? fallback : value;
        }

        static float SmoothStep(float edge0, float edge1, float x)
        {
            float t = Math.Clamp((x - edge0) / (edge1 - edge0), 0.0f, 1.0f);
            return t * t * (3.0f - (2.0f * t));
        }

        static float SmoothDamp(float current, float target, ref float velocity, float smoothTime, float deltaTime)
        {
            smoothTime = Math.Max(0.0001f, smoothTime);
            float omega = 2.0f / smoothTime;
            float x = omega * deltaTime;
            float exp = 1.0f / (1.0f + x + (0.48f * x * x) + (0.235f * x * x * x));
            float change = current - target;
            float temp = (velocity + (omega * change)) * deltaTime;
            velocity = (velocity - (omega * temp)) * exp;
            return target + ((change + temp) * exp);
        }

        public void Update(float minFret, float maxFret, float targetFocusFret, float focusZ, float deltaSeconds, bool snapImmediately)
        {
            float clampedDt = Math.Clamp(SafeFinite(deltaSeconds, 0.016f), 0.0f, 0.1f);
            float safeFocusFret = Math.Clamp(SafeFinite(targetFocusFret, 1.0f), 0.0f, MaxFret);

            float anchorStart;
            float anchorEnd;

            switch (Mode)
            {
                case EHighwayCameraMode.FullNeck:
                    anchorStart = 0.0f;
                    anchorEnd = MaxFret;
                    break;

                case EHighwayCameraMode.FixedAnchor:
                    float maxAllowedStart = MaxFret - MinSpanFrets;
                    anchorStart = Math.Clamp(SafeFinite(FixedMinFret, 1.0f), 0.0f, maxAllowedStart);
                    anchorEnd = Math.Clamp(SafeFinite(FixedMaxFret, 12.0f), anchorStart + MinSpanFrets, MaxFret);
                    break;

                default:
                    if (minFret <= maxFret)
                    {
                        anchorStart = Math.Clamp(SafeFinite(minFret, 1.0f), 0.0f, MaxFret);
                        float rawEnd = Math.Clamp(SafeFinite(maxFret, anchorStart + DefaultAnchorWidth), anchorStart, MaxFret);
                        anchorEnd = Math.Min(MaxFret, Math.Max(rawEnd, anchorStart + DefaultAnchorWidth));
                    }
                    else
                    {
                        anchorStart = Math.Clamp(safeFocusFret, 0.0f, MaxFret - DefaultAnchorWidth);
                        anchorEnd = anchorStart + DefaultAnchorWidth;
                    }
                    break;
            }

            float paddedWidth = (anchorEnd - anchorStart) + (MarginFrets * 2.0f);
            float span = (Mode == EHighwayCameraMode.FullNeck)
                ? MaxFret
                : Math.Clamp(Math.Max(MinSpanFrets, paddedWidth), MinSpanFrets, MaxFret);

            // Pin desiredMin strictly to [0, MaxFret - span] so low anchors park cleanly at the nut
            float maxDesiredMin = Math.Max(0.0f, MaxFret - span);
            float desiredMin = Math.Clamp(anchorStart - MarginFrets, 0.0f, maxDesiredMin);
            float desiredMax = desiredMin + span;

            float fretDist = Math.Max(0.0f, span - 10.0f);
            float rawTargetDistance = SafeFinite(65.0f + (Math.Max(fretDist, 4.0f) * 3.0f), 77.0f);
            float halfSpan = span * 0.5f;
            float rawTargetPositionFret = Math.Clamp(
                SafeFinite((desiredMin + desiredMax) * 0.5f, halfSpan),
                halfSpan,
                MaxFret - halfSpan);

            smoothedTargetPositionFret = rawTargetPositionFret;
            smoothedTargetDistance = rawTargetDistance;

            if (snapImmediately)
            {
                positionFret = smoothedTargetPositionFret;
                CameraDistance = smoothedTargetDistance;
                positionVelocity = 0.0f;
                distanceVelocity = 0.0f;
            }
            else
            {
                float posSmooth = (Mode == EHighwayCameraMode.Dynamic) ? PositionSmoothTime : 0.45f;
                float distSmooth = (Mode == EHighwayCameraMode.Dynamic) ? DistanceSmoothTime : 0.45f;

                positionVelocity = SafeFinite(positionVelocity, 0.0f);
                distanceVelocity = SafeFinite(distanceVelocity, 0.0f);

                positionFret = SafeFinite(
                    SmoothDamp(positionFret, smoothedTargetPositionFret, ref positionVelocity, posSmooth, clampedDt),
                    smoothedTargetPositionFret);
                CameraDistance = SafeFinite(
                    SmoothDamp(CameraDistance, smoothedTargetDistance, ref distanceVelocity, distSmooth, clampedDt),
                    smoothedTargetDistance);
            }

            float safeFov = SafeFinite(FieldOfView, (float)Math.PI / 4.0f);
            FieldOfView = Math.Clamp(safeFov, 0.35f, 1.4f);

            // Slight inward camera offset near the nut that levels out smoothly up the neck
            float offsetBlend = SmoothStep(MinSpanFrets * 0.5f, 12.0f, positionFret);
            float highOffset = Math.Clamp((10.0f - positionFret) / 8.0f, -1.0f, 0.0f);
            float fretOffset = 0.2f + ((highOffset - 0.2f) * offsetBlend);

            float lookFret = Math.Clamp(positionFret, 0.0f, MaxFret);
            float camFret = Math.Clamp(positionFret + fretOffset, 0.0f, MaxFret);

            float lookX = SafeFinite(FretPlayerScene3D.GetFretPosition(lookFret), 0.0f);
            float camX = SafeFinite(FretPlayerScene3D.GetFretPosition(camFret), lookX);

            float safeFocusDist = Math.Max(1.0f, SafeFinite(FocusDist, 600.0f));
            float camZ = SafeFinite(SafeFinite(focusZ, 0.0f) + CameraDistance, CameraDistance);
            float lookZ = SafeFinite(camZ - (safeFocusDist * 0.3f), camZ - 180.0f);

            Position = new Vector3(camX, 50.0f, camZ);
            SetLookAt(new Vector3(lookX, 0.0f, lookZ));
        }
    }
}
