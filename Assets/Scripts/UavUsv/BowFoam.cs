using UnityEngine;
using UnityEngine.Rendering;

namespace UavUsv
{
    // The two contact ribbons form one mesh. It lives alongside the wake,
    // outside the visual hull so spray never changes camera framing bounds.
    internal sealed class BowFoam
    {
        private const int Steps = 22;
        private const int Strip = (Steps + 1) * 2;
        private readonly Vector3[] points = new Vector3[Strip * 2];
        private readonly float length, beam;
        private readonly OceanSurface ocean;
        private readonly Mesh mesh;
        private readonly MeshRenderer renderer;
        private readonly Material material;
        private float amount;

        public BowFoam(Transform parent, OceanSurface surface, float length, float width)
        {
            this.length = length;
            beam = width;
            ocean = surface;
            var obj = new GameObject("Waterline foam", typeof(MeshFilter), typeof(MeshRenderer));
            obj.transform.SetParent(parent, false);
            mesh = new Mesh { name = "Bow and chine contact" };
            mesh.MarkDynamic();
            var uv = new Vector2[points.Length];
            var triangles = new int[Steps * 12];
            int n = 0;
            for (int s = 0; s < 2; ++s)
            for (int i = 0; i <= Steps; ++i)
            {
                int k = s * Strip + i * 2;
                float t = (float)i / Steps;
                uv[k] = new Vector2(t, 0f);
                uv[k + 1] = new Vector2(t, 1f);
                if (i == Steps) continue;
                triangles[n++] = k; triangles[n++] = k + 2; triangles[n++] = k + 1;
                triangles[n++] = k + 2; triangles[n++] = k + 3; triangles[n++] = k + 1;
            }
            mesh.vertices = points;
            mesh.uv = uv;
            mesh.triangles = triangles;
            obj.GetComponent<MeshFilter>().sharedMesh = mesh;
            renderer = obj.GetComponent<MeshRenderer>();
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.enabled = false;
            material = new Material(Resources.Load<Shader>("BowFoam"));
            renderer.sharedMaterial = material;
        }

        public void Update(Vector3 origin, Vector3 forward, float speed, float time, float dt)
        {
            float speedFactor = Mathf.Clamp01((speed / length - .018f) / .40f);
            float target = Mathf.Sqrt(speedFactor);
            amount = Mathf.Lerp(amount, target, 1f - Mathf.Exp(-dt * (target < amount ? 3.8f : 8f)));
            renderer.enabled = amount > .012f;
            if (!renderer.enabled) return;
            material.SetFloat("_Strength", amount);
            Vector3 side = Vector3.Cross(forward, Vector3.up);
            for (int s = 0; s < 2; ++s)
            for (int i = 0; i <= Steps; ++i)
            {
                float t = (float)i / Steps;
                float bow = Mathf.Clamp01(t * 5.6f);
                float halfWidth = .29f + .19f * bow + t * .045f;
                float spread = (.10f + .16f * amount) * (1f + .11f * Mathf.Sin(t * 31f - time * 5f + 2f * s));
                Vector3 p = origin + forward * (length * (.505f - .94f * t));
                Vector3 outward = side * (s == 0 ? -beam : beam);
                int k = s * Strip + i * 2;
                points[k] = OnWater(p + outward * (halfWidth - .065f), time);
                points[k + 1] = OnWater(p + outward * (halfWidth + spread), time);
            }
            mesh.vertices = points;
            mesh.RecalculateBounds();
        }

        private Vector3 OnWater(Vector3 point, float time)
        {
            point.y = (ocean ? ocean.SampleHeight(point, time) : .015f) + .04f;
            return point;
        }

        public void Clear()
        {
            amount = 0f;
            if (renderer) renderer.enabled = false;
        }

        public void Dispose()
        {
            Object.Destroy(mesh);
            Object.Destroy(material);
        }
    }
}
