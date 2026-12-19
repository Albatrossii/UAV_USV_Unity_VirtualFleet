using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace UavUsv
{
    // All M3s share the same light geometry. The strips and four optical halos
    // occupy one draw call per vehicle, without a post-process or point lights.
    internal sealed class M3PositionLights
    {
        private static Mesh mesh;
        private static Material markers;
        private static Material graphite;
        private readonly List<Vector3> positions = new List<Vector3>(384);
        private readonly List<Vector2> corners = new List<Vector2>(384);
        private readonly List<int> triangles = new List<int>(576);

        public static Material Graphite
        {
            get
            {
                if (!graphite)
                {
                    var shader = Resources.Load<Shader>("M3Graphite");
                    graphite = shader && shader.isSupported
                        ? new Material(shader) { name = "M3-F900 graphite" }
                        : SceneFactory.Material("M3-F900 graphite", new Color(.19f, .24f, .27f), .16f, .44f);
                }
                return graphite;
            }
        }

        public static M3PositionLights Begin() => mesh ? null : new M3PositionLights();

        public void AddArm(Vector3 socket, Vector3 elbow, Vector3 motor)
        {
            // Follow the two segments just above the curved carbon tubes.
            Vector3 edge = Vector3.Cross(Vector3.up, motor - socket).normalized * .006f;
            Vector3 start = socket + Vector3.up * .0305f;
            Vector3 bend = elbow + Vector3.up * .0305f;
            Vector3 end = Vector3.Lerp(elbow, motor, .76f) + Vector3.up * .027f;
            Quad(start - edge, start + edge, bend + edge, bend - edge);
            Quad(bend - edge, bend + edge, end + edge, end - edge);

            const int segments = 20;
            Vector3 center = motor + Vector3.up * .011f;
            Vector3 height = Vector3.up * .012f;
            Vector3 last = center + Vector3.right * .0385f;
            for (int i = 1; i <= segments; i++)
            {
                float angle = 2f * Mathf.PI * i / segments;
                Vector3 next = center + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * .0385f;
                Quad(last, next, next + height, last + height);
                last = next;
            }
            // Only the shader expands this quad. Bounds stay inside the rotors.
            Vector3 lamp = motor + Vector3.up * .041f;
            Quad(lamp, lamp, lamp, lamp, true);
        }

        private void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, bool halo = false)
        {
            int first = positions.Count;
            positions.Add(a); positions.Add(b); positions.Add(c); positions.Add(d);
            corners.Add(halo ? new Vector2(-1f, -1f) : Vector2.zero);
            corners.Add(halo ? new Vector2( 1f, -1f) : Vector2.zero);
            corners.Add(halo ? new Vector2( 1f,  1f) : Vector2.zero);
            corners.Add(halo ? new Vector2(-1f,  1f) : Vector2.zero);
            triangles.Add(first); triangles.Add(first + 1); triangles.Add(first + 2);
            triangles.Add(first); triangles.Add(first + 2); triangles.Add(first + 3);
        }

        private Mesh Build()
        {
            Quad(new Vector3(-.061f, .486f, -.082f), new Vector3(.061f, .486f, -.082f),
                 new Vector3(.061f, .486f, -.058f), new Vector3(-.061f, .486f, -.058f));
            Quad(new Vector3(-.085f, .339f, -.171f), new Vector3(.085f, .339f, -.171f),
                 new Vector3(.085f, .358f, -.171f), new Vector3(-.085f, .358f, -.171f));

            var result = new Mesh { name = "M3-F900 position lights" };
            result.SetVertices(positions);
            result.SetUVs(0, corners);
            result.SetTriangles(triangles, 0);
            return result;
        }

        public static void Attach(Transform body, M3PositionLights builder)
        {
            if (!markers)
            {
                Shader shader = Resources.Load<Shader>("M3PositionLights");
                if (!shader || !shader.isSupported) return;
                markers = new Material(shader) { name = "M3-F900 cyan markers" };
            }
            if (!mesh) mesh = builder.Build();
            var child = new GameObject("M3-F900 position lights");
            child.transform.SetParent(body, false);
            child.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = child.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = markers;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        }
    }
}
