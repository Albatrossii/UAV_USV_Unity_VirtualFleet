using UnityEngine;

namespace UavUsv
{
    /// <summary>Subtle, WebGL-friendly navigation beacon animation for threat vessels.</summary>
    public sealed class EnemyVesselVisuals : MonoBehaviour
    {
        private Light beacon;
        private Renderer lamp;
        private MaterialPropertyBlock block;

        private void Awake()
        {
            beacon = GetComponent<Light>();
            lamp = GetComponent<Renderer>();
            block = new MaterialPropertyBlock();
        }

        private void Update()
        {
            float pulse = .5f + .5f * Mathf.Sin(Time.time * 1.7f);
            float intensity = Mathf.Lerp(.18f, .52f, pulse);
            if (beacon) beacon.intensity = intensity;
            if (!lamp) return;

            lamp.GetPropertyBlock(block);
            Color emission = new Color(.902f, .224f, .275f) * Mathf.Lerp(.3f, .8f, pulse);
            block.SetColor("_EmissionColor", emission);
            lamp.SetPropertyBlock(block);
        }
    }
}
