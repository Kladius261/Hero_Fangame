using UnityEngine;

namespace HeroFangame.Player
{
    /// <summary>
    /// "Ice buildup on hit": faceted ice spikes that sprout where the breath
    /// touches a surface (a frozen target, or the screen edge it is billowing
    /// against), pop up with a little overshoot, linger, then shrink away. The
    /// spikes live in world space, so sweeping the breath across a surface
    /// leaves a short-lived trail of frost behind it. All spikes are drawn as
    /// one procedurally rebuilt mesh with FreezeBreathCrystal's vertex-color
    /// shader -- no textures required.
    /// </summary>
    public class FreezeBreathContactFrost : MonoBehaviour
    {
        private const int MaxSpikes = 44;

        private struct Spike
        {
            public bool alive;
            public Vector2 basePoint;
            public Vector2 up;
            public Vector2 side;
            public float width;
            public float height;
            public float age;
            public float life;
            public float growTime;
            public float shade;
        }

        private readonly Spike[] spikes = new Spike[MaxSpikes];

        private Mesh mesh;
        private MeshRenderer meshRenderer;
        private Vector3[] vertices;
        private Color[] colors;
        private Vector2[] uvs;
        private int[] triangles;

        private bool inContact;
        private float spawnAccumulator;
        private int nextSlot;

        private float spawnRate = 46f;
        private float minHeight = 0.28f;
        private float maxHeight = 0.85f;
        private float lifeMin = 0.7f;
        private float lifeMax = 1.15f;
        private float lingerAfterRelease = 0.35f;

        private static readonly Color LightFacet = new Color(0.75f, 1.05f, 1.35f, 0.95f);
        private static readonly Color DarkFacet = new Color(0.30f, 0.62f, 1.05f, 0.9f);

        public void Configure(Material material, int sortingOrder, string sortingLayer)
        {
            EnsureMesh();
            meshRenderer.sharedMaterial = material;
            meshRenderer.sortingOrder = sortingOrder;
            meshRenderer.sortingLayerName = sortingLayer;
        }

        /// <summary>Call every frame the breath is touching a surface.</summary>
        /// <param name="point">Contact point in world space.</param>
        /// <param name="normal">Outward surface normal (pointing back toward the player).</param>
        /// <param name="halfSpan">Half-width of the contact patch spikes may spread across.</param>
        public void SetContact(Vector2 point, Vector2 normal, float halfSpan)
        {
            EnsureMesh();
            inContact = true;
            Vector2 n = normal.sqrMagnitude > 0.0001f ? normal.normalized : Vector2.up;
            Vector2 tangent = new Vector2(-n.y, n.x);

            spawnAccumulator += spawnRate * Time.deltaTime;
            while (spawnAccumulator >= 1f)
            {
                spawnAccumulator -= 1f;
                float offset = Random.Range(-1f, 1f);
                float centered = 1f - Mathf.Abs(offset) * 0.55f;
                float tiltDegrees = Random.Range(-28f, 28f) + offset * 14f;
                Vector2 up = Rotate(n, tiltDegrees * Mathf.Deg2Rad);
                SpawnSpike(
                    point + tangent * offset * halfSpan + n * Random.Range(-0.03f, 0.08f),
                    up,
                    Random.Range(0.12f, 0.3f),
                    Random.Range(minHeight, maxHeight) * centered);
            }
        }

        public void EndContact()
        {
            if (!inContact)
            {
                return;
            }
            inContact = false;
            spawnAccumulator = 0f;
            for (int i = 0; i < spikes.Length; i++)
            {
                if (spikes[i].alive)
                {
                    spikes[i].life = Mathf.Min(spikes[i].life, spikes[i].age + lingerAfterRelease);
                }
            }
        }

        private void SpawnSpike(Vector2 basePoint, Vector2 up, float width, float height)
        {
            int slot = nextSlot;
            nextSlot = (nextSlot + 1) % MaxSpikes;
            spikes[slot] = new Spike
            {
                alive = true,
                basePoint = basePoint,
                up = up,
                side = new Vector2(-up.y, up.x),
                width = width,
                height = height,
                age = 0f,
                life = Random.Range(lifeMin, lifeMax),
                growTime = Random.Range(0.1f, 0.18f),
                shade = Random.value,
            };
        }

        private void LateUpdate()
        {
            if (mesh == null)
            {
                return;
            }

            int vi = 0;
            int ti = 0;
            for (int i = 0; i < spikes.Length; i++)
            {
                if (!spikes[i].alive)
                {
                    continue;
                }
                spikes[i].age += Time.deltaTime;
                if (spikes[i].age >= spikes[i].life)
                {
                    spikes[i].alive = false;
                    continue;
                }

                ref Spike s = ref spikes[i];
                float grow = Mathf.Clamp01(s.age / s.growTime);
                float height = s.height * EaseOutBack(grow);
                float shrink = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(s.life - 0.35f, s.life, s.age));
                height *= shrink;
                float width = s.width * Mathf.Lerp(0.5f, 1f, grow) * Mathf.Lerp(0.4f, 1f, shrink);

                Vector2 bl = s.basePoint - s.side * width * 0.5f;
                Vector2 br = s.basePoint + s.side * width * 0.5f;
                Vector2 bc = s.basePoint + s.up * height * 0.12f;
                Vector2 tip = s.basePoint + s.up * height + s.side * (s.shade - 0.5f) * width * 0.4f;

                Color light = Color.Lerp(LightFacet, Color.white, s.shade * 0.35f);
                Color dark = Color.Lerp(DarkFacet, LightFacet, s.shade * 0.25f);
                light.a *= shrink;
                dark.a *= shrink;

                // Left facet (lit) and right facet (shaded) meeting on a central ridge.
                Write(vi + 0, bl, light, 0f, 0f);
                Write(vi + 1, bc, light, 1f, 0.1f);
                Write(vi + 2, tip, light, 1f, 1f);
                Write(vi + 3, bc, dark, 1f, 0.1f);
                Write(vi + 4, br, dark, 0f, 0f);
                Write(vi + 5, tip, dark, 1f, 1f);
                vi += 6;
                ti += 6;
            }

            for (int i = vi; i < vertices.Length; i++)
            {
                vertices[i] = Vector3.zero;
                colors[i] = Color.clear;
            }

            mesh.vertices = vertices;
            mesh.colors = colors;
            mesh.uv = uvs;
            mesh.triangles = triangles;
            mesh.bounds = new Bounds(transform.InverseTransformPoint(transform.position), new Vector3(60f, 60f, 1f));
            meshRenderer.enabled = vi > 0;
        }

        private void Write(int index, Vector2 world, Color color, float u, float v)
        {
            vertices[index] = transform.InverseTransformPoint(new Vector3(world.x, world.y, transform.position.z));
            colors[index] = color;
            uvs[index] = new Vector2(u, v);
        }

        private void EnsureMesh()
        {
            if (mesh != null)
            {
                return;
            }

            mesh = new Mesh { name = "FreezeBreathContactFrost" };
            mesh.MarkDynamic();
            int vertexCount = MaxSpikes * 6;
            vertices = new Vector3[vertexCount];
            colors = new Color[vertexCount];
            uvs = new Vector2[vertexCount];
            triangles = new int[vertexCount];
            for (int i = 0; i < vertexCount; i++)
            {
                triangles[i] = i;
            }

            var filter = gameObject.GetComponent<MeshFilter>();
            if (filter == null)
            {
                filter = gameObject.AddComponent<MeshFilter>();
            }
            filter.sharedMesh = mesh;

            meshRenderer = gameObject.GetComponent<MeshRenderer>();
            if (meshRenderer == null)
            {
                meshRenderer = gameObject.AddComponent<MeshRenderer>();
            }
            meshRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            meshRenderer.receiveShadows = false;
            meshRenderer.enabled = false;
        }

        private void OnDestroy()
        {
            if (mesh != null)
            {
                Destroy(mesh);
            }
        }

        private static Vector2 Rotate(Vector2 v, float radians)
        {
            float c = Mathf.Cos(radians);
            float s = Mathf.Sin(radians);
            return new Vector2(v.x * c - v.y * s, v.x * s + v.y * c);
        }

        private static float EaseOutBack(float t)
        {
            const float c1 = 1.9f;
            const float c3 = c1 + 1f;
            float p = t - 1f;
            return 1f + c3 * p * p * p + c1 * p * p;
        }
    }
}
