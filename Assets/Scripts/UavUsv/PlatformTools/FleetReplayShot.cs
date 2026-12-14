using UnityEngine;

namespace UavUsv.PlatformTools
{
    // A one-off cutaway in the virtual replay. It only reads displayed actors.
    // The external camera mode stays "overview" throughout the shot.
    internal sealed class FleetReplayShot
    {
        private const float BlendIn = 1.5f;
        private const float Hold = 4.35f;
        private const float BlendOut = 1.8f;
        private enum Stage { Idle, Waiting, Enter, Holding, Returning, Done }
        private Stage stage;
        private bool stopped;
        private double stageStart;
        private bool hasEntered;
        private float returnFrom, weight, distance;
        private Vector3 focus;
        private Quaternion angle;
        private VirtualFleetDeviceState first, second;
        private Motion firstMotion, secondMotion;

        // Continue observing in manual modes. Cancelling a cutaway must not
        // remove the two ships from the next overview.
        public bool IncludePair => hasEntered && stage != Stage.Waiting && stage != Stage.Enter;
        public bool ShowingPair => stage == Stage.Holding;
        public Transform First => CanShow(first) ? first.transform : null;
        public Transform Second => CanShow(second) ? second.transform : null;

        public bool Active => stage == Stage.Enter || stage == Stage.Holding || stage == Stage.Returning;
        private static double Now => Time.unscaledTimeAsDouble;

        public void Reset()
        {
            first = second = null;
            firstMotion = secondMotion = default;
            stopped = false;
            hasEntered = false;
            stage = Stage.Idle;
            weight = 0f;
        }

        public void OnMission(string state, bool overview)
        {
            // Playback can stop on the terminal frame during a short 8x clip.
            // Finish a visible shot and its dissolve on the viewing clock, but
            // never start a new one after the last packet or move an actor.
            if (state == "STOPPED")
            {
                stopped = true;
                if (!Active) Cancel(false);
                return;
            }
            if (state != "RUNNING") return;
            if (stopped) Reset();
            if (stage != Stage.Idle) return;
            stage = overview ? Stage.Waiting : Stage.Done;
            stageStart = Now;
        }

        public void Cancel(bool blendBack)
        {
            if (stage == Stage.Idle || stage == Stage.Done) return;
            if (blendBack && Active && weight > 0f)
            {
                if (stage == Stage.Returning) return;
                stage = Stage.Returning;
                stageStart = Now;
                returnFrom = weight;
                Debug.Log("[FleetReplay] Return");
                return;
            }
            stage = Stage.Done;
            weight = 0f;
        }

        private static bool CanShow(VirtualFleetDeviceState actor)
        {
            return actor != null && actor.transform && actor.transform.gameObject.activeInHierarchy &&
                   actor.hasDesiredPose && actor.status != "HIDDEN" && actor.status != "WAITING";
        }

        private static float HullLength(Transform model) =>
            Mathf.Max(.1f, VirtualVehicleFactory.ReplayHullLength * Mathf.Abs(model.lossyScale.x));

        private struct Motion
        {
            private Vector3 previous, origin;
            private double previousAt, since;
            private float path;
            private int changes;
            private bool ready;

            // Count only new displayed input positions. Rendering a static
            // packet repeatedly (or easing to it) is not additional motion.
            public bool Observe(VirtualFleetDeviceState actor, double now)
            {
                if (!CanShow(actor)) { this = default; return false; }
                Vector3 point = actor.desiredPosition;
                point.y = 0f;
                float length = HullLength(actor.transform);
                float step = Vector3.Distance(point, previous) / length;
                if (!ready || step > 1.6f)
                {
                    ready = true;
                    previous = point;
                    previousAt = now;
                    changes = 0;
                    return false;
                }
                if (step < .002f) return false;
                double gap = now - previousAt;
                if (changes == 0 || gap > .65 || now - since > 1.05)
                {
                    origin = previous;
                    since = now;
                    path = 0f;
                    changes = 0;
                }
                previous = point;
                previousAt = now;
                path += step;
                ++changes;
                float travel = Vector3.Distance(origin, point) / length;
                return changes >= 3 && now - since >= .22 && travel >= .105f && travel >= path * .7f;
            }
        }

        public void Observe(VirtualFleetManager fleet)
        {
            if (!fleet || stopped || hasEntered || stage == Stage.Idle) return;
            bool escort = false;
            first = second = null;
            for (int i = 0; i < fleet.Targets.Count; ++i)
            {
                var actor = fleet.Targets[i];
                switch (actor.deviceCode)
                {
                    case "PROTECTED-001": escort = true; break;
                    case "THREAT-001": first = actor; break;
                    case "THREAT-002": second = actor; break;
                }
            }
            if (!escort) return;
            bool movingA = firstMotion.Observe(first, Now);
            bool movingB = secondMotion.Observe(second, Now);
            if ((!movingA && !movingB) || !CanShow(first) || (second != null && !CanShow(second))) return;
            hasEntered = true;
        }

        private void TryBegin(Quaternion overview)
        {
            if (!hasEntered || stopped || !First || (second != null && !Second)) return;
            // Lock the azimuth at the cut, so crossing or turning hulls never flip the camera.
            Vector3 across = second != null ? second.transform.position - first.transform.position
                : first.transform.right;
            across.y = 0f;
            if (across.sqrMagnitude < .01f) across = first.transform.right;
            if (Vector3.Dot(overview * Vector3.right, across) < 0f) across = -across;
            angle = Quaternion.Euler(28f, -Mathf.Atan2(across.z, across.x) * Mathf.Rad2Deg, 0f);
            stage = Stage.Enter;
            stageStart = Now;
            distance = 0f;
            Debug.Log("[FleetReplay] Enter");
        }

        public void Compose(float aspect, float leftMargin, ref Vector3 position,
            ref Vector3 lookAt, ref float fov)
        {
            if (stage == Stage.Idle || stage == Stage.Done) return;
            Quaternion wide = Quaternion.LookRotation(lookAt - position);
            if (stage == Stage.Waiting) TryBegin(wide);
            if (!Active) return;

            if (!CanShow(first) || (second != null && !CanShow(second)))
                Cancel(true);
            if (!Active) return;
            float elapsed = (float)(Now - stageStart);
            if (stage == Stage.Enter)
            {
                weight = Mathf.SmoothStep(0f, 1f, elapsed / BlendIn);
                if (elapsed >= BlendIn)
                {
                    stage = Stage.Holding;
                    stageStart = Now;
                    Debug.Log("[FleetReplay] Hold");
                }
            }
            else if (stage == Stage.Holding && elapsed >= Hold)
                Cancel(true);
            else if (stage == Stage.Returning)
            {
                weight = returnFrom * Mathf.SmoothStep(1f, 0f, elapsed / BlendOut);
                if (elapsed >= BlendOut)
                {
                    Cancel(false);
                    Debug.Log("[FleetReplay] End");
                    return;
                }
            }

            // Keep both hulls and room behind the transoms. Use rendered positions
            // (already smoothed in LateUpdate), never advance the replay ourselves.
            if (CanShow(first) && (second == null || CanShow(second)))
            {
                Transform a = first.transform;
                Transform b = second != null ? second.transform : a;
                float length = Mathf.Max(HullLength(a), HullLength(b));
                Vector3 middle = (a.position + b.position) * .5f + Vector3.up * (.12f * length);
                Vector3 desired = middle - (a.right + b.right) * (.24f * length);
                float ease = 1f - Mathf.Exp(-8f * Time.unscaledDeltaTime);
                focus = distance <= 0f ? desired : Vector3.Lerp(focus, desired, ease);
                Vector3 span = Quaternion.Inverse(angle) * ((b.position - a.position) * .5f);
                Vector3 drift = Quaternion.Inverse(angle) * (middle - focus);
                float tanY = Mathf.Tan(20f * Mathf.Deg2Rad);
                float width = Mathf.Abs(span.x) + Mathf.Abs(drift.x) + length * .96f;
                float height = Mathf.Abs(span.y) + Mathf.Abs(drift.y) + length * .84f;
                float depth = Mathf.Abs(span.z) + Mathf.Abs(drift.z) + length * .55f;
                float tanX = tanY * Mathf.Max(.2f, aspect);
                float horizontal = (width / tanX + depth * (leftMargin - .04f)) / (.96f - leftMargin);
                float need = Mathf.Max(horizontal, height / tanY) + depth;
                distance = Mathf.Max(need, Mathf.Lerp(distance, need, ease));
            }

            // Blend the pivot, angle and radius together: a straight line between
            // cameras on opposite sides can otherwise cut through the surface.
            float radius = Mathf.Lerp((position - lookAt).magnitude, distance, weight);
            // The default telemetry overlay occupies the upper left of the canvas.
            float offset = distance * Mathf.Tan(20f * Mathf.Deg2Rad) * aspect * (leftMargin - .04f);
            lookAt = Vector3.Lerp(lookAt, focus - angle * Vector3.right * offset, weight);
            position = lookAt + Quaternion.Slerp(wide, angle, weight) * Vector3.back * radius;
            fov = Mathf.Lerp(fov, 40f, weight);
        }
    }
}
