using UnityEngine;

namespace Clapper
{
    /// <summary>
    /// White spray-paint splat stuck to the floor (or wall) next to The Clapper.
    /// Purely visual and local: every client sprays its own copy from the same seed, so they match.
    /// </summary>
    internal class ClapperSpray : MonoBehaviour
    {
        private static Texture2D[] _textures;
        private static Material _baseMaterial;

        private Material _material;
        private float _age;
        private float _life;

        /// <summary>Spray a splat on the surface under / beside <paramref name="origin"/>.</summary>
        internal static void SprayAt(Vector3 origin, int seed, float lifetime)
        {
            var rng = new System.Random(seed);

            // Mostly the floor it is standing over; sometimes a nearby wall.
            if (!FindSurface(origin, rng, out RaycastHit hit))
                return;

            EnsureAssets();

            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = "ClapperSpray";
            Object.Destroy(go.GetComponent<Collider>());

            float size = 1.4f + (float)rng.NextDouble() * 1.2f;
            go.transform.position = hit.point + hit.normal * 0.015f;
            // Quad faces -Z, so look away from the surface to face out of it.
            go.transform.rotation = Quaternion.LookRotation(-hit.normal) * Quaternion.Euler(0f, 0f, (float)rng.NextDouble() * 360f);
            go.transform.localScale = new Vector3(size, size, 1f);

            var r = go.GetComponent<MeshRenderer>();
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;

            var spray = go.AddComponent<ClapperSpray>();
            spray._material = new Material(_baseMaterial) { mainTexture = _textures[rng.Next(_textures.Length)] };
            r.sharedMaterial = spray._material;
            spray._life = Mathf.Max(0.5f, lifetime);
        }

        private void Update()
        {
            _age += Time.deltaTime;
            float a = 1f;
            if (_age < 0.25f)
                a = _age / 0.25f;                       // quick hiss on
            else if (_age > _life - 1f)
                a = Mathf.Clamp01(_life - _age);        // fade out over the last second
            _material.color = new Color(1f, 1f, 1f, 0.92f * a);

            if (_age >= _life)
                Destroy(gameObject);
        }

        private void OnDestroy()
        {
            if (_material != null)
                Destroy(_material);
        }

        // ------------------------------------------------------------------
        private static bool FindSurface(Vector3 origin, System.Random rng, out RaycastHit best)
        {
            Vector3 start = origin + Vector3.up * 0.5f;

            if (rng.NextDouble() < 0.35)
            {
                float ang = (float)rng.NextDouble() * Mathf.PI * 2f;
                Vector3 dir = new Vector3(Mathf.Cos(ang), -0.15f, Mathf.Sin(ang)).normalized;
                if (Cast(start, dir, 4f, out best))
                    return true;
            }

            Vector3 jitter = new Vector3((float)rng.NextDouble() - 0.5f, 0f, (float)rng.NextDouble() - 0.5f) * 1.5f;
            return Cast(start + jitter, Vector3.down, 12f, out best);
        }

        private static bool Cast(Vector3 from, Vector3 dir, float dist, out RaycastHit best)
        {
            best = default;
            float bestDist = float.MaxValue;
            bool found = false;
            foreach (RaycastHit h in Physics.RaycastAll(from, dir, dist, ~0, QueryTriggerInteraction.Ignore))
            {
                if (h.distance >= bestDist || h.collider == null)
                    continue;
                // Skip players, enemies and loose physics props: only level geometry.
                if (h.collider.GetComponentInParent<PlayerAvatar>() != null
                    || h.collider.GetComponentInParent<EnemyParent>() != null
                    || h.collider.attachedRigidbody != null)
                    continue;
                best = h;
                bestDist = h.distance;
                found = true;
            }
            return found;
        }

        private static void EnsureAssets()
        {
            if (_baseMaterial == null)
            {
                Shader shader = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Transparent") ?? Shader.Find("Standard");
                _baseMaterial = new Material(shader) { renderQueue = 3000 };
            }

            if (_textures == null)
            {
                _textures = new Texture2D[4];
                for (int i = 0; i < _textures.Length; i++)
                    _textures[i] = MakeSplat(9001 + i * 31);
            }
        }

        /// <summary>Procedural spray-paint splat: fuzzy core, lumpy edge, overspray speckles and a couple of drips.</summary>
        private static Texture2D MakeSplat(int seed)
        {
            const int N = 128;
            var rng = new System.Random(seed);
            var a = new float[N * N];

            // Lumpy radius around the centre.
            var lumps = new float[6];
            var phases = new float[6];
            for (int i = 0; i < lumps.Length; i++)
            {
                lumps[i] = (float)rng.NextDouble() * 0.06f;
                phases[i] = (float)rng.NextDouble() * Mathf.PI * 2f;
            }

            for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float u = (x + 0.5f) / N * 2f - 1f;
                float v = (y + 0.5f) / N * 2f - 1f;
                float r = Mathf.Sqrt(u * u + v * v);
                float th = Mathf.Atan2(v, u);
                float edge = 0.42f;
                for (int i = 0; i < lumps.Length; i++)
                    edge += lumps[i] * Mathf.Sin(th * (i + 2) + phases[i]);
                // Soft spray falloff past the edge.
                a[y * N + x] = Mathf.Clamp01(1f - (r - edge) / 0.12f);
            }

            // Overspray speckles.
            for (int s = 0; s < 220; s++)
            {
                float ang = (float)rng.NextDouble() * Mathf.PI * 2f;
                float dist = 0.4f + (float)rng.NextDouble() * 0.55f;
                float rad = 0.6f + (float)rng.NextDouble() * 2.2f;
                Dot(a, N, N * 0.5f + Mathf.Cos(ang) * dist * N * 0.5f, N * 0.5f + Mathf.Sin(ang) * dist * N * 0.5f, rad);
            }

            // A couple of drips running out of the blob.
            int drips = 2 + rng.Next(3);
            for (int d = 0; d < drips; d++)
            {
                float x = N * (0.35f + (float)rng.NextDouble() * 0.3f);
                float len = N * (0.2f + (float)rng.NextDouble() * 0.25f);
                for (float t = 0; t < len; t += 1f)
                    Dot(a, N, x, N * 0.5f - N * 0.25f - t, 2.2f - 1.2f * (t / len));
            }

            var tex = new Texture2D(N, N, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[N * N];
            for (int i = 0; i < px.Length; i++)
                px[i] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(a[i]) * 255f));
            tex.SetPixels32(px);
            tex.Apply(true, true);
            return tex;
        }

        private static void Dot(float[] a, int n, float cx, float cy, float rad)
        {
            int x0 = Mathf.Max(0, (int)(cx - rad - 1)), x1 = Mathf.Min(n - 1, (int)(cx + rad + 1));
            int y0 = Mathf.Max(0, (int)(cy - rad - 1)), y1 = Mathf.Min(n - 1, (int)(cy + rad + 1));
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                float d = Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                float v = Mathf.Clamp01(rad - d + 0.5f);
                a[y * n + x] = Mathf.Max(a[y * n + x], v);
            }
        }
    }
}
