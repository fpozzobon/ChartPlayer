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
        const float MarginFrets = 1.5f;
        const float MinWorldWidth = 82.0f;
        const float MinCameraDistance = 70.0f;
        // Farthest the Dynamic view may pull back. Lower = bigger notes, but
        // more notes can fall outside the frame on very wide stretches.
        const float MaxDynamicCameraDistance = 100.0f;
        const float FramePaddingMultiplier = 1.08f;
        // Keep the dynamic view settled through small hand-position changes. The
        // lookahead still expands the frame for upcoming notes, but the camera
        // should not chase every small change in the target range.
        const float PositionSmoothTime = 1.15f;
        const float DistanceSmoothTime = 1.20f;
        const float PositionDeadzoneX = 12.0f;
        const float DistanceDeadzone = 5.0f;

        float positionX = 50.0f;
        float targetX = 50.0f;
        float targetDistance = 72.0f;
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

        public void Update(float minFret, float maxFret, float targetFocusFret, float focusZ, float deltaSeconds, bool snapImmediately, bool holdHorizontalCenter = false)
        {
            float clampedDt = Math.Clamp(SafeFinite(deltaSeconds, 0.016f), 0.0f, 0.1f);
            float safeFocusFret = Math.Clamp(SafeFinite(targetFocusFret, 1.0f), 0.0f, MaxFret);

            float neckMinX = FretPlayerScene3D.GetFretPosition(0.0f);
            float neckMaxX = FretPlayerScene3D.GetFretPosition(MaxFret);
            float neckWidth = neckMaxX - neckMinX;

            float viewMinFret;
            float viewMaxFret;

            switch (Mode)
            {
                case EHighwayCameraMode.FullNeck:
                    viewMinFret = 0.0f;
                    viewMaxFret = MaxFret;
                    break;

                case EHighwayCameraMode.FixedAnchor:
                    viewMinFret = Math.Clamp(SafeFinite(FixedMinFret, 1.0f), 0.0f, MaxFret - 1.0f);
                    viewMaxFret = Math.Clamp(SafeFinite(FixedMaxFret, 12.0f), viewMinFret + 1.0f, MaxFret);
                    break;

                default:
                    if (minFret <= maxFret)
                    {
                        float anchorStart = Math.Clamp(SafeFinite(minFret, 1.0f), 0.0f, MaxFret);
                        float anchorEnd = Math.Clamp(SafeFinite(maxFret, anchorStart + DefaultAnchorWidth), anchorStart, MaxFret);
                        viewMinFret = Math.Max(0.0f, anchorStart - MarginFrets);
                        viewMaxFret = Math.Min(MaxFret, Math.Max(anchorEnd, anchorStart + DefaultAnchorWidth) + MarginFrets);
                    }
                    else
                    {
                        float start = Math.Clamp(safeFocusFret - (DefaultAnchorWidth * 0.5f), 0.0f, MaxFret - DefaultAnchorWidth);
                        viewMinFret = Math.Max(0.0f, start - MarginFrets);
                        viewMaxFret = Math.Min(MaxFret, start + DefaultAnchorWidth + MarginFrets);
                    }
                    break;
            }

            // Compute framing strictly in world X space so exponential fret spacing stays balanced
            float viewLeftX = FretPlayerScene3D.GetFretPosition(viewMinFret);
            float viewRightX = FretPlayerScene3D.GetFretPosition(viewMaxFret);
            float rawSpanX = Math.Max(0.0f, viewRightX - viewLeftX);

            float desiredWidth = (Mode == EHighwayCameraMode.FullNeck)
                ? neckWidth
                : Math.Clamp(Math.Max(MinWorldWidth, rawSpanX), MinWorldWidth, neckWidth);

            float desiredCenterX = (viewLeftX + viewRightX) * 0.5f;
            float halfWidth = desiredWidth * 0.5f;
            desiredCenterX = Math.Clamp(desiredCenterX, neckMinX + halfWidth, neckMaxX - halfWidth);

            float safeFov = Math.Clamp(SafeFinite(FieldOfView, (float)Math.PI / 4.0f), 0.35f, 1.4f);
            FieldOfView = safeFov;

            float aspect = (ViewportWidth > 0 && ViewportHeight > 0)
                ? (float)ViewportWidth / (float)ViewportHeight
                : (16.0f / 9.0f);
            aspect = Math.Clamp(SafeFinite(aspect, 16.0f / 9.0f), 0.5f, 4.0f);

            float halfHorizTan = Math.Max(0.1f, (float)Math.Tan(safeFov * 0.5f) * aspect);
            float requiredDistance = ((desiredWidth * FramePaddingMultiplier) * 0.5f) / halfHorizTan;
            float desiredDistance = SafeFinite(Math.Max(MinCameraDistance, requiredDistance), 72.0f);

            if (Mode == EHighwayCameraMode.Dynamic)
                desiredDistance = Math.Min(desiredDistance, MaxDynamicCameraDistance);

            if (snapImmediately)
            {
                targetX = desiredCenterX;
                targetDistance = desiredDistance;
                positionX = desiredCenterX;
                CameraDistance = desiredDistance;
                positionVelocity = 0.0f;
                distanceVelocity = 0.0f;
            }
            else
            {
                // Keep the current center while the predicted fret range still
                // fits in the existing frame. Small anchor changes then need no
                // camera movement; a real move happens only when upcoming notes
                // approach the edge of the visible area.
                float heldViewHalfWidth = Math.Max(Math.Max(CameraDistance, targetDistance), desiredDistance) * halfHorizTan;
                float heldViewUsableHalfWidth = heldViewHalfWidth * 0.96f;
                bool requiredRangeOutsideHeldView =
                    viewLeftX < targetX - heldViewUsableHalfWidth - PositionDeadzoneX ||
                    viewRightX > targetX + heldViewUsableHalfWidth + PositionDeadzoneX;

                if (Mode != EHighwayCameraMode.Dynamic || (!holdHorizontalCenter && requiredRangeOutsideHeldView))
                    targetX = desiredCenterX;

                if (Mode != EHighwayCameraMode.Dynamic || Math.Abs(desiredDistance - targetDistance) > DistanceDeadzone)
                    targetDistance = desiredDistance;

                float posSmooth = (Mode == EHighwayCameraMode.Dynamic) ? PositionSmoothTime : 0.40f;
                float distSmooth = (Mode == EHighwayCameraMode.Dynamic) ? DistanceSmoothTime : 0.40f;

                positionVelocity = SafeFinite(positionVelocity, 0.0f);
                distanceVelocity = SafeFinite(distanceVelocity, 0.0f);

                positionX = SafeFinite(
                    SmoothDamp(positionX, targetX, ref positionVelocity, posSmooth, clampedDt),
                    targetX);
                CameraDistance = SafeFinite(
                    SmoothDamp(CameraDistance, targetDistance, ref distanceVelocity, distSmooth, clampedDt),
                    targetDistance);
            }

            // Gentle inward angle toward the center of the neck for a natural Rocksmith-like perspective
            float normalizedNeckPos = Math.Clamp((positionX - neckMinX) / Math.Max(1.0f, neckWidth), 0.0f, 1.0f);
            float subtleAngleOffset = (0.5f - normalizedNeckPos) * 8.0f;

            float lookX = SafeFinite(positionX, neckMinX + (neckWidth * 0.5f));
            float camX = SafeFinite(positionX - subtleAngleOffset, lookX);

            float safeFocusDist = Math.Max(1.0f, SafeFinite(FocusDist, 600.0f));
            float camY = SafeFinite(48.0f + (Math.Max(0.0f, CameraDistance - MinCameraDistance) * 0.12f), 50.0f);
            float camZ = SafeFinite(SafeFinite(focusZ, 0.0f) + CameraDistance, CameraDistance);
            float lookZOffset = Math.Max(safeFocusDist * 0.25f, CameraDistance * 1.45f);
            float lookZ = SafeFinite(camZ - lookZOffset, camZ - 150.0f);

            Position = new Vector3(camX, camY, camZ);
            SetLookAt(new Vector3(lookX, 0.0f, lookZ));
        }
    }
}
