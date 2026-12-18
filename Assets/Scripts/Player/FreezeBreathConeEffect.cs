using UnityEngine;

namespace HeroFangame.Player
{
    /// <summary>
    /// Visuals for Freeze Breath. Draws the same bent, fan-shaped region that
    /// FreezeBreathAbility actually hit-tests (both read one
    /// <see cref="FreezeBreathShape"/>), as five layers:
    ///  - Core stream + turbulent gas body + wavy flow ribbons: one procedural
    ///    fan mesh shaded by FreezeBreathGas. It starts as a thin sector-shaped
    ///    line that opens into a wide fan with hold time (and, after release,
    ///    collapses back into the thin line, which fades out); its centerline
    ///    bends with the Up/Down aim, and it wobbles like a gas while the aim
    ///    sweeps.
    ///  - Frost mist: soft volume particles scattered through the fan.
    ///  - Ice particles: snowflake glints and shards drifting with the flow.
    ///  - Wind streaks: fast stretched lines carried along the bent heading.
    ///  - Contact frost: ice spikes that build up where the breath lands
    ///    (see <see cref="FreezeBreathContactFrost"/>).
    /// The mist/sparkle/streak systems are emitted from code in world space
    /// (rather than from a fixed box shape) so their puffs follow the curve
    /// and trail behind a sweeping aim. Stopping lets already-alive particles
    /// fade out while the gas mesh shrinks back into its thin line and fades,
    /// instead of cutting off.
    /// </summary>
    public class FreezeBreathConeEffect : MonoBehaviour
    {
        [Header("Mist / Sparkle")]
        [SerializeField] private ParticleSystem mistParticles;
        [SerializeField] private ParticleSystem sparkleParticles;
        [Tooltip("Mist emission per second for a tap-sized breath. Scaled by the fan's actual area.")]
        [SerializeField] private float tapEmissionRate = 440f;
        [Tooltip("Mist emission per second for a hold-sized (rectangle) breath. Scaled by the fan's actual area, so a wide fan stays dense.")]
        [SerializeField] private float holdEmissionRate = 300f;
        [SerializeField] private float sparkleEmissionRate = 52f;
        [SerializeField] private int tapBurstCount = 68;
        [Tooltip("Fan area (world units^2) that the emission rates above were tuned for -- the old rectangular hold cone.")]
        [SerializeField] private float emissionReferenceArea = 10.9f;
        [Tooltip("Same, for the tap-sized breath.")]
        [SerializeField] private float tapEmissionReferenceArea = 5.5f;

        [Header("Wind Streaks")]
        [SerializeField] private ParticleSystem streakParticles;
        [SerializeField] private float streakEmissionRate = 130f;

        [Header("Particle Flow")]
        [Tooltip("Breath reach (world units) that the particle speeds below were tuned for. Longer breaths scale them up proportionally.")]
        [SerializeField] private float referenceReach = 4.375f;
        [SerializeField] private Vector2 mistSpeed = new Vector2(2.8f, 4.6f);
        [SerializeField] private Vector2 sparkleSpeed = new Vector2(1.5f, 3.2f);
        [SerializeField] private Vector2 streakSpeed = new Vector2(9f, 13f);
        [Tooltip("Sideways speed (at the fan's edge, fully open) that makes the mist billow outward as it travels.")]
        [SerializeField] private float lateralSpreadSpeed = 1.6f;
        [Tooltip("Chance a sparkle is a larger snowflake/shard.")]
        [Range(0f, 1f)] [SerializeField] private float bigShardChance = 0.18f;

        [Header("Gas Fan (procedural mesh)")]
        [Tooltip("FreezeBreathGas material; each of the three layers gets its own instance of it.")]
        [SerializeField] private Material gasMaterial;
        [Tooltip("Base sorting order, where the far halves of the flow waves sit. Outer and middle mist are below it; inner mist, core stream and the near halves of the waves are above.")]
        [SerializeField] private int gasSortingOrder = 2;
        [Tooltip("Core stream length as a fraction of the breath's reach: the short, bright jet at its heart.")]
        [Range(0.2f, 1f)] [SerializeField] private float coreLengthFraction = 0.55f;
        [Tooltip("Core stream width as a fraction of the fan's local width.")]
        [Range(0.1f, 1f)] [SerializeField] private float coreWidthFraction = 0.26f;
        [Tooltip("The core never gets thinner than this half-width (world units), so it still reads while the breath is a thin line.")]
        [SerializeField] private float coreMinHalfWidth = 0.07f;
        [Tooltip("Outer frost mist length / width relative to the fan: slightly larger so the cloud overflows the streamers.")]
        [SerializeField] private float mistLengthScale = 1.06f;
        [SerializeField] private float mistWidthScale = 1.32f;
        [Tooltip("Middle frost mist: brighter and narrower than the outer cloud.")]
        [SerializeField] private float middleMistLengthScale = 0.94f;
        [SerializeField] private float middleMistWidthScale = 0.92f;
        [Tooltip("Inner frost mist: the brightest, clearest and narrowest cloud, hugging the core.")]
        [SerializeField] private float innerMistLengthScale = 0.8f;
        [SerializeField] private float innerMistWidthScale = 0.6f;
        [Tooltip("How far the flow-wave strands may coil, relative to the fan width: above 1 lets them wrap slightly outside it.")]
        [SerializeField] private float waveWidthScale = 1.18f;
        [Range(8, 64)] [SerializeField] private int gasColumns = 30;
        [Range(4, 24)] [SerializeField] private int gasRows = 12;
        [Tooltip("How quickly the fan's reach shoots out from the mouth when the breath starts (the 'initial burst').")]
        [SerializeField] private float growDuration = 0.12f;
        [Tooltip("After release: seconds for the wide fan to shrink back into the thin line (the opening played in reverse).")]
        [SerializeField] private float collapseDuration = 0.25f;
        [Tooltip("After the fan has collapsed: seconds for the remaining thin line to fade out.")]
        [SerializeField] private float lineFadeDuration = 0.1f;
        [Tooltip("How much of its length the thin line draws back toward the mouth while it fades (0 = stays put, 1 = fully retracts).")]
        [Range(0f, 1f)] [SerializeField] private float lineRetract = 0.35f;
        [Tooltip("Speed of the opening during a tap's short pulse, relative to a hold (1 = same). Below 1 keeps a tap a small fan instead of opening all the way before it collapses.")]
        [SerializeField] private float tapOpenSpeed = 0.8f;
        [Tooltip("Size multiplier for mist puffs while the breath is still a thin line, so the puffs don't swamp it. Grows to 1 as the fan opens.")]
        [Range(0.1f, 1f)] [SerializeField] private float thinParticleScale = 0.4f;

        [Header("Contact Frost")]
        [SerializeField] private Material frostMaterial;
        [SerializeField] private int frostSortingOrder = 5;

        [Header("Screen Boundary")]
        [SerializeField] private float boundaryBounce = 0.35f;
        [SerializeField] private float boundaryDampen = 0.25f;
        [SerializeField] private float boundaryLifetimeLoss = 0.15f;
        [SerializeField] private float boundaryPuffInterval = 0.1f;
        [SerializeField] private int boundaryPuffMistCount = 2;
        [SerializeField] private int boundaryPuffSparkleCount = 1;
        [SerializeField] private float boundaryPuffLifetime = 0.3f;
        [SerializeField] private float boundaryPuffRecoilSpeed = 1.5f;
        [SerializeField] private float boundaryPuffJitter = 0.4f;

        private static readonly int LayerId = Shader.PropertyToID("_Layer");
        private static readonly int WaveSideId = Shader.PropertyToID("_WaveSide");
        private static readonly int MistTierId = Shader.PropertyToID("_MistTier");
        private static readonly int LengthScaleId = Shader.PropertyToID("_LengthScale");
        private static readonly int IntensityId = Shader.PropertyToID("_Intensity");
        private static readonly int SpreadId = Shader.PropertyToID("_Spread");
        private static readonly int WaveFreqId = Shader.PropertyToID("_WaveFreq");
        private static readonly int WavePhaseId = Shader.PropertyToID("_WavePhase");
        private static readonly int WaveAmpId = Shader.PropertyToID("_WaveAmp");

        private bool isActive;
        private bool isTapEmission;
        private bool isBoundaryActive;
        private Transform boundaryPlane;
        private float boundaryPuffTimer;

        private FreezeBreathShape shape;
        private float visualReach;
        private float growth;
        private float fade;
        private float drawReach;
        private float releaseElapsed;
        private float spreadAtRelease;
        private bool releasing;

        private float mistAccumulator;
        private float sparkleAccumulator;
        private float streakAccumulator;

        private GasLayer[] gasLayers;

        private FreezeBreathContactFrost frost;
        private int surfaceContactFrame = -1;
        private bool frostTouching;

        private void Awake()
        {
            PrepareForCodeEmission(mistParticles);
            PrepareForCodeEmission(sparkleParticles);
            PrepareForCodeEmission(streakParticles);
            BuildGasMesh();
            BuildFrost();
        }

        /// <summary>
        /// Drives the whole effect for this frame from the shared fan shape.
        /// <paramref name="reach"/> is the (possibly obstacle-clipped) visual
        /// length along the fan -- the hit test itself always uses the full
        /// shape. isTap picks a punchier mist emission and an instant burst;
        /// calling this every frame while held keeps the look in sync with
        /// the player's position, facing, aim and hold time.
        /// </summary>
        public void SetBreath(FreezeBreathShape fanShape, float reach, bool isTap)
        {
            shape = fanShape;
            visualReach = Mathf.Clamp(reach, 0.05f, fanShape.Reach);
            isTapEmission = isTap;

            transform.position = fanShape.Apex;
            transform.rotation = Quaternion.Euler(0f, 0f, fanShape.AimAngleDegrees);

            if (!isActive)
            {
                isActive = true;
                releasing = false;
                growth = 0f;
                drawReach = 0f;
                fade = 1f;
                mistAccumulator = sparkleAccumulator = streakAccumulator = 0f;
                mistParticles?.Play();
                sparkleParticles?.Play();
                streakParticles?.Play();
                EmitMouthBurst();
            }
        }

        public void StopCone()
        {
            if (!isActive)
            {
                return;
            }
            isActive = false;

            // Reverse of the opening: the fan shrinks back into the thin
            // line (LateUpdate), which then fades out.
            releasing = true;
            releaseElapsed = 0f;
            spreadAtRelease = shape != null ? shape.Spread : 0f;

            mistParticles?.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            sparkleParticles?.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            streakParticles?.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            StopSurfaceContact();
        }

        /// <summary>
        /// Called every frame the breath's visual reach stops at a solid
        /// target: ice builds up on the surface it lands on.
        /// </summary>
        public void SetSurfaceContact(Vector2 point, Vector2 normal)
        {
            if (frost == null || shape == null)
            {
                return;
            }
            surfaceContactFrame = Time.frameCount;
            frostTouching = true;
            frost.SetContact(point, normal, FrostSpan());
        }

        public void StopSurfaceContact()
        {
            surfaceContactFrame = -1;
            RefreshFrostEnd();
        }

        private float FrostSpan()
        {
            return Mathf.Clamp(shape.HalfWidth(visualReach) * 0.8f, 0.4f, 1.8f);
        }

        private void RefreshFrostEnd()
        {
            if (frostTouching && surfaceContactFrame < 0 && !isBoundaryActive)
            {
                frostTouching = false;
                frost?.EndContact();
            }
        }

        private void LateUpdate()
        {
            if (shape == null)
            {
                return;
            }

            float retract = 0f;
            if (isActive)
            {
                // The ability only drives the shape on frames it fires; this
                // keeps the thin line widening (and the wave travelling)
                // during the short pulse that follows a tap.
                // A tap is released before the ability fires again, so its
                // short pulse opens faster to read as a small fan instead of
                // a barely-widened line.
                shape.Advance(Time.deltaTime, true, isTapEmission ? tapOpenSpeed : 1f);
                growth = growDuration <= 0.0001f ? 1f : Mathf.MoveTowards(growth, 1f, Time.deltaTime / growDuration);
                fade = 1f;
                EmitParticles(Time.deltaTime);
            }
            else if (releasing)
            {
                shape.Advance(Time.deltaTime, false);
                float collapse = Mathf.Max(0.0001f, collapseDuration);
                float lineFade = Mathf.Max(0.0001f, lineFadeDuration);
                releaseElapsed += Time.deltaTime;

                // Phase 1: the wide fan shrinks into the thin line -- the
                // opening ease played backwards (slow start, quick finish).
                float c = Mathf.Clamp01(releaseElapsed / collapse);
                shape.SetSpread(spreadAtRelease * (1f - c * c));

                // Phase 2: the thin line fades out, drawing back a little.
                float p = Mathf.Clamp01((releaseElapsed - collapse) / lineFade);
                fade = 1f - p;
                retract = lineRetract * p * p;
                if (p >= 1f)
                {
                    releasing = false;
                    fade = 0f;
                }
            }

            float eased = 1f - (1f - growth) * (1f - growth);
            drawReach = Mathf.Min(visualReach, shape.Reach) * eased * (1f - retract);
            RebuildGas();
        }

        // ---------------------------------------------------------------
        // Gas fan mesh
        // ---------------------------------------------------------------

        private sealed class GasLayer
        {
            public string name;
            public float layerId;
            public float waveSide;
            public float mistTier;
            public float lengthScale = 1f;
            public float widthScale = 1f;
            public float minHalfWidth;
            public int sortingOrder;
            public Mesh mesh;
            public MeshRenderer renderer;
            public Material material;
            public Vector3[] vertices;
            public Vector2[] uvs;
            public Vector2[] uvws;
            public Vector2[] halfWidths;
        }

        private void BuildGasMesh()
        {
            if (gasMaterial == null)
            {
                return;
            }

            // Stacked layers over the same bent fan (see FreezeBreathGas), so the
            // strands weave around the middle: outer and middle frost mist, far
            // halves of the flow waves, inner mist, core stream, near halves.
            gasLayers = new[]
            {
                new GasLayer { name = "FrostMistOuter", layerId = 0f, mistTier = 0f, lengthScale = mistLengthScale, widthScale = mistWidthScale, sortingOrder = gasSortingOrder - 2 },
                new GasLayer { name = "FrostMistMiddle", layerId = 0f, mistTier = 1f, lengthScale = middleMistLengthScale, widthScale = middleMistWidthScale, sortingOrder = gasSortingOrder - 1 },
                new GasLayer { name = "FrostMistInner", layerId = 0f, mistTier = 2f, lengthScale = innerMistLengthScale, widthScale = innerMistWidthScale, minHalfWidth = coreMinHalfWidth, sortingOrder = gasSortingOrder + 1 },
                new GasLayer { name = "FlowWavesBehind", layerId = 1f, waveSide = -1f, widthScale = waveWidthScale, sortingOrder = gasSortingOrder },
                new GasLayer { name = "FlowWavesFront", layerId = 1f, waveSide = 1f, widthScale = waveWidthScale, sortingOrder = gasSortingOrder + 3 },
                new GasLayer { name = "CoreStream", layerId = 2f, lengthScale = coreLengthFraction, widthScale = coreWidthFraction, minHalfWidth = coreMinHalfWidth, sortingOrder = gasSortingOrder + 2 },
            };

            int columns = gasColumns;
            int rows = gasRows;
            int vertexCount = (columns + 1) * (rows + 1);
            var triangles = new int[columns * rows * 6];
            int ti = 0;
            for (int c = 0; c < columns; c++)
            {
                for (int r = 0; r < rows; r++)
                {
                    int i0 = c * (rows + 1) + r;
                    int i1 = i0 + 1;
                    int i2 = i0 + rows + 1;
                    int i3 = i2 + 1;
                    triangles[ti++] = i0; triangles[ti++] = i1; triangles[ti++] = i2;
                    triangles[ti++] = i2; triangles[ti++] = i1; triangles[ti++] = i3;
                }
            }

            foreach (var layer in gasLayers)
            {
                layer.vertices = new Vector3[vertexCount];
                layer.uvs = new Vector2[vertexCount];
                layer.uvws = new Vector2[vertexCount];
                layer.halfWidths = new Vector2[vertexCount];

                layer.mesh = new Mesh { name = "FreezeBreath" + layer.name };
                layer.mesh.MarkDynamic();
                layer.mesh.vertices = layer.vertices;
                layer.mesh.uv = layer.uvs;
                layer.mesh.uv2 = layer.uvws;
                layer.mesh.uv3 = layer.halfWidths;
                layer.mesh.triangles = triangles;

                var go = new GameObject(layer.name);
                go.transform.SetParent(transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = layer.mesh;
                layer.renderer = go.AddComponent<MeshRenderer>();
                layer.material = new Material(gasMaterial);
                layer.material.SetFloat(LayerId, layer.layerId);
                layer.material.SetFloat(LengthScaleId, layer.lengthScale);
                layer.material.SetFloat(WaveSideId, layer.waveSide);
                layer.material.SetFloat(MistTierId, layer.mistTier);
                layer.renderer.sharedMaterial = layer.material;
                layer.renderer.sortingOrder = layer.sortingOrder;
                layer.renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                layer.renderer.receiveShadows = false;
                layer.renderer.enabled = false;
            }
        }

        private void RebuildGas()
        {
            if (gasLayers == null)
            {
                return;
            }
            if (fade <= 0f)
            {
                foreach (var layer in gasLayers)
                {
                    layer.renderer.enabled = false;
                }
                return;
            }

            int columns = gasColumns;
            int rows = gasRows;
            var settings = shape.Settings;
            float smoothFade = fade * fade * (3f - 2f * fade);

            foreach (var layer in gasLayers)
            {
                float reach = drawReach * layer.lengthScale;
                for (int c = 0; c <= columns; c++)
                {
                    float u = c / (float)columns;
                    float x = u * reach;
                    float fanHalfWidth = shape.HalfWidth(x);
                    float halfWidth = Mathf.Max(fanHalfWidth * layer.widthScale, layer.minHalfWidth);
                    if (layer.widthScale < 1f)
                    {
                        halfWidth = Mathf.Min(halfWidth, fanHalfWidth);
                    }
                    float center = shape.CenterOffset(x) + shape.Wobble(x);
                    for (int r = 0; r <= rows; r++)
                    {
                        float v = -1f + 2f * r / rows;
                        int i = c * (rows + 1) + r;
                        layer.vertices[i] = new Vector3(x, center + v * halfWidth, 0f);
                        layer.uvs[i] = new Vector2(u, v);
                        layer.uvws[i] = new Vector2(x, v * halfWidth);
                        layer.halfWidths[i] = new Vector2(halfWidth, 0f);
                    }
                }

                layer.mesh.vertices = layer.vertices;
                layer.mesh.uv = layer.uvs;
                layer.mesh.uv2 = layer.uvws;
                layer.mesh.uv3 = layer.halfWidths;
                layer.mesh.RecalculateBounds();

                layer.material.SetFloat(IntensityId, smoothFade);
                layer.material.SetFloat(SpreadId, shape.Spread);
                layer.material.SetFloat(WaveFreqId, settings.wobbleWaves);
                layer.material.SetFloat(WavePhaseId, shape.WavePhase);
                layer.material.SetFloat(WaveAmpId, 0.05f + 0.13f * shape.WobbleEnergy);
                layer.renderer.enabled = true;
            }
        }

        // ---------------------------------------------------------------
        // Particles (emitted from code, in world space, inside the fan)
        // ---------------------------------------------------------------

        private static void PrepareForCodeEmission(ParticleSystem ps)
        {
            if (ps == null)
            {
                return;
            }
            var main = ps.main;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var emission = ps.emission;
            emission.rateOverTime = 0f;
            emission.rateOverDistance = 0f;
            var shapeModule = ps.shape;
            shapeModule.enabled = false;
            var velocity = ps.velocityOverLifetime;
            velocity.enabled = false;
        }

        private float FanArea()
        {
            float r = shape.Reach;
            return r * (shape.HalfWidth(0f) + shape.HalfWidth(r));
        }

        private void EmitParticles(float deltaTime)
        {
            float area = FanArea();
            float areaScale = Mathf.Pow(Mathf.Max(0.1f, area / (isTapEmission ? tapEmissionReferenceArea : emissionReferenceArea)), 0.8f);
            float openness = Mathf.Lerp(1f, 1.45f, shape.Spread);

            mistAccumulator += (isTapEmission ? tapEmissionRate : holdEmissionRate) * areaScale * deltaTime;
            while (mistAccumulator >= 1f)
            {
                mistAccumulator -= 1f;
                EmitMist(openness);
            }

            sparkleAccumulator += sparkleEmissionRate * areaScale * deltaTime;
            while (sparkleAccumulator >= 1f)
            {
                sparkleAccumulator -= 1f;
                EmitSparkle(false);
            }

            streakAccumulator += streakEmissionRate * Mathf.Pow(Mathf.Max(0.1f, area / emissionReferenceArea), 0.6f) * deltaTime;
            while (streakAccumulator >= 1f)
            {
                streakAccumulator -= 1f;
                EmitStreak();
            }
        }

        private float MaxU()
        {
            return Mathf.Clamp01(drawReach / shape.Reach);
        }

        /// <summary>Particles travel proportionally faster when the breath is longer, so they still cover the whole fan.</summary>
        private float SpeedScale()
        {
            return Mathf.Max(0.6f, shape.Reach / Mathf.Max(0.1f, referenceReach));
        }

        /// <summary>Mist puff size multiplier: small while the breath is a thin line, full size once it has opened.</summary>
        private float ThinScale()
        {
            return Mathf.Lerp(thinParticleScale, 1f, Mathf.Sqrt(Mathf.Clamp01(shape.Spread)));
        }

        /// <summary>Picks a point inside the visible part of the fan plus the gas's heading/side there.</summary>
        private void PickFanPoint(float uMin, float uMax, float vSpan, out Vector2 position, out Vector2 heading, out float u, out float v, out float travelLeft)
        {
            float maxU = MaxU();
            u = Mathf.Lerp(uMin, uMax, Random.value) * maxU;
            // Triangular distribution: denser along the core, sparse at the rim.
            v = (Random.value + Random.value - 1f) * vSpan;
            position = shape.SampleWorld(u, v);
            heading = shape.HeadingAt(u * shape.Reach);
            travelLeft = Mathf.Max(0.05f, shape.Reach * maxU - u * shape.Reach);
        }

        private void EmitMist(float openness)
        {
            if (mistParticles == null)
            {
                return;
            }
            PickFanPoint(0f, 1f, 0.95f, out var pos, out var heading, out float u, out float v, out float travelLeft);
            float speed = Random.Range(mistSpeed.x, mistSpeed.y) * SpeedScale();
            Vector2 side = new Vector2(-heading.y, heading.x);
            Vector2 velocity = heading * speed + side * (v * lateralSpreadSpeed * (0.3f + shape.Spread));
            float life = Mathf.Min(Random.Range(0.55f, 0.95f), travelLeft / speed + 0.12f);
            EmitAt(mistParticles, pos, velocity, Mathf.Max(0.18f, life), 1, Random.Range(0.35f, 0.65f) * openness * ThinScale());
        }

        private void EmitSparkle(bool burst)
        {
            if (sparkleParticles == null)
            {
                return;
            }
            PickFanPoint(0.05f, 1f, 0.95f, out var pos, out var heading, out float u, out float v, out float travelLeft);
            float speed = Random.Range(sparkleSpeed.x, sparkleSpeed.y) * SpeedScale();
            Vector2 side = new Vector2(-heading.y, heading.x);
            Vector2 velocity = heading * speed + side * (v * lateralSpreadSpeed * 0.8f + Random.Range(-0.4f, 0.4f));
            float life = Mathf.Min(Random.Range(0.5f, 0.95f), travelLeft / speed + 0.2f);
            bool big = Random.value < bigShardChance;
            float size = big ? Random.Range(0.36f, 0.58f) : Random.Range(0.18f, 0.32f);
            EmitAt(sparkleParticles, pos, velocity, Mathf.Max(0.2f, life), 1, size, Random.Range(80f, 220f) * (Random.value < 0.5f ? -1f : 1f));
        }

        private void EmitStreak()
        {
            if (streakParticles == null)
            {
                return;
            }
            PickFanPoint(0f, 0.55f, 0.8f, out var pos, out var heading, out float u, out float v, out float travelLeft);
            float speed = Random.Range(streakSpeed.x, streakSpeed.y) * SpeedScale();
            Vector2 side = new Vector2(-heading.y, heading.x);
            Vector2 velocity = heading * speed + side * (v * lateralSpreadSpeed * 0.6f);
            float life = Mathf.Min(Random.Range(0.3f, 0.45f), travelLeft / speed + 0.05f);
            EmitAt(streakParticles, pos, velocity, Mathf.Max(0.1f, life), 1, 0f);
        }

        /// <summary>The "Start (charge / exhale)" puff right at the player's mouth.</summary>
        private void EmitMouthBurst()
        {
            for (int i = 0; i < tapBurstCount; i++)
            {
                float u = Random.value * 0.18f;
                float v = Random.Range(-0.9f, 0.9f);
                Vector2 pos = shape.SampleWorld(u, v);
                Vector2 heading = shape.HeadingAt(u * shape.Reach);
                Vector2 side = new Vector2(-heading.y, heading.x);
                Vector2 velocity = heading * Random.Range(mistSpeed.x * 0.8f, mistSpeed.y * 1.4f) * SpeedScale() + side * v * lateralSpreadSpeed;
                EmitAt(mistParticles, pos, velocity, Random.Range(0.4f, 0.8f), 1, Random.Range(0.4f, 0.75f) * ThinScale());
            }
            for (int i = 0; i < tapBurstCount / 4; i++)
            {
                EmitSparkle(true);
            }
        }

        // ---------------------------------------------------------------
        // Screen boundary billow (unchanged behavior)
        // ---------------------------------------------------------------

        /// <summary>
        /// Called every frame the cone's reach is currently cut short by the
        /// camera's screen edge (see FreezeBreathAbility.ApplyCone /
        /// CameraViewBounds) rather than a physical obstacle. Enables
        /// particle collision against an invisible plane positioned right at
        /// that boundary so the mist/streaks visibly billow and curl at the
        /// edge of the screen instead of just having their emission shape
        /// cut short there. Uses the existing mist/sparkle/streak systems —
        /// no extra particle assets required. Frost also builds up against
        /// the edge unless a solid target is already catching it.
        /// </summary>
        public void SetBoundaryContact(Vector2 point, Vector2 direction)
        {
            var plane = GetOrCreateBoundaryPlane();
            plane.position = point;
            // The Collision module treats a referenced Transform's local up
            // axis as the plane's normal. Orient it to face back toward the
            // player (opposing the breath's direction) so outbound
            // particles collide against it instead of passing through.
            // Rotating the default up axis by (direction's angle + 90)
            // always lands it opposite direction, and reduces to +/-90
            // exactly when direction is horizontal.
            plane.rotation = Quaternion.Euler(0f, 0f, Vector2.SignedAngle(Vector2.right, direction) + 90f);

            if (!isBoundaryActive)
            {
                isBoundaryActive = true;
                boundaryPuffTimer = 0f;
                SetCollision(mistParticles, true, plane);
                SetCollision(sparkleParticles, true, plane);
                SetCollision(streakParticles, true, plane);
            }

            if (frost != null && shape != null && surfaceContactFrame != Time.frameCount)
            {
                frostTouching = true;
                frost.SetContact(point, -direction, FrostSpan());
            }

            // The Collision module above only matters for particles that
            // are actually travelling, and a puff pinned to the boundary
            // point gives a guaranteed, clearly visible "billowing against
            // the wall" cue. Explicitly overriding each puff particle's
            // lifetime to a short, fixed duration and giving it a small
            // recoil velocity kicking it back away from the wall keeps the
            // steady-state particle count (and the effect's on-screen
            // footprint) bounded regardless of how long the boundary
            // contact lasts.
            boundaryPuffTimer -= Time.deltaTime;
            if (boundaryPuffTimer <= 0f)
            {
                boundaryPuffTimer = boundaryPuffInterval;
                Vector2 jitter = Random.insideUnitCircle * boundaryPuffJitter;
                Vector2 recoilVelocity = -direction * boundaryPuffRecoilSpeed + jitter;
                EmitAt(mistParticles, point, recoilVelocity, boundaryPuffLifetime, boundaryPuffMistCount);
                EmitAt(sparkleParticles, point, recoilVelocity, boundaryPuffLifetime, boundaryPuffSparkleCount);
            }
        }

        public void StopBoundaryContact()
        {
            if (!isBoundaryActive)
            {
                return;
            }
            isBoundaryActive = false;

            SetCollision(mistParticles, false, null);
            SetCollision(sparkleParticles, false, null);
            SetCollision(streakParticles, false, null);
            RefreshFrostEnd();
        }

        private static void EmitAt(ParticleSystem ps, Vector2 worldPoint, Vector2 worldVelocity, float lifetime, int count, float size = 0f, float spinDegreesPerSecond = 0f)
        {
            if (ps == null || count <= 0)
            {
                return;
            }

            // EmitParams.position/velocity are interpreted in whatever space
            // ps.main.simulationSpace is set to; converting explicitly via
            // the transform keeps this correct regardless of the emitter's
            // current position/rotation or which simulation space the
            // system is configured for.
            Vector3 position;
            Vector3 velocity;
            if (ps.main.simulationSpace == ParticleSystemSimulationSpace.Local)
            {
                position = ps.transform.InverseTransformPoint(worldPoint);
                velocity = ps.transform.InverseTransformVector(worldVelocity);
            }
            else
            {
                position = worldPoint;
                velocity = worldVelocity;
            }

            var emitParams = new ParticleSystem.EmitParams
            {
                position = position,
                velocity = velocity,
                startLifetime = lifetime,
                applyShapeToPosition = false
            };
            if (spinDegreesPerSecond != 0f)
            {
                emitParams.rotation = Random.Range(0f, 360f);
                emitParams.angularVelocity = spinDegreesPerSecond;
            }
            if (size > 0f)
            {
                emitParams.startSize = size;
            }
            ps.Emit(emitParams, count);
        }

        private Transform GetOrCreateBoundaryPlane()
        {
            if (boundaryPlane == null)
            {
                var go = new GameObject("FreezeBreathBoundaryPlane");
                go.transform.SetParent(transform, false);
                boundaryPlane = go.transform;
            }
            return boundaryPlane;
        }

        private void SetCollision(ParticleSystem ps, bool enabled, Transform plane)
        {
            if (ps == null)
            {
                return;
            }

            var collision = ps.collision;
            collision.enabled = enabled;
            if (enabled)
            {
                collision.type = ParticleSystemCollisionType.Planes;
                collision.SetPlane(0, plane);
                collision.bounce = boundaryBounce;
                collision.dampen = boundaryDampen;
                collision.lifetimeLoss = boundaryLifetimeLoss;
            }
        }

        private void BuildFrost()
        {
            if (frostMaterial == null)
            {
                return;
            }
            var go = new GameObject("ContactFrost");
            go.transform.SetParent(transform, false);
            frost = go.AddComponent<FreezeBreathContactFrost>();
            frost.Configure(frostMaterial, frostSortingOrder, "Default");
        }

        private void OnDestroy()
        {
            if (gasLayers == null)
            {
                return;
            }
            foreach (var layer in gasLayers)
            {
                if (layer.mesh != null)
                {
                    Destroy(layer.mesh);
                }
                if (layer.material != null)
                {
                    Destroy(layer.material);
                }
            }
        }
    }
}
