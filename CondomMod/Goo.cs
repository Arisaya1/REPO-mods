using System.Collections.Generic;
using UnityEngine;

namespace CondomMod
{
    /// <summary>
    /// The white goo left behind when a condom pops.
    /// Every client builds the same puddle from the host's seed: a big irregular splat on the
    /// floor, smaller blobs and droplets around it, and splats on nearby walls. The floor blobs
    /// are also the slow zones: the local player is slowed on their own client, enemies on the host.
    /// </summary>
    internal static class Goo
    {
        private struct Zone
        {
            public Vector3 Center;
            public float Radius;
        }

        private sealed class Puddle
        {
            public GameObject Root;
            public readonly List<Zone> Zones = new List<Zone>();
            public float Born;
            public bool Drying;
            public Vector3 Min, Max; // quick bounds test
        }

        private static readonly List<Puddle> Puddles = new List<Puddle>();
        private static LevelGenerator _level;
        private static Material _material;
        private static Material _particleMaterial;
        private static Texture2D _dropTexture;

        // ------------------------------------------------------------------
        // Building the puddle
        // ------------------------------------------------------------------
        internal static void Spawn(Vector3 at, Vector3 burstCenter, int seed, float scale)
        {
            CheckLevel();
            var rng = new System.Random(seed);
            float R = CondomPlugin.GooRadius.Value * scale;

            var puddle = new Puddle { Born = Time.time };
            puddle.Root = new GameObject("CondomGoo");
            Object.DontDestroyOnLoad(puddle.Root); // cleaned up by CheckLevel instead
            puddle.Root.transform.position = at;

            float floorY = FloorHeight(at + Vector3.up * 1.2f, 4f, out bool _) ?? at.y;
            Vector3 floorAt = new Vector3(at.x, floorY, at.z);
            int order = 0;

            // Main splat, plus overlapping lobes so it reads as one spray rather than a circle.
            AddFloorBlob(puddle, rng, floorAt, R * 0.72f, 1f, 0f, order++, true);
            int lobes = 6 + rng.Next(4);
            for (int i = 0; i < lobes; i++)
            {
                float a = (float)(rng.NextDouble() * Mathf.PI * 2f);
                float d = R * Range(rng, 0.35f, 0.75f);
                AddFloorBlob(puddle, rng, floorAt + new Vector3(Mathf.Cos(a) * d, 0f, Mathf.Sin(a) * d), R * Range(rng, 0.22f, 0.42f), 1f, 0f, order++, true);
            }

            // Streaks shooting outwards.
            int streaks = 7 + rng.Next(5);
            for (int i = 0; i < streaks; i++)
            {
                float a = (float)(rng.NextDouble() * Mathf.PI * 2f);
                float d = R * Range(rng, 0.7f, 1.05f);
                float len = R * Range(rng, 0.25f, 0.5f);
                AddFloorBlob(puddle, rng, floorAt + new Vector3(Mathf.Cos(a) * d, 0f, Mathf.Sin(a) * d), Range(rng, 0.1f, 0.2f) * scale,
                    len / (Range(rng, 0.1f, 0.2f) * scale), a, order++, false);
            }

            // Droplets further out.
            int drops = 18 + rng.Next(14);
            for (int i = 0; i < drops; i++)
            {
                float a = (float)(rng.NextDouble() * Mathf.PI * 2f);
                float d = R * Range(rng, 0.8f, 1.6f);
                float r = Range(rng, 0.05f, 0.22f) * scale;
                AddFloorBlob(puddle, rng, floorAt + new Vector3(Mathf.Cos(a) * d, 0f, Mathf.Sin(a) * d), r, 1f, 0f, order++, r > 0.15f);
            }

            // Splats on walls around it.
            Vector3 wallFrom = floorAt + Vector3.up * 1f * Mathf.Max(1f, scale);
            int dirs = 14;
            for (int i = 0; i < dirs; i++)
            {
                float a = (i + (float)rng.NextDouble() * 0.6f) / dirs * Mathf.PI * 2f;
                Vector3 dir = new Vector3(Mathf.Cos(a), Range(rng, -0.25f, 0.45f), Mathf.Sin(a)).normalized;
                if (!StaticRaycast(wallFrom, dir, R * 1.4f, out RaycastHit hit) || Mathf.Abs(hit.normal.y) > 0.5f)
                    continue;
                AddWallBlob(puddle, rng, hit, Range(rng, 0.18f, 0.45f) * scale, order++);
            }

            ComputeBounds(puddle);
            Puddles.Add(puddle);
            SprayParticles(burstCenter, rng, scale);
        }

        private static void AddFloorBlob(Puddle puddle, System.Random rng, Vector3 approx, float radius, float stretch, float angle, int order, bool slows)
        {
            float? y = FloorHeight(new Vector3(approx.x, approx.y + 1.5f, approx.z), 3.5f, out bool _, out Vector3 normal);
            if (y == null)
                return; // nothing under it (pit / ledge)
            Vector3 p = new Vector3(approx.x, y.Value, approx.z);

            var go = new GameObject("GooBlob");
            go.transform.SetParent(puddle.Root.transform, true);
            Quaternion tilt = Quaternion.FromToRotation(Vector3.up, normal.y > 0.6f ? normal : Vector3.up);
            go.transform.position = p + normal * (0.012f + 0.0007f * (order % 20));
            go.transform.rotation = tilt * Quaternion.Euler(0f, -angle * Mathf.Rad2Deg, 0f);
            go.transform.localScale = new Vector3(stretch, 1f, 1f);
            AddMesh(go, BlobMesh(rng, radius, stretch > 1.5f ? 0.05f : 0.16f));

            if (slows)
                puddle.Zones.Add(new Zone { Center = p, Radius = radius * Mathf.Max(1f, stretch) * 0.95f });
        }

        private static void AddWallBlob(Puddle puddle, System.Random rng, RaycastHit hit, float radius, int order)
        {
            var go = new GameObject("GooWall");
            go.transform.SetParent(puddle.Root.transform, true);
            go.transform.position = hit.point + hit.normal * (0.012f + 0.0007f * (order % 20));
            // Blob mesh lies in XZ with +Y up: point +Y along the wall normal.
            go.transform.rotation = Quaternion.LookRotation(Vector3.up, hit.normal) * Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f);
            AddMesh(go, BlobMesh(rng, radius, 0.2f));

            // A drip running down from it.
            var drip = new GameObject("GooDrip");
            drip.transform.SetParent(puddle.Root.transform, true);
            float len = radius * Range(rng, 1.2f, 2.6f);
            drip.transform.position = hit.point + hit.normal * (0.014f + 0.0007f * (order % 20)) + Vector3.down * len * 0.6f;
            drip.transform.rotation = Quaternion.LookRotation(Vector3.up, hit.normal);
            drip.transform.localScale = new Vector3(0.22f, 1f, 1f);
            AddMesh(drip, BlobMesh(rng, len * 0.5f, 0.05f));
        }

        private static void AddMesh(GameObject go, Mesh mesh)
        {
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = GooMaterial();
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = true;
        }

        /// <summary>Flat irregular blob in the XZ plane, facing up.</summary>
        private static Mesh BlobMesh(System.Random rng, float radius, float wobble)
        {
            const int N = 32;
            var verts = new Vector3[N + 1];
            var normals = new Vector3[N + 1];
            var uvs = new Vector2[N + 1];
            var tris = new int[N * 3];

            float p1 = (float)rng.NextDouble() * 6.28f, p2 = (float)rng.NextDouble() * 6.28f, p3 = (float)rng.NextDouble() * 6.28f;
            int k1 = 2 + rng.Next(3), k2 = 4 + rng.Next(4), k3 = 9 + rng.Next(5);
            verts[0] = Vector3.zero;
            normals[0] = Vector3.up;
            uvs[0] = new Vector2(0.5f, 0.5f);
            for (int i = 0; i < N; i++)
            {
                float a = i / (float)N * Mathf.PI * 2f;
                float r = radius * (1f + wobble * (Mathf.Sin(a * k1 + p1) * 0.6f + Mathf.Sin(a * k2 + p2) * 0.35f + Mathf.Sin(a * k3 + p3) * 0.2f));
                verts[i + 1] = new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
                normals[i + 1] = Vector3.up;
                uvs[i + 1] = new Vector2(0.5f + Mathf.Cos(a) * 0.5f, 0.5f + Mathf.Sin(a) * 0.5f);
                // clockwise seen from above
                tris[i * 3] = 0;
                tris[i * 3 + 1] = 1 + (i + 1) % N;
                tris[i * 3 + 2] = 1 + i;
            }

            var mesh = new Mesh { name = "GooBlob" };
            mesh.vertices = verts;
            mesh.normals = normals;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Material GooMaterial()
        {
            if (_material != null)
                return _material;
            Shader shader = Shader.Find("Standard") ?? Shader.Find("Legacy Shaders/Diffuse");
            _material = new Material(shader) { name = "CondomGoo", color = new Color(0.96f, 0.96f, 0.93f) };
            if (_material.HasProperty("_Glossiness")) _material.SetFloat("_Glossiness", 0.93f);
            if (_material.HasProperty("_Metallic")) _material.SetFloat("_Metallic", 0f);
            if (_material.HasProperty("_EmissionColor"))
            {
                _material.EnableKeyword("_EMISSION");
                _material.SetColor("_EmissionColor", new Color(0.13f, 0.13f, 0.12f));
            }
            return _material;
        }

        // ------------------------------------------------------------------
        // Spray particles
        // ------------------------------------------------------------------
        private static void SprayParticles(Vector3 center, System.Random rng, float scale)
        {
            try
            {
                var go = new GameObject("CondomGooSpray");
                go.transform.position = center;
                var ps = go.AddComponent<ParticleSystem>();
                ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

                var main = ps.main;
                main.duration = 1f;
                main.loop = false;
                main.playOnAwake = false;
                main.startLifetime = new ParticleSystem.MinMaxCurve(0.8f, 1.6f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(3f * scale, 9f * scale);
                main.startSize = new ParticleSystem.MinMaxCurve(0.05f * scale, 0.17f * scale);
                main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 1f, 0.97f), new Color(0.93f, 0.93f, 0.9f));
                main.gravityModifier = 1.7f;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.maxParticles = 400;

                var emission = ps.emission;
                emission.enabled = false;

                var shape = ps.shape;
                shape.enabled = true;
                shape.shapeType = ParticleSystemShapeType.Sphere;
                shape.radius = 0.35f * scale;

                var collision = ps.collision;
                collision.enabled = true;
                collision.type = ParticleSystemCollisionType.World;
                collision.dampen = 1f;
                collision.bounce = 0f;
                collision.lifetimeLoss = 1f;

                var renderer = go.GetComponent<ParticleSystemRenderer>();
                renderer.material = ParticleMaterial();
                renderer.renderMode = ParticleSystemRenderMode.Billboard;

                ps.Emit(220);

                // A few bits of pink rubber.
                var pink = new ParticleSystem.EmitParams
                {
                    startColor = new Color(0.95f, 0.6f, 0.82f),
                    applyShapeToPosition = true
                };
                for (int i = 0; i < 18; i++)
                {
                    pink.startSize = Range(rng, 0.08f, 0.2f) * scale;
                    pink.velocity = Random.onUnitSphere * Range(rng, 3f, 7f) * scale + Vector3.up * 2f;
                    pink.startLifetime = Range(rng, 1f, 1.8f);
                    ps.Emit(pink, 1);
                }

                Object.Destroy(go, 4f);
            }
            catch (System.Exception e)
            {
                CondomPlugin.Log.LogWarning("Goo spray particles failed: " + e.Message);
            }
        }

        private static Material ParticleMaterial()
        {
            if (_particleMaterial != null)
                return _particleMaterial;
            Shader shader = null;
            foreach (string name in new[] { "Particles/Standard Unlit", "Legacy Shaders/Particles/Alpha Blended", "Sprites/Default" })
            {
                shader = Shader.Find(name);
                if (shader != null && shader.isSupported)
                    break;
            }
            _particleMaterial = new Material(shader) { name = "CondomGooDrop", mainTexture = DropTexture() };
            if (_particleMaterial.HasProperty("_Mode")) _particleMaterial.SetFloat("_Mode", 2f);
            return _particleMaterial;
        }

        private static Texture2D DropTexture()
        {
            if (_dropTexture != null)
                return _dropTexture;
            const int S = 64;
            _dropTexture = new Texture2D(S, S, TextureFormat.RGBA32, false) { name = "goo_drop", wrapMode = TextureWrapMode.Clamp };
            var px = new Color[S * S];
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    float d = new Vector2(x - S / 2f + 0.5f, y - S / 2f + 0.5f).magnitude / (S / 2f);
                    float a = Mathf.Clamp01((1f - d) * 4f);
                    px[y * S + x] = new Color(1f, 1f, 1f, a);
                }
            _dropTexture.SetPixels(px);
            _dropTexture.Apply();
            return _dropTexture;
        }

        // ------------------------------------------------------------------
        // Slowing
        // ------------------------------------------------------------------
        internal static bool Any { get { return Puddles.Count > 0; } }

        /// <summary>Is this point (feet height) standing in goo?</summary>
        internal static bool Contains(Vector3 p)
        {
            for (int i = 0; i < Puddles.Count; i++)
            {
                Puddle pd = Puddles[i];
                if (pd.Drying || pd.Root == null)
                    continue;
                if (p.x < pd.Min.x || p.x > pd.Max.x || p.z < pd.Min.z || p.z > pd.Max.z || p.y < pd.Min.y - 0.6f || p.y > pd.Max.y + 1.2f)
                    continue;
                for (int j = 0; j < pd.Zones.Count; j++)
                {
                    Zone z = pd.Zones[j];
                    float dy = p.y - z.Center.y;
                    if (dy < -0.6f || dy > 1.2f)
                        continue;
                    float dx = p.x - z.Center.x, dz = p.z - z.Center.z;
                    if (dx * dx + dz * dz <= z.Radius * z.Radius)
                        return true;
                }
            }
            return false;
        }

        internal static bool SlowsAgent(EnemyNavMeshAgent agent)
        {
            if (Puddles.Count == 0 || agent == null)
                return false;
            return Contains(agent.transform.position);
        }

        private static bool _playerInGoo;
        private static float _nextSquelch;

        /// <summary>Every client, every frame: slow the local player while in goo, and keep the puddle list tidy.</summary>
        internal static void UpdateLocalPlayer()
        {
            CheckLevel();
            UpdateDrying();
            if (Puddles.Count == 0)
            {
                _playerInGoo = false;
                return;
            }

            PlayerController pc = PlayerController.instance;
            PlayerAvatar me = PlayerAvatar.instance;
            if (pc == null || me == null || me.isDisabled)
                return;

            Vector3 feet = pc.transform.position;
            if (pc.col != null)
            {
                Bounds b = pc.col.bounds;
                feet = new Vector3(b.center.x, b.min.y, b.center.z);
            }

            bool inGoo = Contains(feet);
            if (inGoo)
            {
                float mult = CondomPlugin.GooSlow.Value;
                pc.OverrideSpeed(mult, 0.2f, mult);

                float speed = new Vector2(pc.Velocity.x, pc.Velocity.z).magnitude;
                if ((!_playerInGoo || speed > 0.8f) && Time.time >= _nextSquelch)
                {
                    _nextSquelch = Time.time + 0.5f;
                    ModAudio.Play(CondomPlugin.Pick(CondomPlugin.Squelches, Random.Range(0, 10)), null, feet,
                        CondomPlugin.SoundVolume.Value * 0.7f, 12f, Random.Range(0.85f, 1.15f));
                }
            }
            _playerInGoo = inGoo;
        }

        private static void UpdateDrying()
        {
            float life = CondomPlugin.GooLifetime.Value;
            for (int i = Puddles.Count - 1; i >= 0; i--)
            {
                Puddle p = Puddles[i];
                if (p.Root == null)
                {
                    Puddles.RemoveAt(i);
                    continue;
                }
                if (life <= 0f)
                    continue;
                float age = Time.time - p.Born;
                if (age < life)
                    continue;
                p.Drying = true;
                float t = Mathf.Clamp01((age - life) / 4f);
                foreach (Transform c in p.Root.transform)
                {
                    Vector3 s = c.localScale;
                    c.localScale = new Vector3(s.x, s.y, s.z) * Mathf.Max(0.001f, 1f - t * Time.deltaTime * 4f);
                }
                if (t >= 1f)
                {
                    Object.Destroy(p.Root);
                    Puddles.RemoveAt(i);
                }
            }
        }

        /// <summary>New level (or back to the menu): throw the old goo away.</summary>
        private static void CheckLevel()
        {
            LevelGenerator level = LevelGenerator.Instance;
            if (level == _level)
                return;
            _level = level;
            foreach (Puddle p in Puddles)
                if (p.Root != null)
                    Object.Destroy(p.Root);
            Puddles.Clear();
        }

        private static void ComputeBounds(Puddle p)
        {
            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            foreach (Zone z in p.Zones)
            {
                min = Vector3.Min(min, z.Center - new Vector3(z.Radius, 0f, z.Radius));
                max = Vector3.Max(max, z.Center + new Vector3(z.Radius, 0f, z.Radius));
            }
            p.Min = min;
            p.Max = max;
        }

        // ------------------------------------------------------------------
        // Raycasts against the level only (not players, enemies or loose props)
        // ------------------------------------------------------------------
        private static float? FloorHeight(Vector3 from, float dist, out bool found)
        {
            return FloorHeight(from, dist, out found, out Vector3 _);
        }

        private static float? FloorHeight(Vector3 from, float dist, out bool found, out Vector3 normal)
        {
            normal = Vector3.up;
            found = StaticRaycast(from, Vector3.down, dist, out RaycastHit hit);
            if (!found)
                return null;
            normal = hit.normal;
            return hit.point.y;
        }

        private static readonly RaycastHit[] Hits = new RaycastHit[32];

        private static bool StaticRaycast(Vector3 from, Vector3 dir, float dist, out RaycastHit best)
        {
            best = default;
            int n = Physics.RaycastNonAlloc(from, dir, Hits, dist, ~0, QueryTriggerInteraction.Ignore);
            float bestDist = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                RaycastHit h = Hits[i];
                if (h.collider == null || h.rigidbody != null || h.distance >= bestDist)
                    continue;
                if (h.collider.GetComponentInParent<PlayerAvatar>() != null || h.collider.GetComponentInParent<EnemyParent>() != null)
                    continue;
                best = h;
                bestDist = h.distance;
            }
            return bestDist < float.MaxValue;
        }

        private static float Range(System.Random rng, float a, float b)
        {
            return a + (float)rng.NextDouble() * (b - a);
        }

        // ------------------------------------------------------------------
        // Splatter on the screen of anyone standing close when it pops
        // ------------------------------------------------------------------
        private static float _splatStart = -100f;
        private static readonly List<Vector4> Splats = new List<Vector4>(); // x, y (0-1), size (0-1 of height), rotation
        private static Texture2D[] _splatTextures;

        internal static void TriggerScreenSplat(int seed)
        {
            if (!CondomPlugin.ScreenSplat.Value)
                return;
            var rng = new System.Random(seed ^ 0x5A5A);
            Splats.Clear();
            int n = 5 + rng.Next(4);
            for (int i = 0; i < n; i++)
                Splats.Add(new Vector4(Range(rng, 0.05f, 0.95f), Range(rng, 0.05f, 0.9f), Range(rng, 0.15f, 0.42f), Range(rng, 0f, 360f)));
            _splatStart = Time.time;
        }

        internal static void DrawScreenSplat()
        {
            float age = Time.time - _splatStart;
            const float Hold = 2f, Fade = 2.5f;
            if (age < 0f || age > Hold + Fade || Splats.Count == 0)
                return;
            if (_splatTextures == null)
                BuildSplatTextures();

            float alpha = age < Hold ? 0.92f : 0.92f * (1f - (age - Hold) / Fade);
            Color old = GUI.color;
            Matrix4x4 oldMatrix = GUI.matrix;
            GUI.color = new Color(1f, 1f, 0.97f, alpha);
            for (int i = 0; i < Splats.Count; i++)
            {
                Vector4 s = Splats[i];
                float size = s.z * Screen.height;
                // Slides down a little as it runs.
                float slide = Mathf.Min(age, Hold + Fade) * 0.02f * Screen.height * (0.5f + s.z);
                var center = new Vector2(s.x * Screen.width, s.y * Screen.height + slide);
                GUI.matrix = oldMatrix;
                GUIUtility.RotateAroundPivot(s.w, center);
                GUI.DrawTexture(new Rect(center.x - size / 2f, center.y - size / 2f, size, size), _splatTextures[i % _splatTextures.Length]);
            }
            GUI.matrix = oldMatrix;
            GUI.color = old;
        }

        private static void BuildSplatTextures()
        {
            _splatTextures = new Texture2D[3];
            for (int t = 0; t < _splatTextures.Length; t++)
            {
                var rng = new System.Random(100 + t);
                const int S = 256;
                var tex = new Texture2D(S, S, TextureFormat.RGBA32, false) { name = "goo_splat" + t, wrapMode = TextureWrapMode.Clamp };
                var px = new Color[S * S];

                // Main blob + satellite droplets, each with a wobbly edge.
                var blobs = new List<Vector4> { new Vector4(0.5f, 0.5f, 0.3f, (float)rng.NextDouble() * 6.28f) };
                int extra = 6 + rng.Next(6);
                for (int i = 0; i < extra; i++)
                {
                    float a = (float)rng.NextDouble() * 6.28f;
                    float d = Range(rng, 0.28f, 0.44f);
                    blobs.Add(new Vector4(0.5f + Mathf.Cos(a) * d, 0.5f + Mathf.Sin(a) * d, Range(rng, 0.025f, 0.07f), (float)rng.NextDouble() * 6.28f));
                }

                for (int y = 0; y < S; y++)
                    for (int x = 0; x < S; x++)
                    {
                        float u = (x + 0.5f) / S, v = (y + 0.5f) / S;
                        float a = 0f;
                        foreach (Vector4 b in blobs)
                        {
                            Vector2 d = new Vector2(u - b.x, v - b.y);
                            float ang = Mathf.Atan2(d.y, d.x);
                            float r = b.z * (1f + 0.18f * Mathf.Sin(ang * 5f + b.w) + 0.1f * Mathf.Sin(ang * 11f + b.w * 2f));
                            a = Mathf.Max(a, Mathf.Clamp01((r - d.magnitude) * 120f));
                        }
                        // glossy look: slightly brighter in the middle
                        px[y * S + x] = new Color(1f, 1f, 1f, a);
                    }
                tex.SetPixels(px);
                tex.Apply();
                _splatTextures[t] = tex;
            }
        }
    }
}
