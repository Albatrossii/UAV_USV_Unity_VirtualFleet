using System.Collections.Generic;
using UnityEngine;

namespace UavUsv
{
    // Both replay boats share one flat-shaded mesh and material. Local +X is
    // the bow. The pose, presentation scale and wake stay on the original root.
    internal sealed class GreyDeckBoat
    {
        private static Mesh sharedMesh;
        private static Material sharedPaint;

        public static void Attach(Transform parent)
        {
            if (!sharedMesh) sharedMesh = new GreyDeckBoat().Build();
            if (!sharedPaint)
                sharedPaint = new Material(Resources.Load<Shader>("GreyDeckPaint"))
                    { name = "Fleet cold grey and vermilion" };
            var boat = new GameObject("Grey deck launch", typeof(MeshFilter), typeof(MeshRenderer));
            boat.transform.SetParent(parent, false);
            boat.GetComponent<MeshFilter>().sharedMesh = sharedMesh;
            boat.GetComponent<MeshRenderer>().sharedMaterial = sharedPaint;
        }

        // Vertex RGB stores the sRGB paint, alpha selects paint, glass or lamp.
        private static readonly Color32 Hull = new Color32(90, 104, 114, 0);
        private static readonly Color32 Deck = new Color32(135, 148, 158, 0);
        private static readonly Color32 Roof = new Color32(44, 53, 61, 0);
        private static readonly Color32 Glass = new Color32(32, 44, 53, 128);
        private static readonly Color32 Red = new Color32(230, 57, 70, 0);
        private static readonly Color32 Seal = new Color32(30, 37, 44, 0);
        private static readonly Color32 Silver = new Color32(180, 193, 202, 0);
        private static readonly Color32 Lamp = new Color32(255, 62, 67, 255);
        private readonly List<Vector3> vertices = new List<Vector3>();
        private readonly List<Color32> colors = new List<Color32>();
        private readonly List<int> triangles = new List<int>();

        private Mesh Build()
        {
            // 16.5 x 5.8 overall, including the two stern extensions. The
            // stepped sheer and sloped chine meet the water just below y=0.
            var bottom = Outline(-6.64f, 7.54f, 2.30f, -.31f, 1.62f, 1.05f);
            var chine = Outline(-6.89f, 7.98f, 2.73f, .24f, 1.76f, .94f);
            var lower = Outline(-6.93f, 8.13f, 2.80f, .39f, 1.80f, .95f);
            var belt = Outline(-6.96f, 8.19f, 2.83f, .78f, 1.84f, .98f);
            var rail = Outline(-7.02f, 8.25f, 2.90f, .89f, 1.91f, 1.03f);
            var edge = Outline(-7.02f, 8.25f, 2.90f, 1.08f, 1.91f, 1.03f);
            var deck = Outline(-6.91f, 8.14f, 2.79f, 1.21f, 1.84f, .98f);
            Cap(bottom, Roof, true);
            Join(bottom, chine, Roof);
            Join(chine, lower, Hull);
            Join(lower, belt, Red);
            Join(belt, rail, Hull);
            Join(rail, edge, Roof);
            Join(edge, deck, Hull);
            Cap(deck, Deck);

            // Broken safety markings on the foredeck and a long aft stripe.
            for (int side = -1; side <= 1; side += 2)
            {
                Stripe(-6.65f, -2.13f, 2.40f, .35f, side);
                Stripe(4.06f, 4.32f, 2.40f, .35f, side);
                Stripe(4.57f, 4.83f, 2.40f, .35f, side);
                Stripe(5.05f, 6.23f, 2.40f, .35f, side);
                // Pair of sculpted, overhanging stern pods.
                float z = 1.66f * side;
                Plate(-7.66f, -6.84f, .43f, 1.04f, 1.04f, Roof, z);
                Plate(-8.25f, -6.63f, .95f, 1.62f, .83f, Roof, z);
                Plate(-8.06f, -6.82f, 1.61f, 1.68f, .65f, Hull, z);
                Plate(-7.96f, -7.71f, 1.67f, 1.71f, .52f, Seal, z);
                Plate(-7.58f, -7.33f, 1.67f, 1.71f, .52f, Seal, z);
            }
            Plate(7.44f, 7.87f, 1.21f, 1.24f, 2.82f, Red);
            Plate(-4.20f, -2.95f, 1.21f, 1.32f, 1.99f, Seal);
            Plate(-4.15f, -3.00f, 1.30f, 1.57f, 1.91f, Hull);

            Cabin();
            var mesh = new Mesh { name = "Grey deck launch with chamfered hull" };
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.UploadMeshData(true);
            return mesh;
        }

        private void Cabin()
        {
            // Slightly raked wraparound windows, recessed under the roof lip.
            Plate(-1.63f, 5.33f, 1.20f, 1.33f, 4.42f, Roof);
            var sill = Outline(-1.54f, 5.22f, 2.14f, 1.31f, .46f, .46f);
            var ledge = Outline(-1.42f, 5.05f, 2.05f, 1.93f, .46f, .46f);
            var window = Outline(-1.37f, 4.99f, 2.01f, 2.00f, .46f, .46f);
            var brow = Outline(-1.45f, 5.13f, 2.09f, 2.85f, .46f, .46f);
            Join(sill, ledge, Hull);
            Join(ledge, window, Roof);
            Join(window, brow, Glass);
            for (int side = -1; side <= 1; side += 2)
            {
                Plate(-.71f, -.48f, 1.93f, 2.89f, .21f, Roof, 2.00f * side);
                Plate(3.41f, 3.53f, 1.93f, 2.89f, .21f, Roof, 2.00f * side);
            }
            Plate(4.92f, 5.14f, 1.95f, 2.89f, .12f, Roof);
            Plate(-1.77f, 5.43f, 2.84f, 2.96f, 4.58f, Seal);
            Plate(-1.85f, 5.50f, 2.94f, 3.17f, 4.70f, Roof);

            Plate(1.98f, 2.68f, 3.16f, 3.30f, .60f, Hull);
            Join(Outline(2.09f, 2.52f, .16f, 3.29f),
                 Outline(2.84f, 3.09f, .11f, 5.61f), Hull);
            Plate(1.48f, 4.45f, 5.53f, 5.74f, .28f, Silver);
            Cylinder(.45f, 3.17f, 3.29f, .38f, Hull);
            Cylinder(.45f, 3.28f, 3.58f, .32f, Silver);
            Cylinder(2.97f, 5.73f, 5.81f, .21f, Roof);
            Cylinder(2.97f, 5.80f, 6.00f, .16f, Lamp);
        }

        // Horizontal octagonal sections in a common winding, +Y facing.
        private static Vector3[] Outline(float aft, float fore, float halfWidth, float y,
            float rake = .08f, float tip = .08f, float z = 0f)
        {
            float corner = Mathf.Min(.24f, halfWidth * .36f, (fore - aft) * .20f);
            float port = z + halfWidth, starboard = z - halfWidth;
            return new[]
            {
                new Vector3(aft + corner, y, port), new Vector3(fore - rake, y, port),
                new Vector3(fore, y, port - tip), new Vector3(fore, y, starboard + tip),
                new Vector3(fore - rake, y, starboard), new Vector3(aft + corner, y, starboard),
                new Vector3(aft, y, starboard + corner), new Vector3(aft, y, port - corner)
            };
        }

        private void Plate(float aft, float fore, float y0, float y1, float width, Color32 paint, float z = 0f)
        {
            float cut = Mathf.Min(.17f, width * .18f, (fore - aft) * .18f);
            float bevel = Mathf.Min(cut * .5f, (y1 - y0) * .28f);
            var foot = Outline(aft, fore, width * .5f, y0, cut, cut, z);
            var edge = Outline(aft, fore, width * .5f, y1 - bevel, cut, cut, z);
            var top = Outline(aft + bevel, fore - bevel, width * .5f - bevel, y1, cut, cut, z);
            Cap(foot, paint, true);
            Join(foot, edge, paint);
            Join(edge, top, paint);
            Cap(top, paint);
        }

        private void Cylinder(float x, float y0, float y1, float radius, Color32 color)
        {
            var foot = new Vector3[12];
            var top = new Vector3[12];
            for (int i = 0; i < foot.Length; i++)
            {
                float a = Mathf.PI * 2f * i / foot.Length;
                foot[i] = new Vector3(x + Mathf.Cos(a) * radius, y0, -Mathf.Sin(a) * radius);
                top[i] = foot[i] + Vector3.up * (y1 - y0);
            }
            Join(foot, top, color);
            Cap(top, color);
        }

        private void Stripe(float aft, float fore, float z, float width, int side)
        {
            float lo = z * side - width * .5f, hi = lo + width;
            float slant = side * .22f;
            Cap(new[]
            {
                new Vector3(aft + slant, 1.236f, hi), new Vector3(fore + slant, 1.236f, hi),
                new Vector3(fore, 1.236f, lo), new Vector3(aft, 1.236f, lo)
            }, Red);
        }

        private void Join(Vector3[] lower, Vector3[] upper, Color32 color)
        {
            for (int i = 0; i < lower.Length; i++)
            {
                int j = (i + 1) % lower.Length;
                Cap(new[] { lower[i], lower[j], upper[j], upper[i] }, color);
            }
        }

        private void Cap(Vector3[] face, Color32 color, bool reverse = false)
        {
            int start = vertices.Count;
            vertices.AddRange(face);
            for (int i = 0; i < face.Length; i++) colors.Add(color);
            for (int i = 1; i < face.Length - 1; i++)
            {
                triangles.Add(start);
                triangles.Add(start + (reverse ? i + 1 : i));
                triangles.Add(start + (reverse ? i : i + 1));
            }
        }
    }
}
