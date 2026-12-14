using System;
using System.Collections.Generic;
using UnityEngine;

namespace UavUsv.PlatformTools
{
    /// <summary>
    /// WebGL camera for fleet observation and device inspection.
    /// </summary>
    public sealed class WebDeviceObserverCamera : MonoBehaviour
    {
        private enum ObservationMode
        {
            None,
            Device,
            Overview,
            Lighthouse
        }

        private readonly List<Transform> sceneTargets = new List<Transform>();
        private readonly List<Transform> overviewTargets = new List<Transform>();
        private readonly RaycastHit[] occlusionHits = new RaycastHit[16];
        private readonly Dictionary<Transform, LineRenderer> fleetTrails =
            new Dictionary<Transform, LineRenderer>();
        private readonly Dictionary<Transform, List<Vector3>> fleetTrailPoints =
            new Dictionary<Transform, List<Vector3>>();
        private readonly HashSet<Transform> initializedTrailTargets =
            new HashSet<Transform>();
        private Camera observedCamera;
        private UavUsv.ChaseCamera chaseCamera;
        private UavUsv.VirtualFleetManager fleetManager;
        private Transform selectedSubject;
        private Transform lighthouse;
        private ObservationMode mode;
        private float desiredFieldOfView = 52f;
        private Transform trailRoot;
        private Material uavTrailMaterial;
        private Material usvTrailMaterial;
        private float nextTrailSampleAt;
        private bool trailSampleLogged;
        private int lastTrailDeviceCount = -1;
        private bool trailRecordingEnabled;
        private float nextSceneTargetRefreshAt;
        private Vector3 overviewFocus;
        private float overviewDistance;
        private bool overviewFrameInitialized;
        private readonly FleetReplayShot replayShot = new FleetReplayShot();
        private readonly FleetOverviewFraming wideShot = new FleetOverviewFraming();
        private readonly ReplayBoatLabels boatLabels = new ReplayBoatLabels();
        private readonly List<Transform> wideTargets = new List<Transform>(9);
        private readonly List<Transform> closeTargets = new List<Transform>(2);
        private float LeftMargin
        {
            get
            {
                // The standard telemetry card occupies at most 320 CSS pixels.
                // Leave space for the default expanded card without changing it.
                float width = Mathf.Max(1, observedCamera.pixelWidth);
                return Mathf.Clamp((Mathf.Min(320f, width * .42f) + 24f) / width, .16f, .46f);
            }
        }
        private bool initialOverviewPending;
        private float overviewReturnStart = float.NegativeInfinity;
        private Vector3 overviewReturnPosition;
        private Quaternion overviewReturnRotation;
        private float overviewReturnFov;

        // Algorithm simulation intentionally ships without world-space
        // trajectories. Keeping this as a compile-time gate prevents mission
        // state or camera-mode changes from silently enabling them again.
        private const bool TrajectoryRenderingEnabled = false;

        private ObservationMode interactionMode = ObservationMode.None;
        private Vector3 interactionFocusOffset;
        private Vector3 manualPivot;
        private float manualFov;
        private float interactionYaw;
        private float interactionPitch;
        private float interactionDistance;
        private float lastPrimaryClickAt = -10f;
        private float lastInteractionAt = -10f;

        private const int MaxTrailPoints = 180;
        private const float TrailSampleSeconds = .2f;
        private const float TrailMinDistance = 1.25f;
        private const float TrailMaxJumpDistance = 4f;
        private const float MinimumCameraHeight = 2.4f;

        public string CurrentDeviceCode { get; private set; } = string.Empty;
        public string CurrentModeName => ModeName(mode);
        public string CurrentProfileName => selectedSubject && IsUav(selectedSubject)
            ? "uav-overwatch"
            : selectedSubject ? "usv-chase" : CurrentModeName;

        public void Initialize(Camera camera, UavUsv.ChaseCamera chase)
        {
            observedCamera = camera;
            chaseCamera = chase;
            fleetManager = FindObjectOfType<UavUsv.VirtualFleetManager>();
            RefreshSceneTargets(true);
        }

        public bool TrySelectDevice(
            string requestedCode,
            out string canonicalCode,
            out string profile,
            out string error)
        {
            RefreshSceneTargets(true);
            string normalized = NormalizeDeviceCode(requestedCode);
            Transform match = null;
            for (int i = 0; i < sceneTargets.Count; i++)
            {
                Transform candidate = sceneTargets[i];
                if (!candidate || (!IsUsv(candidate) && !IsUav(candidate)))
                    continue;
                if (NormalizeDeviceCode(candidate.name) == normalized)
                {
                    match = candidate;
                    break;
                }
            }

            if (!match)
                match = FindSceneDevice(normalized);

            if (!match)
            {
                canonicalCode = normalized;
                profile = string.Empty;
                error = "Unity scene device not found: " + requestedCode;
                return false;
            }

            replayShot.Cancel(false);
            initialOverviewPending = false;
            ResetCameraInteraction();
            selectedSubject = match;
            CurrentDeviceCode = CanonicalDeviceCode(match);
            mode = ObservationMode.Device;
            ActivateObserver();
            canonicalCode = CurrentDeviceCode;
            profile = CurrentProfileName;
            error = string.Empty;
            return true;
        }

        private static Transform FindSceneDevice(string normalizedCode)
        {
            Transform[] transforms = FindObjectsOfType<Transform>(true);
            for (int i = 0; i < transforms.Length; i++)
            {
                Transform candidate = transforms[i];
                if (!candidate || (!IsUsv(candidate) && !IsUav(candidate)))
                    continue;
                if (NormalizeDeviceCode(candidate.name) == normalizedCode)
                    return candidate;
            }
            return null;
        }

        public bool TrySelectFirst(
            string kind,
            out string canonicalCode,
            out string profile,
            out string error)
        {
            RefreshSceneTargets(true);
            bool wantUav = string.Equals(kind, "UAV", StringComparison.OrdinalIgnoreCase);
            for (int i = 0; i < sceneTargets.Count; i++)
            {
                Transform candidate = sceneTargets[i];
                if (candidate && (wantUav ? IsUav(candidate) : IsUsv(candidate)))
                    return TrySelectDevice(candidate.name, out canonicalCode, out profile, out error);
            }

            canonicalCode = string.Empty;
            profile = string.Empty;
            error = "Unity scene has no " + kind + " device";
            return false;
        }

        public void SetOverview()
        {
            bool returning = replayShot.Active;
            if (mode == ObservationMode.Overview && (!initialOverviewPending || returning))
                replayShot.Cancel(true);
            if (!initialOverviewPending && (mode == ObservationMode.Device || mode == ObservationMode.Lighthouse ||
                                             interactionMode == ObservationMode.Overview))
                StartOverviewReturn();
            initialOverviewPending = false;
            selectedSubject = null;
            CurrentDeviceCode = string.Empty;
            mode = ObservationMode.Overview;
            ResetCameraInteraction();
            if (!returning) overviewFrameInitialized = false;
            ActivateObserver();
            RefreshTrailVisibility();
        }

        private void OnGUI()
        {
            if (Event.current.type == EventType.Repaint && mode != ObservationMode.None &&
                chaseCamera && chaseCamera.showTargetLabels)
            {
                Rect reserved = chaseCamera.DrawProtectedTargetLabels();
                if (!fleetManager || !observedCamera) return;
                boatLabels.Begin(reserved);
                foreach (Transform subject in sceneTargets)
                {
                    if (subject && subject.gameObject.activeInHierarchy)
                        boatLabels.Reserve(observedCamera, subject, LayoutBounds(subject));
                }
                boatLabels.Draw(fleetManager.Targets);
                boatLabels.DrawDevices(fleetManager, mode == ObservationMode.Device ? selectedSubject : null);
            }
        }

        public void SetLighthouse()
        {
            replayShot.Cancel(false);
            RefreshSceneTargets(true);
            selectedSubject = null;
            CurrentDeviceCode = string.Empty;
            mode = ObservationMode.Lighthouse;
            ResetCameraInteraction();
            ActivateObserver();
        }

        public void ReleaseToOriginalCamera()
        {
            replayShot.Cancel(false);
            mode = ObservationMode.None;
            ResetCameraInteraction();
            selectedSubject = null;
            CurrentDeviceCode = string.Empty;
            if (chaseCamera)
                chaseCamera.enabled = true;
            RefreshTrailVisibility();
        }

        public void SetMissionState(string state)
        {
            replayShot.OnMission(state, (initialOverviewPending || mode == ObservationMode.Overview)
                && interactionMode == ObservationMode.None);
            trailRecordingEnabled = false;
            DestroyFleetTrails();
            RefreshTrailVisibility();
        }

        public void ResetFleetTrails()
        {
            replayShot.Reset();
            wideShot.Reset();
            wideTargets.Clear();
            closeTargets.Clear();
            initialOverviewPending = true;
            overviewReturnStart = float.NegativeInfinity;
            overviewFrameInitialized = false;
            nextSceneTargetRefreshAt = 0f;
            foreach (KeyValuePair<Transform, List<Vector3>> pair in fleetTrailPoints)
                pair.Value.Clear();
            initializedTrailTargets.Clear();

            foreach (KeyValuePair<Transform, LineRenderer> pair in fleetTrails)
            {
                if (!pair.Value)
                    continue;
                pair.Value.positionCount = 0;
                pair.Value.enabled = false;
            }

            trailRecordingEnabled = false;
            nextTrailSampleAt = Time.unscaledTime + TrailSampleSeconds;
            trailSampleLogged = false;
        }

        public bool RecenterCurrentDevice(out string error)
        {
            if (!selectedSubject)
            {
                error = "No Unity device is currently selected";
                return false;
            }

            mode = ObservationMode.Device;
            ResetCameraInteraction();
            ActivateObserver();
            error = string.Empty;
            return true;
        }

        private void ActivateObserver()
        {
            if (!observedCamera)
                observedCamera = GetComponent<Camera>();
            if (!chaseCamera)
                chaseCamera = GetComponent<UavUsv.ChaseCamera>();
            if (chaseCamera)
                chaseCamera.enabled = false;
            var comparison = GetComponent<UavUsv.GazeboComparisonCamera>();
            if (comparison) comparison.comparisonActive = false;
            var orbit = GetComponent<UavUsv.OrbitCamera>();
            if (orbit) orbit.enabled = false;
        }

        private void LateUpdate()
        {
            if (mode == ObservationMode.None || !observedCamera)
                return;

            RefreshSceneTargets(false);
            replayShot.Observe(fleetManager);
            UpdateFleetTrails();
            Vector3 desiredPosition;
            Vector3 focusPoint;

            if (mode == ObservationMode.Device && selectedSubject)
                CalculateDeviceView(out desiredPosition, out focusPoint);
            else if (mode == ObservationMode.Lighthouse)
                CalculateLighthouseView(out desiredPosition, out focusPoint);
            else
                CalculateOverview(out desiredPosition, out focusPoint);

            if (mode == ObservationMode.Overview && interactionMode == ObservationMode.None)
                replayShot.Compose(observedCamera.aspect, LeftMargin,
                    ref desiredPosition, ref focusPoint, ref desiredFieldOfView);
            ApplyMouseCameraControl(ref desiredPosition, ref focusPoint);

            if (mode == ObservationMode.Device && selectedSubject)
                desiredPosition = ResolveDeviceOcclusion(focusPoint, desiredPosition);
            desiredPosition.y = Mathf.Max(desiredPosition.y,
                mode == ObservationMode.Device ? .85f : MinimumCameraHeight);
            Quaternion desiredRotation = Quaternion.LookRotation(
                focusPoint - desiredPosition,
                Vector3.up
            );
            float positionT = 1f - Mathf.Exp(-3.2f * Time.unscaledDeltaTime);
            float rotationT = 1f - Mathf.Exp(-4.8f * Time.unscaledDeltaTime);
            float fovT = 1f - Mathf.Exp(-3.5f * Time.unscaledDeltaTime);
            if (mode == ObservationMode.Overview && interactionMode == ObservationMode.None)
            {
                // Overview already smooths its focus and distance together.
                // A second positional/rotational lag would break the fitted frustum.
                float elapsed = Time.unscaledTime - overviewReturnStart;
                if (elapsed < .85f)
                {
                    float t = Mathf.SmoothStep(0f, 1f, elapsed / .85f);
                    desiredPosition = Vector3.Lerp(overviewReturnPosition, desiredPosition, t);
                    desiredRotation = Quaternion.Slerp(overviewReturnRotation, desiredRotation, t);
                    desiredFieldOfView = Mathf.Lerp(overviewReturnFov, desiredFieldOfView, t);
                }
                transform.SetPositionAndRotation(desiredPosition, desiredRotation);
                observedCamera.fieldOfView = desiredFieldOfView;
                return;
            }
            transform.position = Vector3.Lerp(transform.position, desiredPosition, positionT);
            transform.rotation = Quaternion.Slerp(transform.rotation, desiredRotation, rotationT);
            observedCamera.fieldOfView = Mathf.Lerp(
                observedCamera.fieldOfView,
                desiredFieldOfView,
                fovT
            );
        }

        private void StartOverviewReturn()
        {
            overviewReturnStart = Time.unscaledTime;
            overviewReturnPosition = transform.position;
            overviewReturnRotation = transform.rotation;
            overviewReturnFov = observedCamera.fieldOfView;
        }

        private void ApplyMouseCameraControl(
            ref Vector3 desiredPosition,
            ref Vector3 focusPoint)
        {
            if (mode != ObservationMode.Overview && mode != ObservationMode.Device)
                return;

            bool pointerInside = Input.mousePosition.x >= 0f &&
                                 Input.mousePosition.y >= 0f &&
                                 Input.mousePosition.x <= Screen.width &&
                                 Input.mousePosition.y <= Screen.height;
            if (!pointerInside)
                return;

            bool reset = false;
            if (Input.GetMouseButtonDown(0))
            {
                float now = Time.unscaledTime;
                reset = now - lastPrimaryClickAt <= .32f;
                lastPrimaryClickAt = now;
            }
            if (reset)
            {
                replayShot.Cancel(true);
                if (interactionMode == ObservationMode.Overview) StartOverviewReturn();
                ResetCameraInteraction();
                return;
            }

            float scroll = Mathf.Clamp(Input.mouseScrollDelta.y, -1f, 1f);
            bool interactionRequested = Input.GetMouseButton(1) ||
                                        Input.GetMouseButton(2) ||
                                        (Input.GetMouseButton(0) &&
                                         !Input.GetMouseButtonDown(0)) ||
                                        Mathf.Abs(scroll) > .001f;
            if (interactionRequested)
            {
                replayShot.Cancel(false);
                lastInteractionAt = Time.unscaledTime;
            }
            else if (interactionMode == mode &&
                     Time.unscaledTime - lastInteractionAt >= 2.5f)
            {
                // Manual inspection is temporary. Smoothly hand control back
                // to automatic framing as the formation moves.
                if (mode == ObservationMode.Overview) StartOverviewReturn();
                ResetCameraInteraction();
                return;
            }
            if (interactionMode != mode)
            {
                if (!interactionRequested)
                    return;
                InitializeCameraInteraction(desiredPosition, focusPoint);
            }
            // The seven-to-nine subject fit can change behind the manual
            // orbit. Resume it only after the user releases camera control.
            if (mode == ObservationMode.Overview)
            {
                focusPoint = manualPivot;
                desiredFieldOfView = manualFov;
            }

            if (Input.GetMouseButton(1))
            {
                interactionYaw += Input.GetAxis("Mouse X") * 2.2f;
                interactionPitch = Mathf.Clamp(
                    interactionPitch - Input.GetAxis("Mouse Y") * 1.8f,
                    mode == ObservationMode.Device ? 5f : 18f,
                    82f
                );
            }

            if (Input.GetMouseButton(2) ||
                (Input.GetMouseButton(0) && !Input.GetMouseButtonDown(0)))
            {
                Quaternion orbit = Quaternion.Euler(
                    interactionPitch,
                    interactionYaw,
                    0f
                );
                Vector3 right = orbit * Vector3.right;
                Vector3 forward = orbit * Vector3.forward;
                right.y = 0f;
                forward.y = 0f;
                if (right.sqrMagnitude > .001f) right.Normalize();
                if (forward.sqrMagnitude > .001f) forward.Normalize();
                float scale = Mathf.Max(.012f, interactionDistance * .0018f);
                interactionFocusOffset -= right * Input.GetAxis("Mouse X") * scale;
                interactionFocusOffset -= forward * Input.GetAxis("Mouse Y") * scale;
            }

            if (Mathf.Abs(scroll) > .001f)
            {
                Vector3 currentFocus = focusPoint + interactionFocusOffset;
                Quaternion orbit = Quaternion.Euler(
                    interactionPitch,
                    interactionYaw,
                    0f
                );
                Vector3 currentPosition = currentFocus -
                                          orbit * Vector3.forward * interactionDistance;
                bool hasBefore = TryPointerPlanePoint(
                    currentPosition,
                    orbit,
                    currentFocus.y,
                    out Vector3 before
                );

                float zoomStep = scroll < 0f ? .030f : .045f;
                interactionDistance = Mathf.Clamp(
                    interactionDistance * Mathf.Exp(-scroll * zoomStep),
                    mode == ObservationMode.Device ? 3.5f : 8f,
                    mode == ObservationMode.Device ? 90f : 360f
                );
                Vector3 nextPosition = currentFocus -
                                       orbit * Vector3.forward * interactionDistance;
                if (hasBefore && TryPointerPlanePoint(
                        nextPosition,
                        orbit,
                        currentFocus.y,
                        out Vector3 after))
                {
                    Vector3 correction = before - after;
                    correction.y = 0f;
                    interactionFocusOffset += correction;
                }
            }

            focusPoint += interactionFocusOffset;
            Quaternion controlledRotation = Quaternion.Euler(
                interactionPitch,
                interactionYaw,
                0f
            );
            desiredPosition = focusPoint -
                              controlledRotation * Vector3.forward * interactionDistance;
        }

        private void InitializeCameraInteraction(Vector3 position, Vector3 focus)
        {
            manualPivot = focus;
            manualFov = desiredFieldOfView;
            Vector3 offset = position - focus;
            interactionDistance = Mathf.Max(1f, offset.magnitude);
            Quaternion look = Quaternion.LookRotation(focus - position, Vector3.up);
            interactionYaw = look.eulerAngles.y;
            interactionPitch = NormalizeSignedAngle(look.eulerAngles.x);
            interactionPitch = Mathf.Clamp(interactionPitch, mode == ObservationMode.Device ? 5f : 18f, 82f);
            interactionFocusOffset = Vector3.zero;
            interactionMode = mode;
        }

        private bool TryPointerPlanePoint(
            Vector3 cameraPosition,
            Quaternion cameraRotation,
            float planeY,
            out Vector3 point)
        {
            point = Vector3.zero;
            if (!observedCamera)
                return false;

            Vector3 savedPosition = transform.position;
            Quaternion savedRotation = transform.rotation;
            transform.SetPositionAndRotation(cameraPosition, cameraRotation);
            Ray ray = observedCamera.ScreenPointToRay(Input.mousePosition);
            transform.SetPositionAndRotation(savedPosition, savedRotation);
            Plane plane = new Plane(Vector3.up, new Vector3(0f, planeY, 0f));
            if (!plane.Raycast(ray, out float enter) || enter < 0f)
                return false;
            point = ray.GetPoint(enter);
            return true;
        }

        private void ResetCameraInteraction()
        {
            interactionMode = ObservationMode.None;
            interactionFocusOffset = Vector3.zero;
            interactionDistance = 0f;
        }

        private static float NormalizeSignedAngle(float angle)
        {
            angle %= 360f;
            return angle > 180f ? angle - 360f : angle;
        }

        private void CalculateDeviceView(out Vector3 position, out Vector3 focus)
        {
            // The rotor bounds and the projected beam of a turning catamaran
            // change each frame. Orbit the stable root, not those extents.
            Vector3 forward = DeviceForward(selectedSubject);
            Vector3 side = Vector3.Cross(Vector3.up, forward);
            Vector3 subject = selectedSubject.position;
            if (IsUav(selectedSubject))
            {
                focus = subject + Vector3.up * .32f + forward * .13f;
                position = subject - forward * 2.42f + side * 1.47f + Vector3.up * 1.23f;
                desiredFieldOfView = 39f;
                return;
            }
            // Low aft quarter, with some room between the transom and the
            // lower edge for the two broken foam trails.
            focus = subject + Vector3.up * .39f - forward * .23f;
            position = subject - forward * 3.18f + side * 2.54f + Vector3.up * 1.36f;
            desiredFieldOfView = 42f;
        }

        private Vector3 ResolveDeviceOcclusion(Vector3 focus, Vector3 desiredPosition)
        {
            Vector3 offset = desiredPosition - focus;
            float distance = offset.magnitude;
            if (distance < .1f)
                return desiredPosition;

            Vector3 direction = offset / distance;
            int hitCount = Physics.SphereCastNonAlloc(
                focus,
                .3f,
                direction,
                occlusionHits,
                distance,
                ~0,
                QueryTriggerInteraction.Ignore
            );
            float nearestObstacle = distance;
            for (int i = 0; i < hitCount; i++)
            {
                Transform hitTransform = occlusionHits[i].transform;
                if (!hitTransform || IsSelectedSubjectPart(hitTransform))
                    continue;
                nearestObstacle = Mathf.Min(nearestObstacle, occlusionHits[i].distance);
            }

            if (nearestObstacle >= distance)
                return desiredPosition;
            if (nearestObstacle <= 1.2f)
                return focus + Vector3.up * 8f - direction * 1.5f;

            return focus + direction * Mathf.Max(1.2f, nearestObstacle - .6f);
        }

        private bool IsSelectedSubjectPart(Transform candidate)
        {
            return selectedSubject &&
                (candidate == selectedSubject || candidate.IsChildOf(selectedSubject));
        }

        private readonly Dictionary<Transform, Renderer[]> framingRenderers = new Dictionary<Transform, Renderer[]>();
        private readonly List<Vector3> framingPoints = new List<Vector3>();

        // A spinning propeller's renderer bounds change even at a fixed pose.
        // Use the same swept envelope for labels and the overview fit, otherwise
        // the camera itself can move the projected anchor. Keep the actual
        // renderer bounds for the independent framing report.
        private Bounds LayoutBounds(Transform subject)
        {
            if (!IsUav(subject)) return VisibleBounds(subject);

            // M3-F900: motor radius sqrt(2) * .318 m plus .284 m blade reach.
            // The root is at the feet. Ignore yaw and the animated body pivot.
            Vector3 scale = subject.lossyScale;
            float radius = .75f * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
            float height = Mathf.Abs(scale.y);
            return new Bounds(subject.position + Vector3.up * (.30f * height),
                new Vector3(2f * radius, .64f * height, 2f * radius));
        }

        private Bounds VisibleBounds(Transform subject)
        {
            if (!framingRenderers.TryGetValue(subject, out Renderer[] renderers))
            {
                renderers = subject.GetComponentsInChildren<Renderer>(false);
                framingRenderers[subject] = renderers;
            }
            Bounds bounds = new Bounds(subject.position, Vector3.one);
            bool found = false;
            foreach (Renderer renderer in renderers)
            {
                if (!renderer || !renderer.enabled || !renderer.gameObject.activeInHierarchy ||
                    renderer is LineRenderer || renderer is ParticleSystemRenderer) continue;
                if (!found) { bounds = renderer.bounds; found = true; }
                else bounds.Encapsulate(renderer.bounds);
            }
            return bounds;
        }

        private Vector3 BoundsCenter(Quaternion inverse)
        {
            Vector3 min = Vector3.one * float.PositiveInfinity;
            Vector3 max = Vector3.one * float.NegativeInfinity;
            foreach (Vector3 point in framingPoints)
            {
                Vector3 p = inverse * point;
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
            return framingPoints.Count == 0 ? Vector3.zero : (min + max) * .5f;
        }

        private float FitDistance(Quaternion angle, Vector3 center, float slopeX, float slopeY)
        {
            Quaternion inverse = Quaternion.Inverse(angle);
            float backY = (angle * Vector3.back).y;
            float required = Mathf.Max(12f, (MinimumCameraHeight - center.y) / backY);
            foreach (Vector3 point in framingPoints)
            {
                Vector3 local = inverse * (point - center);
                required = Mathf.Max(required, Mathf.Abs(local.x) / slopeX - local.z);
                required = Mathf.Max(required, Mathf.Abs(local.y) / slopeY - local.z);
                required = Mathf.Max(required, observedCamera.nearClipPlane + 1f - local.z);
            }
            return required;
        }

        // Balance the visible margins at the proposed distance. In a low oblique
        // view the nearest subjects otherwise use much more of the lower frame.
        private Vector3 ProjectedCenter(Quaternion angle, float radius)
        {
            Quaternion inverse = Quaternion.Inverse(angle);
            Vector3 center = BoundsCenter(inverse);
            Vector2 lo = Vector2.one * float.PositiveInfinity;
            Vector2 hi = Vector2.one * float.NegativeInfinity;
            float nearest = radius;
            foreach (Vector3 point in framingPoints)
            {
                Vector3 local = inverse * point - center;
                float depth = Mathf.Max(1f, radius + local.z);
                nearest = Mathf.Min(nearest, depth);
                Vector2 xy = new Vector2(local.x, local.y) / depth;
                lo = Vector2.Min(lo, xy);
                hi = Vector2.Max(hi, xy);
            }
            Vector2 shift = (lo + hi) * (.5f * nearest);
            return angle * (center + new Vector3(shift.x, shift.y, 0f));
        }

        private void AddCorners(Transform subject)
        {
            Bounds bounds = LayoutBounds(subject);
            // Bobbing is local to each boat. Feeding it into the camera fit
            // shifts all stationary UAV anchors together as each wave passes.
            if (subject.TryGetComponent(out PrototypeBWake wake) && wake.isActiveAndEnabled)
                bounds.center -= Vector3.up * wake.VisualHeightOffset;
            for (int corner = 0; corner < 8; corner++)
                framingPoints.Add(bounds.center + Vector3.Scale(bounds.extents, new Vector3(
                    (corner & 1) == 0 ? -1f : 1f,
                    (corner & 2) == 0 ? -1f : 1f,
                    (corner & 4) == 0 ? -1f : 1f)));
        }

        private void CalculateOverview(out Vector3 position, out Vector3 focus)
        {
            framingPoints.Clear();
            wideTargets.Clear();
            closeTargets.Clear();
            foreach (Transform subject in OverviewTargets)
            {
                if (!subject || !subject.gameObject.activeInHierarchy) continue;
                wideTargets.Add(subject);
                AddCorners(subject);
            }

            bool escort = overviewTargets.Count != 0 && framingPoints.Count != 0;
            float aspect = Mathf.Max(.1f, observedCamera.aspect);
            Quaternion angle = Quaternion.Euler(42f, -35f, 0f);
            Vector3 rawFocus = angle * BoundsCenter(Quaternion.Inverse(angle));
            float fov = 48f;
            float tanY = Mathf.Tan(fov * Mathf.Deg2Rad * .5f);
            float targetDistance = 0f;
            if (escort)
            {
                // Limit magnification relative to the previous full-group framing,
                // including at the berth where the helipad can hide nearby boats.
                float reference = FitDistance(angle, rawFocus, tanY * aspect * .90f, tanY * .86f);
                angle = Quaternion.Euler(28f, -48f, 0f);
                fov = FleetOverviewFraming.VerticalFov;
                float newTan = Mathf.Tan(fov * Mathf.Deg2Rad * .5f);
                targetDistance = reference * tanY / (newTan * 1.49f);
                tanY = newTan;
                rawFocus = ProjectedCenter(angle, targetDistance);
                if (replayShot.First) closeTargets.Add(replayShot.First);
                if (replayShot.Second) closeTargets.Add(replayShot.Second);
                if (replayShot.IncludePair && closeTargets.Count > 0)
                {
                    // Preserve the old seven-subject fit as the zoom reference.
                    // Only the photographic framing changes; selection is untouched.
                    float baseline = Mathf.Max(targetDistance,
                        FitDistance(angle, rawFocus, tanY * aspect * .93f, tanY * .91f));
                    foreach (Transform boat in closeTargets)
                    {
                        if (wideTargets.Contains(boat)) continue;
                        wideTargets.Add(boat);
                        AddCorners(boat);
                    }
                    wideShot.Solve(framingPoints, aspect, LeftMargin, baseline,
                        observedCamera.nearClipPlane + 1f, replayShot.ShowingPair, out position, out focus);
                    overviewFocus = focus;
                    overviewDistance = (position - focus).magnitude;
                    overviewFrameInitialized = true;
                    desiredFieldOfView = fov;
                    return;
                }
                wideShot.Reset();
            }
            if (!overviewFrameInitialized) overviewFocus = rawFocus;
            else overviewFocus = Vector3.Lerp(overviewFocus, rawFocus,
                1f - Mathf.Exp(-(escort ? 5f : 3f) * Time.unscaledDeltaTime));

            Vector3 cameraBack = angle * Vector3.back;
            float required = Mathf.Max(targetDistance, FitDistance(angle, overviewFocus,
                tanY * aspect * (escort ? .93f : .90f), tanY * (escort ? .91f : .86f)));
            // Expansion is a visibility constraint; contraction is damped.
            // Normal motion changes the fitted distance continuously. Only a
            // newly generated scenario needs a one-time reframing jump.
            if (!overviewFrameInitialized || required > overviewDistance) overviewDistance = required;
            else if (required < overviewDistance*.97f)
                overviewDistance = Mathf.Lerp(overviewDistance, required, 1f-Mathf.Exp(-1.4f*Time.unscaledDeltaTime));
            overviewFrameInitialized = framingPoints.Count > 0;
            focus = overviewFocus;
            position = focus + cameraBack * overviewDistance;
            desiredFieldOfView = fov;
        }

        [Serializable]
        public sealed class FramingReport
        {
            public string controller;
            public int deviceCount;
            public int outsideCount;
            public float minimumX, maximumX, minimumY, maximumY, minimumDevicePixels;
            public float cameraX, cameraY, cameraZ, focusX, focusY, focusZ;
            public float aspect;
            public string revision;
        }

        public FramingReport GetFramingReport()
        {
            var report = new FramingReport { controller = CurrentModeName, revision = "fleet-b-greyred-20261213-r3",
                minimumX = 1f, minimumY = 1f, maximumX = 0f, maximumY = 0f,
                minimumDevicePixels = float.MaxValue };
            if (!observedCamera) return report;
            report.aspect = observedCamera.aspect;
            Vector3 cp = observedCamera.transform.position;
            report.cameraX=cp.x; report.cameraY=cp.y; report.cameraZ=cp.z;
            report.focusX=overviewFocus.x; report.focusY=overviewFocus.y; report.focusZ=overviewFocus.z;
            var visibleGroup = replayShot.ShowingPair ? closeTargets : wideTargets;
            foreach (Transform subject in mode == ObservationMode.Overview ? visibleGroup : sceneTargets)
            {
                if (!subject || !subject.gameObject.activeInHierarchy) continue;
                report.deviceCount++;
                Bounds bounds = VisibleBounds(subject);
                Vector2 lo = Vector2.one * float.PositiveInfinity, hi = Vector2.one * float.NegativeInfinity;
                bool outside = false;
                for (int corner=0;corner<8;corner++)
                {
                    Vector3 point = bounds.center + Vector3.Scale(bounds.extents,new Vector3(
                        (corner&1)==0?-1:1, (corner&2)==0?-1:1, (corner&4)==0?-1:1));
                    Vector3 v = observedCamera.WorldToViewportPoint(point);
                    outside |= v.z <= 0 || v.x < 0 || v.x > 1 || v.y < 0 || v.y > 1;
                    lo=Vector2.Min(lo,new Vector2(v.x,v.y)); hi=Vector2.Max(hi,new Vector2(v.x,v.y));
                }
                if (outside) report.outsideCount++;
                report.minimumX=Mathf.Min(report.minimumX,lo.x); report.maximumX=Mathf.Max(report.maximumX,hi.x);
                report.minimumY=Mathf.Min(report.minimumY,lo.y); report.maximumY=Mathf.Max(report.maximumY,hi.y);
                report.minimumDevicePixels=Mathf.Min(report.minimumDevicePixels,
                    Mathf.Max((hi.x-lo.x)*observedCamera.pixelWidth,(hi.y-lo.y)*observedCamera.pixelHeight));
            }
            return report;
        }

        private void CalculateLighthouseView(out Vector3 position, out Vector3 focus)
        {
            Vector3 groupCenter;
            float spread;
            CalculateGroupFrame(out groupCenter, out spread);
            if (!lighthouse)
            {
                CalculateOverview(out position, out focus);
                return;
            }

            Vector3 outward = lighthouse.position - groupCenter;
            outward.y = 0f;
            if (outward.sqrMagnitude < .01f)
                outward = Vector3.back;
            outward.Normalize();
            position = lighthouse.position + outward * 12f + Vector3.up * 24f;
            focus = Vector3.Lerp(lighthouse.position, groupCenter, .8f) + Vector3.up * 2f;
            desiredFieldOfView = Mathf.Clamp(56f + spread * .12f, 56f, 70f);
        }

        private void CalculateGroupFrame(out Vector3 center, out float spread)
        {
            center = Vector3.zero;
            int count = 0;
            for (int i = 0; i < sceneTargets.Count; i++)
            {
                Transform item = sceneTargets[i];
                if (!item)
                    continue;
                center += item.position;
                count++;
            }

            if (count == 0)
            {
                center = selectedSubject ? selectedSubject.position : Vector3.zero;
                spread = 1f;
                return;
            }

            center /= count;
            spread = 1f;
            for (int i = 0; i < sceneTargets.Count; i++)
            {
                Transform item = sceneTargets[i];
                if (!item)
                    continue;
                Vector3 delta = item.position - center;
                delta.y *= .35f;
                spread = Mathf.Max(spread, delta.magnitude);
            }
        }

        private void RefreshSceneTargets(bool force = false)
        {
            if (!force && Time.unscaledTime < nextSceneTargetRefreshAt)
                return;
            nextSceneTargetRefreshAt = Time.unscaledTime + .10f;
            sceneTargets.Clear();
            overviewTargets.Clear();
            if (framingRenderers.Count > 128) framingRenderers.Clear();
            if (!fleetManager)
                fleetManager = FindObjectOfType<UavUsv.VirtualFleetManager>();

            if (!chaseCamera)
                chaseCamera = GetComponent<UavUsv.ChaseCamera>();
            if (chaseCamera)
            {
                lighthouse = chaseCamera.lookAt;
                Transform[] targets = chaseCamera.groupTargets;
                if (targets != null)
                {
                    for (int i = 0; i < targets.Length; i++)
                    {
                        // The virtual fleet scene shares the legacy camera
                        // director with the demo scene. Once a fleet manager
                        // exists, only fleet devices belong in the overview
                        // bounds; legacy mission ships can be far away.
                        if (!fleetManager &&
                            targets[i] &&
                            !sceneTargets.Contains(targets[i]))
                            sceneTargets.Add(targets[i]);
                    }
                }
            }

            if (!fleetManager)
                return;

            AddFleetTargets(fleetManager.GetUavTransforms());
            AddFleetTargets(fleetManager.GetUsvTransforms());
            AddFleetTargets(fleetManager.GetTargetTransforms());
            bool hasProtectedTarget = false;
            foreach (Transform subject in sceneTargets)
            {
                if (!subject || !subject.gameObject.activeInHierarchy)
                    continue;
                bool isProtected = UavUsv.ChaseCamera.IsProtectedName(subject.name);
                hasProtectedTarget |= isProtected;
                if (isProtected || IsUav(subject) || IsUsv(subject))
                    overviewTargets.Add(subject);
            }
            if (!hasProtectedTarget)
                overviewTargets.Clear();
            if (TrajectoryRenderingEnabled)
                SyncFleetTrails();
            else
                DestroyFleetTrails();
        }

        private List<Transform> OverviewTargets => overviewTargets.Count > 0 ? overviewTargets : sceneTargets;

        private void AddFleetTargets(Transform[] targets)
        {
            if (targets == null)
                return;
            for (int i = 0; i < targets.Length; i++)
            {
                Transform target = targets[i];
                if (target && !sceneTargets.Contains(target))
                    sceneTargets.Add(target);
            }
        }

        private void SyncFleetTrails()
        {
            if (!TrajectoryRenderingEnabled)
            {
                DestroyFleetTrails();
                return;
            }
            if (!trailRoot)
            {
                GameObject root = new GameObject("VirtualFleetTrails");
                trailRoot = root.transform;
            }

            HashSet<Transform> activeTargets = new HashSet<Transform>();
            for (int i = 0; i < sceneTargets.Count; i++)
            {
                Transform target = sceneTargets[i];
                if (!target || (!IsUav(target) && !IsUsv(target)))
                    continue;

                activeTargets.Add(target);
                if (!fleetTrails.ContainsKey(target))
                {
                    GameObject trailObject = new GameObject(target.name + "-Trajectory");
                    trailObject.transform.SetParent(trailRoot, false);
                    LineRenderer line = trailObject.AddComponent<LineRenderer>();
                    line.useWorldSpace = true;
                    line.alignment = LineAlignment.View;
                    line.textureMode = LineTextureMode.Stretch;
                    line.numCapVertices = 3;
                    line.numCornerVertices = 3;
                    bool isUav = IsUav(target);
                    Color trailColor = isUav
                        ? new Color(.2f, .88f, 1f, .72f)
                        : new Color(1f, .58f, .08f, .72f);
                    line.widthMultiplier = isUav ? .10f : .12f;
                    line.sharedMaterial = GetTrailMaterial(isUav);
                    line.startColor = line.endColor = trailColor;
                    line.shadowCastingMode =
                        UnityEngine.Rendering.ShadowCastingMode.Off;
                    line.receiveShadows = false;
                    fleetTrails.Add(target, line);
                    fleetTrailPoints.Add(target, new List<Vector3>(MaxTrailPoints));
                }
            }

            List<Transform> staleTargets = new List<Transform>();
            foreach (KeyValuePair<Transform, LineRenderer> pair in fleetTrails)
            {
                if (!pair.Key || !activeTargets.Contains(pair.Key))
                    staleTargets.Add(pair.Key);
            }

            for (int i = 0; i < staleTargets.Count; i++)
            {
                Transform stale = staleTargets[i];
                if (fleetTrails.TryGetValue(stale, out LineRenderer line) && line)
                    Destroy(line.gameObject);
                fleetTrails.Remove(stale);
                fleetTrailPoints.Remove(stale);
                initializedTrailTargets.Remove(stale);
            }

            if (fleetTrails.Count != lastTrailDeviceCount)
            {
                lastTrailDeviceCount = fleetTrails.Count;
                Debug.Log(
                    "[WebDeviceObserverCamera] VirtualFleetTrails refreshed: " +
                    fleetTrails.Count + " devices."
                );
            }
        }

        private Material GetTrailMaterial(bool isUav)
        {
            Material material = isUav
                ? uavTrailMaterial
                : usvTrailMaterial;
            if (material)
                return material;

            Color trailColor = isUav
                ? new Color(.2f, .88f, 1f, .95f)
                : new Color(1f, .58f, .08f, .95f);
            material = SceneFactory.Material(
                "VirtualFleetTrajectoryMaterial-" + (isUav ? "UAV" : "USV"),
                trailColor,
                0f,
                .5f
            );
            if (isUav)
                uavTrailMaterial = material;
            else
                usvTrailMaterial = material;
            return material;
        }

        private void UpdateFleetTrails()
        {
            if (!TrajectoryRenderingEnabled)
                return;
            if (Time.unscaledTime < nextTrailSampleAt)
                return;
            nextTrailSampleAt = Time.unscaledTime + TrailSampleSeconds;

            foreach (KeyValuePair<Transform, LineRenderer> pair in fleetTrails)
            {
                Transform target = pair.Key;
                LineRenderer line = pair.Value;
                if (!target || !line || !fleetTrailPoints.TryGetValue(target, out List<Vector3> points))
                    continue;

                if (!trailRecordingEnabled)
                {
                    line.enabled = mode == ObservationMode.Overview && points.Count > 1;
                    continue;
                }

                Vector3 point = target.position + Vector3.up * (IsUav(target) ? .08f : .18f);
                if (!initializedTrailTargets.Contains(target))
                {
                    points.Clear();
                    points.Add(point);
                    line.positionCount = 1;
                    line.SetPosition(0, point);
                    line.enabled = false;
                    initializedTrailTargets.Add(target);
                    continue;
                }

                float distanceFromLastPoint = points.Count == 0
                    ? 0f
                    : Vector3.Distance(points[points.Count - 1], point);
                if (distanceFromLastPoint > TrailMaxJumpDistance)
                {
                    // A first algorithm frame can be far from the generated
                    // spawn position. Treat that jump as a new origin instead
                    // of drawing a long line across the scene.
                    points.Clear();
                    points.Add(point);
                    line.positionCount = 1;
                    line.SetPosition(0, point);
                    line.enabled = false;
                    continue;
                }

                if (points.Count == 0 ||
                    distanceFromLastPoint >= TrailMinDistance)
                {
                    points.Add(point);
                    if (points.Count > MaxTrailPoints)
                    {
                        points.RemoveAt(0);
                        line.positionCount = points.Count;
                        line.SetPositions(points.ToArray());
                    }
                    else
                    {
                        line.positionCount = points.Count;
                        line.SetPosition(points.Count - 1, point);
                    }

                    if (!trailSampleLogged && points.Count >= 2)
                    {
                        trailSampleLogged = true;
                        Debug.Log(
                            "[WebDeviceObserverCamera] Virtual fleet trajectory " +
                            "sampled: " + target.name +
                            " points=" + points.Count +
                            " mode=" + CurrentModeName
                        );
                    }
                }

                line.enabled = mode == ObservationMode.Overview && points.Count > 1;
            }
        }

        private void RefreshTrailVisibility()
        {
            foreach (KeyValuePair<Transform, LineRenderer> pair in fleetTrails)
            {
                if (!pair.Value)
                    continue;
                List<Vector3> points;
                fleetTrailPoints.TryGetValue(pair.Key, out points);
                pair.Value.enabled = TrajectoryRenderingEnabled &&
                    mode == ObservationMode.Overview &&
                    points != null &&
                    points.Count > 1;
            }
        }

        private void DestroyFleetTrails()
        {
            foreach (KeyValuePair<Transform, LineRenderer> pair in fleetTrails)
                if (pair.Value)
                    Destroy(pair.Value.gameObject);
            fleetTrails.Clear();
            fleetTrailPoints.Clear();
            initializedTrailTargets.Clear();
            lastTrailDeviceCount = 0;
            if (trailRoot)
                Destroy(trailRoot.gameObject);
            trailRoot = null;
        }

        private static Vector3 DeviceForward(Transform subject)
        {
            Vector3 forward = IsUsv(subject) ? subject.right : subject.forward;
            forward.y = 0f;
            return forward.sqrMagnitude > .001f ? forward.normalized : Vector3.forward;
        }

        private static bool IsUsv(Transform subject)
        {
            if (!subject)
                return false;
            string name = subject.name;
            return name.StartsWith("USV-", StringComparison.OrdinalIgnoreCase) ||
                   name.StartsWith("usv_", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsUav(Transform subject)
        {
            if (!subject)
                return false;
            string name = subject.name;
            return name.StartsWith("UAV-", StringComparison.OrdinalIgnoreCase) ||
                   name.StartsWith("uav_", StringComparison.OrdinalIgnoreCase);
        }

        public static string NormalizeDeviceCode(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return string.Empty;
            string upper = value.Trim().ToUpperInvariant().Replace("_", "-");
            string prefix = upper.StartsWith("UAV") ? "UAV" : upper.StartsWith("USV") ? "USV" : string.Empty;
            if (string.IsNullOrEmpty(prefix))
                return upper;
            string digits = string.Empty;
            for (int i = prefix.Length; i < upper.Length; i++)
            {
                if (char.IsDigit(upper[i]))
                    digits += upper[i];
            }
            if (!int.TryParse(digits, out int index))
                return upper;
            return prefix + "-" + index.ToString("000");
        }

        private static string CanonicalDeviceCode(Transform subject)
        {
            return NormalizeDeviceCode(subject ? subject.name : string.Empty);
        }

        private static string ModeName(ObservationMode value)
        {
            switch (value)
            {
                case ObservationMode.Device: return "device-follow";
                case ObservationMode.Overview: return "overview";
                case ObservationMode.Lighthouse: return "lighthouse";
                default: return "action";
            }
        }

        private void OnDestroy()
        {
            if (chaseCamera)
                chaseCamera.enabled = true;
            if (uavTrailMaterial)
                Destroy(uavTrailMaterial);
            if (usvTrailMaterial)
                Destroy(usvTrailMaterial);
            if (trailRoot)
                Destroy(trailRoot.gameObject);
        }
    }
}
