using UnityEngine;

namespace UavUsv
{
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class OceanSurface : MonoBehaviour
    {
        public int resolution = 180;
        [Min(1f)] public float width = 1050f;
        [Min(1f)] public float length = 900f;
        [Min(0f)] public float horizonExtent;
        [Range(0f, .45f)] public float edgeIrregularity = .16f;
        [Range(0f, 20f)] public float windSpeed = 7f;
        [Range(0f, 360f)] public float windDirectionDegrees = 28f;
        [Range(0f, 1.5f)] public float waveAmplitude = .26f;
        private const int HorizonRows = 16;
        private static readonly Vector2 SecondWaveDirection = new Vector2(Mathf.Cos(.62f), Mathf.Sin(.62f));
        private static readonly Vector2 ThirdWaveDirection = new Vector2(Mathf.Cos(-.95f), Mathf.Sin(-.95f));
        private static readonly Vector2 FourthWaveDirection = new Vector2(Mathf.Cos(1.35f), Mathf.Sin(1.35f));
        private Mesh mesh;
        private Material oceanMaterial;
        private Vector2 waveWind;
        private float waveSpeedScale;

        private void Awake()
        {
            mesh = new Mesh { name = "Procedural Gerstner Ocean", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            int horizonRows = horizonExtent > Mathf.Max(width, length) * .5f ? HorizonRows : 0;
            int segments = resolution + horizonRows * 2;
            int n = segments + 1;
            var vertices = new Vector3[n * n];
            var uv = new Vector2[n * n];
            var triangles = new int[segments * segments * 6];
            for (int z = 0; z < n; z++)
            for (int x = 0; x < n; x++)
            {
                int i = z * n + x;
                float u = (float)(x - horizonRows) / resolution;
                float v = (float)(z - horizonRows) / resolution;
                Vector2 p = new Vector2(
                    GridCoordinate(x, horizonRows, width),
                    GridCoordinate(z, horizonRows, length)
                );
                p = WarpEdge(p);
                vertices[i] = new Vector3(p.x, 0, p.y);
                uv[i] = new Vector2(u, v);
            }
            int t = 0;
            for (int z = 0; z < segments; z++)
            for (int x = 0; x < segments; x++)
            {
                int i = z * n + x;
                triangles[t++] = i; triangles[t++] = i + n; triangles[t++] = i + 1;
                triangles[t++] = i + 1; triangles[t++] = i + n; triangles[t++] = i + n + 1;
            }
            mesh.vertices = vertices;
            mesh.uv = uv;
            mesh.triangles = triangles;
            mesh.RecalculateNormals();
            var bounds = mesh.bounds;
            bounds.Expand(Vector3.up * 3f);
            mesh.bounds = bounds;
            GetComponent<MeshFilter>().sharedMesh = mesh;
            var shader = Resources.Load<Shader>("WindOcean") ?? Shader.Find("UavUsv/WindOcean");
            if (shader)
            {
                oceanMaterial = new Material(shader) { name = "Runtime Wind Ocean" };
                GetComponent<MeshRenderer>().sharedMaterial = oceanMaterial;
                ApplyWind();
            }
        }

        private float GridCoordinate(int index, int horizonRows, float span)
        {
            int interior = index - horizonRows;
            float halfSpan = span * .5f;
            if (interior >= 0 && interior <= resolution)
                return (interior / (float)resolution - .5f) * span;

            // Share the outer rows with the simulation mesh so displaced water
            // reaches the horizon without overlapping a second plane.
            float outerFraction = Mathf.Abs(interior - Mathf.Clamp(interior, 0, resolution)) /
                                  (float)horizonRows;
            float distance = Mathf.Lerp(halfSpan, horizonExtent, outerFraction * outerFraction);
            return interior < 0 ? -distance : distance;
        }

        private void Update()
        {
            ApplyWind();
        }

        private void ApplyWind()
        {
            if (!oceanMaterial) return;
            float radians = windDirectionDegrees * Mathf.Deg2Rad;
            float windX = Mathf.Cos(radians);
            float windZ = Mathf.Sin(radians);
            waveWind = new Vector2(windX + .0001f, windZ).normalized;
            waveSpeedScale = Mathf.Lerp(.45f, 1.05f, Mathf.Clamp01(windSpeed / 15f));
            oceanMaterial.SetVector("_WindDirection", new Vector4(windX, 0, windZ, 0));
            oceanMaterial.SetFloat("_WindSpeed", windSpeed);
            oceanMaterial.SetFloat("_WaveAmplitude", waveAmplitude);
        }

        // Match the vertex displacement in WindOcean so world-space effects follow its surface.
        public float SampleHeight(Vector3 worldPosition, float time)
        {
            if (!oceanMaterial) return transform.position.y;

            var position = new Vector2(worldPosition.x, worldPosition.z);
            var crosswind = new Vector2(-waveWind.y, waveWind.x);
            var windCoordinates = new Vector2(Vector2.Dot(position, waveWind), Vector2.Dot(position, crosswind));
            float scaledTime = time * waveSpeedScale;
            float height = .42f * SampleWave(windCoordinates.x, 95f, .28f * scaledTime)
                         + .30f * SampleWave(Vector2.Dot(windCoordinates, SecondWaveDirection), 58f, .40f * scaledTime + 1.3f)
                         + .18f * SampleWave(Vector2.Dot(windCoordinates, ThirdWaveDirection), 34f, .55f * scaledTime + 2.5f)
                         + .10f * SampleWave(Vector2.Dot(windCoordinates, FourthWaveDirection), 21f, .72f * scaledTime + .8f);
            return transform.position.y + height * waveAmplitude;
        }

        private static float SampleWave(float distance, float wavelength, float phase)
        {
            return Mathf.Sin(distance * ((2f * Mathf.PI) / wavelength) + phase);
        }

        private void OnDestroy()
        {
            if (oceanMaterial) Destroy(oceanMaterial);
            if (mesh) Destroy(mesh);
        }

        private Vector2 WarpEdge(Vector2 point)
        {
            if (edgeIrregularity <= 0f)
                return point;

            float halfX = width * .5f;
            float halfY = length * .5f;
            float edgeBand = Mathf.Min(width, length) * .22f;
            float distanceToEdge = Mathf.Min(
                Mathf.Min(point.x + halfX, halfX - point.x),
                Mathf.Min(point.y + halfY, halfY - point.y)
            );
            float edgeWeight = 1f - Mathf.Clamp01(distanceToEdge / edgeBand);
            if (edgeWeight <= 0f)
                return point;

            Vector2 fromCenter = point.sqrMagnitude > .001f
                ? point.normalized
                : Vector2.up;
            float angle = Mathf.Atan2(fromCenter.y, fromCenter.x);
            float wave =
                Mathf.Sin(angle * 5.0f + .35f) * .46f +
                Mathf.Sin(angle * 9.0f + 1.8f) * .31f +
                Mathf.Sin(angle * 15.0f - .7f) * .18f;
            float offset =
                wave * Mathf.Min(width, length) *
                edgeIrregularity * .42f * edgeWeight;
            return point + fromCenter * offset;
        }
    }
}
