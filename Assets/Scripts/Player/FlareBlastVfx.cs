using UnityEngine;

namespace HeroFangame.Player
{
    /// <summary>
    /// Draws the Flare Blast's visuals: the darkness, inner charge, outer
    /// blast, form transition and the aura worn during the enhanced form. It
    /// only draws what FlareBlastAbility's timeline asks for, frame by frame,
    /// so it has no clock of its own apart from the aura's animation.
    /// </summary>
    public class FlareBlastVfx : MonoBehaviour
    {
        // Sorting orders on the Default layer. The darkness covers the whole
        // world; everything the blast wants seen sits above it.
        public const int DarknessOrder = 1000;
        public const int CinematicPlayerOrder = 1030;

        private const int Sigil = 0;
        private const int Vortex = 1;
        private const int Core = 2;
        private const int Beams = 3;
        private const int Shockwave = 4;
        private const int Haze = 5;
        private const int Aura = 6;
        private const int Shard = 7;
        private const int Fill = 8;

        private const int MoteCount = 16;
        private const int ShardCount = 26;

        // The beams run past the 34 units their shape is measured in, so their
        // quad is this much bigger. Any smaller and its square edge shows when
        // the blast is off-centre on screen.
        private const float BeamRoom = 1.25f;

        // Width of the main shockwave's quad, and how far out its ring is once
        // fully grown, as a share of half that width (see the shader).
        private const float ShockwaveSize = 32f;
        private const float ShockwaveReach = 0.92f;

        /// <summary>World radius the blast's outermost ring grows to.</summary>
        public const float BlastRadius = ShockwaveSize * 0.5f * ShockwaveReach;

        [SerializeField] private Material effectMaterial;

        private static readonly int LayerId = Shader.PropertyToID("_Layer");
        private static readonly int AlphaId = Shader.PropertyToID("_Alpha");
        private static readonly int ProgressId = Shader.PropertyToID("_Progress");
        private static readonly int FxTimeId = Shader.PropertyToID("_FxTime");
        private static readonly int SeedId = Shader.PropertyToID("_Seed");
        private static readonly int FlowId = Shader.PropertyToID("_Flow");
        private static readonly int TintId = Shader.PropertyToID("_Tint");
        private static readonly int QuadSizeId = Shader.PropertyToID("_QuadSize");

        private class Quad
        {
            public Transform transform;
            public MeshRenderer renderer;
            public int layer;
            public float seed;
        }

        private struct Debris
        {
            public Vector2 velocity;
            public float size;
            public float spin;
            public float angle;
        }

        private Transform root;
        private Mesh mesh;
        private MaterialPropertyBlock block;

        private Quad darkness, flash;
        private Quad chargeVortex, chargeSigil, chargeSigilInner, chargeCore, chargeGlint;
        private Quad beams, shockwave, secondWave, burstSigil, burstHaze, burstRibbons, burstCore;
        private Quad transformVortex, aura, halo, transformCore;
        private Quad[] motes;
        private Quad[] shards;
        private Debris[] debris;

        private float formAlpha;
        private bool formActive;
        private bool formAboveBlast;

        private void Awake()
        {
            if (effectMaterial == null)
            {
                Debug.LogWarning("FlareBlastVfx: no effect material assigned; Flare Blast visuals disabled.", this);
                return;
            }

            block = new MaterialPropertyBlock();
            mesh = BuildQuad();
            // Its own unparented root, so the player's scale effects and flips
            // never distort the effects.
            root = new GameObject("FlareBlastVfx").transform;

            darkness = Create("Darkness", Fill, DarknessOrder);
            burstHaze = Create("Haze", Haze, 1008);
            shockwave = Create("Shockwave", Shockwave, 1010);
            secondWave = Create("ShockwaveEcho", Shockwave, 1011);
            beams = Create("Beams", Beams, 1012);
            burstRibbons = Create("Ribbons", Vortex, 1014);
            burstSigil = Create("BurstSigil", Sigil, 1016);
            flash = Create("Flash", Fill, 1018);
            burstCore = Create("BurstCore", Core, 1020);
            chargeVortex = Create("ChargeVortex", Vortex, 1022);
            chargeSigil = Create("ChargeSigil", Sigil, 1024);
            chargeSigilInner = Create("ChargeSigilInner", Sigil, 1025);
            chargeCore = Create("ChargeCore", Core, CinematicPlayerOrder + 5);
            chargeGlint = Create("EyeGlint", Core, CinematicPlayerOrder + 6);

            motes = new Quad[MoteCount];
            for (int i = 0; i < MoteCount; i++)
            {
                motes[i] = Create("Mote", Core, CinematicPlayerOrder + 3);
            }

            shards = new Quad[ShardCount];
            debris = new Debris[ShardCount];
            for (int i = 0; i < ShardCount; i++)
            {
                // Above the burst's light, so they read as dark silhouettes.
                shards[i] = Create("Shard", Shard, 1021);
            }

            // Drawn behind the player at normal sorting: the transition and
            // the form happen after the darkness has lifted.
            halo = Create("FormHalo", Sigil, -2);
            transformVortex = Create("TransformVortex", Vortex, -1);
            aura = Create("FormAura", Aura, 0);
            transformCore = Create("TransformFlare", Core, 40);
        }

        private void OnDestroy()
        {
            if (root != null)
            {
                Destroy(root.gameObject);
            }
            if (mesh != null)
            {
                Destroy(mesh);
            }
        }

        private void LateUpdate()
        {
            if (root == null)
            {
                return;
            }

            // The form's halo and aura stay on the player and fade in and out.
            formAlpha = Mathf.MoveTowards(formAlpha, formActive ? 1f : 0f, Time.unscaledDeltaTime / 0.3f);
            if (formAlpha > 0f)
            {
                DrawForm(formAlpha, formAlpha);
            }
            else if (!transitioning)
            {
                Hide(halo);
                Hide(aura);
            }
        }

        // ---- Darkness -------------------------------------------------------

        /// <summary>Dims everything behind the blast's own effects. 0 hides it.</summary>
        public void SetDarkness(float alpha, Vector3 cameraPosition)
        {
            if (root == null) return;
            Draw(darkness, new Vector2(cameraPosition.x, cameraPosition.y), new Vector2(80f, 50f), alpha, 1f, tint: Color.black);
        }

        // ---- Inner charge (design sheet 1-4) --------------------------------

        /// <summary><paramref name="u"/> runs 0..1 over the whole charge.</summary>
        public void DrawCharge(float u, float time, Vector2 player)
        {
            if (root == null) return;

            // The sheet's beats, as fractions of its 0.75 s charge.
            float draw = Ramp(u, 0.10f / 0.75f, 0.35f / 0.75f);
            float converge = Ramp(u, 0.35f / 0.75f, 0.60f / 0.75f);
            float peak = Ramp(u, 0.60f / 0.75f, 1f);
            Vector2 chest = player + new Vector2(0f, 0.05f);

            // Dark tendrils drawn inward, tightening as the energy compresses.
            Draw(chargeVortex, player, Vector2.one * Mathf.Lerp(8.5f, 4.2f, u), draw * (1f - peak * 0.35f),
                Mathf.Lerp(0.4f, 1f, converge), time: time, flow: 3.2f, tint: new Color(0.9f, 0.04f, 0f, 0f));

            // The sigil draws itself, then clamps down at the peak.
            float ringSize = Mathf.Lerp(4.6f, 3.7f, converge) - peak * 0.7f;
            Draw(chargeSigil, player, Vector2.one * ringSize, Mathf.Max(converge * 0.95f, peak),
                Mathf.Clamp01(converge * 1.25f), time: time, seed: time * 0.06f);
            Draw(chargeSigilInner, player, Vector2.one * (ringSize * 0.62f), peak, peak, time: time, seed: -time * 0.1f);

            float coreSize = 0.6f + converge * 1.2f + peak * 1.8f;
            Draw(chargeCore, chest, Vector2.one * coreSize, Ramp(u, 0.3f, 0.6f) * (0.75f + peak * 0.5f),
                peak, time: time);

            // Eye glint from the sheet's close-up.
            Draw(chargeGlint, player + new Vector2(0.12f, 0.24f), new Vector2(1.7f, 0.32f) * (0.5f + converge * 0.5f),
                converge, 1f, time: time);

            // Gold motes spiralling in.
            for (int i = 0; i < MoteCount; i++)
            {
                float phase = Mathf.Repeat(u * 2.6f + i * 0.618f, 1f);
                float angle = i * 2.39996f + phase * 2.4f;
                float radius = Mathf.Lerp(3.4f + (i % 3) * 0.5f, 0.15f, phase * phase);
                Vector2 at = chest + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
                Draw(motes[i], at, Vector2.one * 0.34f, draw * Mathf.Sin(phase * Mathf.PI), 0.6f, time: time);
            }
        }

        public void HideCharge()
        {
            if (root == null) return;
            Hide(chargeVortex);
            Hide(chargeSigil);
            Hide(chargeSigilInner);
            Hide(chargeCore);
            Hide(chargeGlint);
            foreach (var mote in motes)
            {
                Hide(mote);
            }
        }

        // ---- Outer blast (design sheet 5-8) ---------------------------------

        /// <summary>Throws fresh debris out from the blast.</summary>
        public void LaunchDebris(Vector2 origin)
        {
            if (root == null) return;
            for (int i = 0; i < ShardCount; i++)
            {
                float angle = (i + Random.value * 0.8f) / ShardCount * Mathf.PI * 2f;
                Vector2 dir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                debris[i] = new Debris
                {
                    velocity = dir * Random.Range(7f, 17f),
                    size = i % 4 == 0 ? Random.Range(1f, 1.7f) : Random.Range(0.35f, 0.85f),
                    spin = Random.Range(-420f, 420f),
                    angle = Random.Range(0f, 360f)
                };
                shards[i].seed = Random.value * 10f;
                shards[i].transform.position = origin + dir * 0.6f;
            }
        }

        /// <summary><paramref name="t"/> is seconds since release (0..1).</summary>
        public void DrawBlast(float t, float dt, float time, Vector2 origin)
        {
            if (root == null) return;

            float fade = 1f - Ramp(t, 0.60f, 1f);
            float expand = EaseOut(Ramp(t, 0f, 0.25f));
            float burst = EaseOut(Ramp(t, 0.08f, 0.75f));

            // 5: release flash, a near-white screen behind the silhouette.
            float white = 0.85f * (1f - Ramp(t, 0.08f, 0.18f));
            Draw(flash, origin, new Vector2(90f, 60f), white, 1f, tint: new Color(1f, 0.95f, 0.8f));
            Draw(burstCore, origin, Vector2.one * Mathf.Lerp(4f, 8f, expand), fade * (1f - Ramp(t, 0.1f, 0.6f) * 0.45f),
                1f, time: time);

            // 6-7: beams reach the screen edges, then thin out.
            Draw(beams, origin, Vector2.one * (34f * BeamRoom), 1f - Ramp(t, 0.45f, 0.95f), expand, time: time, seed: 0.37f,
                quadSize: new Vector2(BeamRoom, BeamRoom));

            Draw(shockwave, origin, Vector2.one * ShockwaveSize, 1f - Ramp(t, 0.55f, 0.9f), EaseOut(Ramp(t, 0.04f, 0.65f)), time: time);
            Draw(secondWave, origin, Vector2.one * 24f, Ramp(t, 0.2f, 0.25f) * fade, EaseOut(Ramp(t, 0.2f, 0.9f)),
                time: time, seed: 5f);

            Draw(burstSigil, origin, Vector2.one * Mathf.Lerp(3f, 12f, burst),
                Ramp(t, 0.08f, 0.2f) * (1f - Ramp(t, 0.45f, 0.8f)), 1f, time: time, seed: t * 0.08f);

            // Dark-gold ribbons flung outward: mostly shadow, thinly gilded.
            Draw(burstRibbons, origin, Vector2.one * Mathf.Lerp(7f, 24f, burst), Ramp(t, 0.08f, 0.2f) * fade,
                1f, time: time, flow: -2.6f, tint: new Color(0.3f, 0.13f, 0f, 0f));

            // 8: lingering smoke and afterglow.
            Draw(burstHaze, origin, Vector2.one * Mathf.Lerp(10f, 26f, EaseOut(t)),
                Ramp(t, 0.2f, 0.45f) * (1f - Ramp(t, 0.75f, 1f)), burst, time: time, seed: 2f);

            for (int i = 0; i < ShardCount; i++)
            {
                Debris d = debris[i];
                d.velocity *= Mathf.Exp(-2.2f * dt);
                d.velocity.y -= 6f * dt;
                d.angle += d.spin * dt;
                debris[i] = d;

                Vector2 at = (Vector2)shards[i].transform.position + d.velocity * dt;
                // Which way the blast is, in the shard's own rotated frame.
                Vector2 toBlast = Quaternion.Euler(0f, 0f, -d.angle) * (origin - at).normalized;
                Draw(shards[i], at, Vector2.one * d.size, Ramp(t, 0.04f, 0.1f) * (1f - Ramp(t, 0.7f, 1f)), 1f, time: time,
                    tint: new Color(toBlast.x, toBlast.y, 0f, 0f), rotation: d.angle);
            }
        }

        public void HideBlast()
        {
            if (root == null) return;
            Hide(flash);
            Hide(burstCore);
            Hide(beams);
            Hide(shockwave);
            Hide(secondWave);
            Hide(burstSigil);
            Hide(burstRibbons);
            Hide(burstHaze);
            foreach (var shardQuad in shards)
            {
                Hide(shardQuad);
            }
        }

        // ---- Form transition and form (design sheet 9-11) -------------------

        private bool transitioning;

        /// <summary><paramref name="u"/> runs 0..1 from transition start to the form being active.</summary>
        public void DrawTransition(float u, float time, Vector2 player)
        {
            if (root == null) return;
            transitioning = true;

            // Tendrils wrap inward around the player, flames rise, then the
            // halo snaps into place with a flare.
            Draw(transformVortex, player, Vector2.one * Mathf.Lerp(5.5f, 2.6f, u), Mathf.Sin(u * Mathf.PI), 1f,
                time: time, flow: 3.6f, seed: 3f, tint: new Color(0.9f, 0.08f, 0f, 0f));
            float rise = Ramp(u, 0.1f, 0.8f);
            float ring = Ramp(u, 0.6f, 1f);
            DrawAura(rise, rise, time, player);
            DrawHalo(ring, ring, time, player, 1f + (1f - ring) * 0.8f);
            float spark = Ramp(u, 0.75f, 0.9f) * (1f - Ramp(u, 0.9f, 1f) * 0.6f);
            Draw(transformCore, player + new Vector2(0f, 0.25f), Vector2.one * 3.2f, spark, 1f, time: time);
        }

        /// <summary>
        /// Raises the transition's effects above the outer blast, so its
        /// afterglow and smoke don't bury them while the two overlap. The
        /// player must be at CinematicPlayerOrder meanwhile.
        /// </summary>
        public void SetFormAboveBlast(bool above)
        {
            if (root == null || above == formAboveBlast) return;
            formAboveBlast = above;

            // Shifted together, so they keep their places around the player.
            int shift = (above ? 1 : -1) * (CinematicPlayerOrder - 5);
            halo.renderer.sortingOrder += shift;
            transformVortex.renderer.sortingOrder += shift;
            aura.renderer.sortingOrder += shift;
            transformCore.renderer.sortingOrder += shift;
        }

        /// <summary>Turns the enhanced form's lasting aura on or off.</summary>
        public void SetFormActive(bool active)
        {
            formActive = active;
            if (active)
            {
                formAlpha = 1f;
            }
            transitioning = false;
            if (root != null)
            {
                Hide(transformVortex);
                Hide(transformCore);
            }
        }

        /// <summary>Clears everything at once, for a blast cut short.</summary>
        public void HideAll()
        {
            if (root == null) return;
            SetFormAboveBlast(false);
            transitioning = false;
            formActive = false;
            formAlpha = 0f;
            foreach (var meshRenderer in root.GetComponentsInChildren<MeshRenderer>())
            {
                meshRenderer.enabled = false;
            }
        }

        private void DrawForm(float alpha, float progress)
        {
            Vector2 player = transform.position;
            float time = Time.unscaledTime;
            DrawAura(alpha, progress, time, player);
            DrawHalo(alpha, 1f, time, player, 1f);
        }

        private void DrawAura(float alpha, float progress, float time, Vector2 player)
        {
            Vector2 size = new Vector2(2.8f, 3f);
            Draw(aura, player + new Vector2(0f, 0.45f), size, alpha, progress, time: time, quadSize: size);
        }

        private void DrawHalo(float alpha, float progress, float time, Vector2 player, float scale)
        {
            float pulse = 1f + Mathf.Sin(time * 3f) * 0.025f;
            Draw(halo, player + new Vector2(0f, 0.55f), Vector2.one * (3.3f * scale * pulse), alpha * 0.85f,
                progress, time: time, seed: time * 0.02f);
        }

        // ---- Helpers --------------------------------------------------------

        private Quad Create(string name, int layer, int sortingOrder)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var meshRenderer = go.AddComponent<MeshRenderer>();
            meshRenderer.sharedMaterial = effectMaterial;
            meshRenderer.sortingOrder = sortingOrder;
            meshRenderer.enabled = false;
            return new Quad { transform = go.transform, renderer = meshRenderer, layer = layer };
        }

        private void Draw(Quad quad, Vector2 position, Vector2 size, float alpha, float progress,
            float time = 0f, float seed = 0f, float flow = 0f, Color tint = default, float rotation = 0f,
            Vector2 quadSize = default)
        {
            quad.renderer.enabled = alpha > 0.001f;
            quad.transform.position = position;
            quad.transform.rotation = Quaternion.Euler(0f, 0f, rotation);
            quad.transform.localScale = new Vector3(size.x, size.y, 1f);

            block.Clear();
            block.SetFloat(LayerId, quad.layer);
            block.SetFloat(AlphaId, alpha);
            block.SetFloat(ProgressId, progress);
            block.SetFloat(FxTimeId, time);
            block.SetFloat(SeedId, seed + quad.seed);
            block.SetFloat(FlowId, flow);
            // Raw values: the shard layer passes a direction through here.
            block.SetVector(TintId, tint);
            block.SetVector(QuadSizeId, quadSize);
            quad.renderer.SetPropertyBlock(block);
        }

        private static void Hide(Quad quad)
        {
            quad.renderer.enabled = false;
        }

        private static float Ramp(float value, float from, float to)
        {
            return Mathf.Clamp01((value - from) / (to - from));
        }

        private static float EaseOut(float x)
        {
            x = 1f - Mathf.Clamp01(x);
            return 1f - x * x * x;
        }

        private static Mesh BuildQuad()
        {
            var quad = new Mesh { name = "FlareBlastQuad" };
            quad.vertices = new[]
            {
                new Vector3(-0.5f, -0.5f), new Vector3(0.5f, -0.5f),
                new Vector3(-0.5f, 0.5f), new Vector3(0.5f, 0.5f)
            };
            quad.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) };
            quad.triangles = new[] { 0, 2, 1, 2, 3, 1 };
            quad.RecalculateBounds();
            return quad;
        }
    }
}
