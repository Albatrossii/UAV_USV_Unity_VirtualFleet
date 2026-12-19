using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace UavUsv
{
    internal static class PrototypeBMeshes
    {
        private static Mesh pontoon;
        private static Mesh housing;
        private static Mesh blade;
        private static Mesh rotorDisc;
        private static Material rotorBlur;

        public static void Pontoon(Transform parent, float side, Material material)
        {
            if (!pontoon)
            {
                // X is forward on the fleet boat. The cross sections narrow and
                // rise toward the bow, while the lower chine sits in the water.
                var stations = new[]
                {
                    new Vector4(-.748f, .120f, .177f, -.091f),
                    new Vector4(-.566f, .159f, .202f, -.128f),
                    new Vector4( .175f, .158f, .210f, -.129f),
                    new Vector4( .478f, .123f, .200f, -.102f),
                    new Vector4( .653f, .067f, .154f, -.050f),
                    new Vector4( .750f, .008f, .108f,  .017f)
                };
                var sections = new Vector3[stations.Length][];
                for (int i = 0; i < stations.Length; i++)
                {
                    Vector4 s = stations[i];
                    float chine = Mathf.Lerp(s.w, s.z, .39f);
                    sections[i] = new[]
                    {
                        new Vector3(s.x, s.w, -.23f * s.y), new Vector3(s.x, s.w, .23f * s.y),
                        new Vector3(s.x, chine, .75f * s.y), new Vector3(s.x, s.z * .73f, s.y),
                        new Vector3(s.x, s.z, .89f * s.y), new Vector3(s.x, s.z, -.89f * s.y),
                        new Vector3(s.x, s.z * .73f, -s.y), new Vector3(s.x, chine, -.75f * s.y)
                    };
                }
                pontoon = Loft("USV-M1500 pontoon", sections);
            }
            Add("Aluminium pontoon", parent, pontoon, material, Vector3.forward * side, Vector3.one);
        }

        public static void Housing(string name, Transform parent, Material material, Vector3 position, Vector3 size)
        {
            if (!housing)
            {
                housing = Loft("Bevelled equipment housing", new[]
                {
                    HousingRing(-.5f, .40f, .10f), HousingRing(-.35f, .5f, .13f),
                    HousingRing(.32f, .5f, .13f), HousingRing(.5f, .41f, .10f)
                });
            }
            Add(name, parent, housing, material, position, size);
        }

        public static MeshRenderer Propeller(Transform pivot, Material material)
        {
            if (!blade)
            {
                var outline = new[]
                {
                    new Vector2(.009f, -.010f), new Vector2(.076f, -.019f),
                    new Vector2(.211f, -.024f), new Vector2(.270f, -.018f),
                    new Vector2(.282f, -.004f), new Vector2(.250f, .010f),
                    new Vector2(.134f, .029f), new Vector2(.034f, .017f)
                };
                var bottom = new Vector3[outline.Length];
                var top = new Vector3[outline.Length];
                for (int i = 0; i < outline.Length; i++)
                {
                    bottom[i] = new Vector3(outline[i].x, -.002f, outline[i].y);
                    top[i] = new Vector3(outline[i].x, .002f, outline[i].y);
                }
                blade = Loft("M3-F900 tapered blade", new[] { bottom, top });
            }
            Add("Blade", pivot, blade, material, Vector3.zero, Vector3.one);
            Add("Opposite blade", pivot, blade, material, Vector3.zero, Vector3.one).localRotation =
                Quaternion.Euler(0f, 180f, 0f);

            if (!rotorBlur)
            {
                Shader shader = Resources.Load<Shader>("PrototypeBRotorBlur");
                if (!shader) return null;
                rotorBlur = new Material(shader) { name = "M3-F900 spinning propeller" };
                const float radius = .284f;
                rotorDisc = new Mesh
                {
                    name = "M3-F900 rotor disc",
                    vertices = new[]
                    {
                        new Vector3(-radius, 0f, -radius), new Vector3(-radius, 0f, radius),
                        new Vector3(radius, 0f, -radius), new Vector3(radius, 0f, radius)
                    },
                    uv = new[] { Vector2.zero, Vector2.up, Vector2.right, Vector2.one },
                    triangles = new[] { 0, 1, 2, 2, 1, 3 }
                };
            }
            Transform disc = Add("Rotor motion", pivot, rotorDisc, rotorBlur,
                Vector3.up * .004f, Vector3.one);
            MeshRenderer renderer = disc.GetComponent<MeshRenderer>();
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            renderer.enabled = false;
            return renderer;
        }

        public static void Rod(string name, Transform parent, Vector3 start, Vector3 end, float diameter, Material material)
        {
            Vector3 offset = end - start;
            Transform piece = SceneFactory.Primitive(name, PrimitiveType.Cylinder, parent,
                (start + end) * .5f, new Vector3(diameter, offset.magnitude * .5f, diameter), material).transform;
            piece.localRotation = Quaternion.FromToRotation(Vector3.up, offset);
        }

        private static Vector3[] HousingRing(float y, float edge, float bevel)
        {
            float flat = edge - bevel;
            return new[]
            {
                new Vector3(-flat, y, -edge), new Vector3(flat, y, -edge),
                new Vector3(edge, y, -flat), new Vector3(edge, y, flat),
                new Vector3(flat, y, edge), new Vector3(-flat, y, edge),
                new Vector3(-edge, y, flat), new Vector3(-edge, y, -flat)
            };
        }

        private static Mesh Loft(string name, Vector3[][] sections)
        {
            var vertices = new List<Vector3>();
            var indices = new List<int>();
            var normals = new List<Vector3>();
            int sideCount = sections[0].Length;
            Vector3 center = Vector3.zero;
            foreach (var section in sections)
                foreach (Vector3 point in section)
                    center += point;
            center /= sections.Length * sideCount;

            for (int station = 1; station < sections.Length; station++)
            {
                Vector3[] first = sections[station - 1];
                Vector3[] second = sections[station];
                for (int side = 0; side < sideCount; side++)
                {
                    int next = (side + 1) % sideCount;
                    AddFace(vertices, indices, normals, center, first[side], first[next], second[next], second[side]);
                }
            }
            AddFace(vertices, indices, normals, center, sections[0]);
            AddFace(vertices, indices, normals, center, sections[sections.Length - 1]);

            var mesh = new Mesh { name = name };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetTriangles(indices, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void AddFace(List<Vector3> vertices, List<int> indices, List<Vector3> normals,
            Vector3 center, params Vector3[] face)
        {
            int first = vertices.Count;
            Vector3 normal = Vector3.Cross(face[1] - face[0], face[2] - face[0]).normalized;
            bool flip = Vector3.Dot(normal, face[0] - center) < 0f;
            vertices.AddRange(face);
            for (int i = 0; i < face.Length; i++)
                normals.Add(flip ? -normal : normal);
            for (int i = 1; i < face.Length - 1; i++)
            {
                indices.Add(first);
                indices.Add(first + (flip ? i + 1 : i));
                indices.Add(first + (flip ? i : i + 1));
            }
        }

        private static Transform Add(string name, Transform parent, Mesh mesh, Material material, Vector3 position, Vector3 scale)
        {
            var piece = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            Transform part = piece.transform;
            part.SetParent(parent, false);
            part.localPosition = position;
            part.localScale = scale;
            piece.GetComponent<MeshFilter>().sharedMesh = mesh;
            piece.GetComponent<MeshRenderer>().sharedMaterial = material;
            return part;
        }
    }
}
