using UnityEngine;

namespace UavUsv
{
    [DefaultExecutionOrder(11000)]
    public sealed class DroneVisual : MonoBehaviour
    {
        public Transform[] rotors;
        public bool spinning;

        private static readonly int BlurOpacity = Shader.PropertyToID("_Opacity");
        private Transform attitudePivot;
        private MeshRenderer[] rotorBlur;
        private MaterialPropertyBlock blurProperties;
        private Vector3 previousPosition;
        private float previousYaw;
        private float rotorSpeed;
        private float lastBlur;
        private float pitch;
        private float roll;
        private bool hasPreviousPose;

        public void SetAttitudePivot(Transform pivot, MeshRenderer[] blur)
        {
            attitudePivot = pivot;
            rotorBlur = blur;
            blurProperties = new MaterialPropertyBlock();
            hasPreviousPose = false;
        }

        private void OnEnable()
        {
            hasPreviousPose = false;
        }

        private void LateUpdate()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            Vector3 position = transform.position;
            float yaw = transform.eulerAngles.y;
            Vector3 displacement = position - previousPosition;
            float maximumStep = 30f * dt + .32f;
            bool validMotion = hasPreviousPose && dt < .25f &&
                displacement.sqrMagnitude < maximumStep * maximumStep;
            float climb = validMotion ? displacement.y / dt : 0f;
            float targetRotorSpeed = spinning ? 1440f + Mathf.Clamp(climb * 160f, -220f, 560f) : 0f;
            rotorSpeed = Mathf.MoveTowards(rotorSpeed, targetRotorSpeed, 3100f * dt);
            if (rotors != null)
            {
                // Avoid a symmetric two-blade rotor appearing frozen at a low WebGL frame rate.
                float step = Mathf.Min(rotorSpeed * dt, 62f);
                for (int i = 0; i < rotors.Length; i++)
                {
                    Transform rotor = rotors[i];
                    if (rotor)
                        rotor.Rotate(Vector3.up, (i < 2 ? 1f : -1f) * step, Space.Self);
                }
            }
            UpdateRotorBlur();

            if (attitudePivot)
            {
                if (!validMotion)
                {
                    pitch = 0f;
                    roll = 0f;
                }
                else
                {
                    Vector3 horizontal = displacement;
                    horizontal.y = 0f;
                    Vector3 velocity = Quaternion.Inverse(Quaternion.Euler(0f, yaw, 0f)) * (horizontal / dt);
                    float yawRate = Mathf.DeltaAngle(previousYaw, yaw) / dt;
                    float bankShare = Mathf.InverseLerp(.12f, 1.25f, velocity.magnitude);
                    float targetPitch = Mathf.Clamp(velocity.z * 5.2f, -16f, 16f);
                    float targetRoll = Mathf.Clamp(-velocity.x * 4.4f - yawRate * .29f * bankShare, -24f, 24f);
                    float response = 1f - Mathf.Exp(-7f * dt);
                    pitch = Mathf.Lerp(pitch, targetPitch, response);
                    roll = Mathf.Lerp(roll, targetRoll, response);
                }
                // Apply the attitude to the render hierarchy. The fleet root
                // still carries the position and heading supplied by playback.
                attitudePivot.localRotation = Quaternion.Euler(pitch, 0f, roll);
            }

            previousPosition = position;
            previousYaw = yaw;
            hasPreviousPose = true;
        }

        private void UpdateRotorBlur()
        {
            if (rotorBlur == null) return;
            float opacity = Mathf.SmoothStep(0f, .43f, Mathf.InverseLerp(240f, 1630f, rotorSpeed));
            if (Mathf.Abs(opacity - lastBlur) < .01f && (opacity > 0f || lastBlur == 0f)) return;

            lastBlur = opacity;
            blurProperties.SetFloat(BlurOpacity, opacity);
            foreach (MeshRenderer blur in rotorBlur)
            {
                if (!blur) continue;
                blur.enabled = opacity > 0f;
                blur.SetPropertyBlock(blurProperties);
            }
        }
    }
}
