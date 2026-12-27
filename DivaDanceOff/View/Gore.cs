using System.Collections.Generic;
using RepoModKit;
using UnityEngine;
using UnityEngine.Rendering;

namespace DivaDanceOff
{
    /// <summary>
    /// The kill: blood burst, flying drops, splats on walls / floor / ceiling with drips, a growing pool and a
    /// stand-in body. Local visuals only (call on every client). Cleared on level change.
    /// Splats are blob-shaped meshes with a generated texture, so no transparent shader is needed.
    /// </summary>
    public static class Gore
    {
        private const int MaxPieces = 700, Droplets = 90;
        private const float Reach = 7f;

        private struct Pending { internal float At; internal Vector3 Point, Normal; internal float Size; }
        private sealed class Drop { internal Transform T; internal Vector3 Vel; internal float Die; }
        private struct Growing { internal Transform T; internal Vector3 From, To; internal float Start, Time; }

        private static Transform _root;
        private static readonly Queue<GameObject> Pieces = new Queue<GameObject>();
        private static readonly List<Pending> Queued = new List<Pending>();
        private static readonly List<Drop> Drops = new List<Drop>();
        private static readonly List<Growing> Grows = new List<Growing>();

        private static Mesh[] _blobs;
        private static Mesh _drip, _pool;
        private static Material[] _blood;
        private static Material _mist, _dummy;
        private static AudioClip _splat;

        public static void Kill(Vector3 pos, Vector3 dir)
        {
            ViewDriver.Ensure();
            Prepare();
            if (_root == null) _root = new GameObject("DivaDanceOff Gore").transform;

            Vector3 floor = ViewPhysics.Floor(pos);
            Vector3 origin = floor + Vector3.up * 0.95f;
            dir.y = 0f;
            dir = dir.sqrMagnitude > 0.001f ? dir.normalized : Vector3.forward;

            Burst(origin, dir);
            Splatter(origin, dir);
            Spray(origin, dir);
            Body(floor, dir);
            if (ViewPhysics.Ray(floor + Vector3.up * 0.3f, Vector3.down, 1f, out RaycastHit under))
            {
                Transform pool = Piece(_pool, _blood[0], under.point + under.normal * 0.006f,
                    Quaternion.FromToRotation(Vector3.up, under.normal), 0.2f);
                if (pool != null) Grow(pool, Vector3.one * 0.2f, Vector3.one * 1.7f, 7f);
            }
            ViewAudio.Play(_splat, null, origin, 1f, 35f, Random.Range(0.85f, 1.05f));
            Kit.Info($"gore at {origin}");
        }

        public static void Clear()
        {
            if (_root != null) Object.Destroy(_root.gameObject);
            _root = null;
            Pieces.Clear();
            Queued.Clear();
            Drops.Clear();
            Grows.Clear();
        }

        internal static void Tick()
        {
            if (_root == null)
            {
                if (Queued.Count > 0 || Drops.Count > 0 || Pieces.Count > 0) Clear();   // the scene took the objects
                return;
            }
            float now = Time.time, dt = Time.deltaTime;
            for (int i = Queued.Count - 1; i >= 0; i--)
            {
                if (now < Queued[i].At) continue;
                Pending p = Queued[i];
                Queued.RemoveAt(i);
                Splat(p.Point, p.Normal, p.Size);
            }
            for (int i = Drops.Count - 1; i >= 0; i--)
            {
                Drop d = Drops[i];
                if (d.T == null) { Drops.RemoveAt(i); continue; }
                Vector3 at = d.T.position, step = d.Vel * dt;
                if (step.sqrMagnitude > 1e-8f && ViewPhysics.Ray(at, step, step.magnitude, out RaycastHit hit))
                {
                    Splat(hit.point, hit.normal, Random.Range(0.07f, 0.24f));
                    Object.Destroy(d.T.gameObject);
                    Drops.RemoveAt(i);
                    continue;
                }
                d.T.position = at + step;
                if (step.sqrMagnitude > 1e-8f) d.T.rotation = Quaternion.LookRotation(step);
                d.Vel += Physics.gravity * dt;
                if (now > d.Die) { Object.Destroy(d.T.gameObject); Drops.RemoveAt(i); }
            }
            for (int i = Grows.Count - 1; i >= 0; i--)
            {
                Growing g = Grows[i];
                if (g.T == null) { Grows.RemoveAt(i); continue; }
                float k = Mathf.Clamp01((now - g.Start) / g.Time);
                g.T.localScale = Vector3.Lerp(g.From, g.To, 1f - (1f - k) * (1f - k));
                if (k >= 1f) Grows.RemoveAt(i);
            }
        }

        private static void Grow(Transform t, Vector3 from, Vector3 to, float seconds)
        {
            t.localScale = from;
            Grows.Add(new Growing { T = t, From = from, To = to, Start = Time.time, Time = seconds });
        }

        // ---- pieces -----------------------------------------------------------------------------------

        private static void Splatter(Vector3 origin, Vector3 dir)
        {
            for (int i = 0; i < 110; i++)
            {
                Vector3 d;
                if (i < 20) d = (Vector3.down + Random.insideUnitSphere * 0.9f).normalized;
                else if (i < 40) d = (Vector3.up + Random.insideUnitSphere * 0.9f).normalized;
                else if (i < 70) d = (dir + Random.insideUnitSphere * 0.8f).normalized;
                else d = Random.onUnitSphere;
                if (!ViewPhysics.Ray(origin, d, Reach, out RaycastHit hit)) continue;
                float near = 1f - hit.distance / Reach;
                float size = Random.Range(0.15f, 0.55f) + near * Random.Range(0.1f, 0.7f);
                if (i % 7 != 0) size *= 0.75f;
                Queued.Add(new Pending { At = Time.time + hit.distance / 14f, Point = hit.point, Normal = hit.normal, Size = size });
            }
        }

        private static void Splat(Vector3 point, Vector3 normal, float size)
        {
            // shrink until it no longer hangs over an edge
            Vector3 a = Vector3.Cross(normal, Mathf.Abs(normal.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            Vector3 b = Vector3.Cross(normal, a);
            for (int i = 0; i < 3; i++)
            {
                float r = size * 0.5f;
                if (On(point + a * r, normal) && On(point - a * r, normal) && On(point + b * r, normal) && On(point - b * r, normal)) break;
                size *= 0.55f;
            }
            Vector3 lift = normal * Random.Range(0.003f, 0.008f);   // different heights so overlaps don't flicker
            Quaternion spin = Quaternion.FromToRotation(Vector3.up, normal) * Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
            Piece(_blobs[Random.Range(0, _blobs.Length)], _blood[Random.Range(0, _blood.Length)], point + lift, spin, size);

            if (Mathf.Abs(normal.y) > 0.35f || size < 0.3f || Random.value > 0.7f) return;
            Vector3 down = Vector3.ProjectOnPlane(Vector3.down, normal).normalized;
            int drips = Random.Range(1, 4);
            for (int i = 0; i < drips; i++)
            {
                Vector3 from = point + Vector3.Cross(normal, down) * Random.Range(-0.3f, 0.3f) * size + lift * 1.3f;
                float length = Random.Range(0.2f, 0.9f);
                if (!On(from + down * length, normal)) length *= 0.3f;
                var width = Random.Range(0.02f, 0.045f);
                Transform t = Piece(_drip, _blood[0], from, Quaternion.LookRotation(down, normal), 1f);
                if (t != null) Grow(t, new Vector3(width, 1f, 0.03f), new Vector3(width, 1f, length), Random.Range(2f, 6f));
            }
        }

        private static bool On(Vector3 p, Vector3 normal) => ViewPhysics.Ray(p + normal * 0.1f, -normal, 0.2f, out _);

        private static Transform Piece(Mesh mesh, Material mat, Vector3 pos, Quaternion rot, float size)
        {
            if (_root == null) return null;
            var go = new GameObject("blood");
            go.transform.SetParent(_root, false);
            go.transform.SetPositionAndRotation(pos, rot);
            go.transform.localScale = Vector3.one * size;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            Pieces.Enqueue(go);
            while (Pieces.Count > MaxPieces)
            {
                GameObject old = Pieces.Dequeue();
                if (old != null) Object.Destroy(old);
            }
            return go.transform;
        }

        private static void Spray(Vector3 origin, Vector3 dir)
        {
            for (int i = 0; i < Droplets; i++)
            {
                GameObject go = ViewLook.Primitive(PrimitiveType.Sphere, _root, Vector3.zero, Vector3.one, Quaternion.identity, _blood[0]);
                float size = Random.Range(0.02f, 0.06f);
                go.transform.position = origin + Random.insideUnitSphere * 0.2f;
                go.transform.localScale = new Vector3(size, size, size * 2.5f);
                go.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                Vector3 v = (Random.onUnitSphere + dir * 0.6f + Vector3.up * 0.8f) * Random.Range(1.5f, 4.8f);
                Drops.Add(new Drop { T = go.transform, Vel = v, Die = Time.time + 3f });
            }
        }

        private static void Burst(Vector3 origin, Vector3 dir)
        {
            if (_mist == null) return;
            for (int k = 0; k < 2; k++)
            {
                var go = new GameObject("burst");
                go.transform.SetParent(_root, false);
                go.transform.position = origin;
                go.transform.rotation = Quaternion.LookRotation(k == 0 ? Vector3.up : dir);
                var ps = go.AddComponent<ParticleSystem>();
                ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                ParticleSystem.MainModule main = ps.main;
                main.loop = false;
                main.playOnAwake = false;
                main.duration = 0.6f;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 1.1f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(0.8f, 5f);
                main.startSize = k == 0 ? new ParticleSystem.MinMaxCurve(0.04f, 0.16f) : new ParticleSystem.MinMaxCurve(0.2f, 0.6f);
                main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.32f, 0f, 0f, 0.95f), new Color(0.18f, 0f, 0f, 0.8f));
                main.gravityModifier = k == 0 ? 0.9f : 0.3f;
                main.maxParticles = 400;
                ParticleSystem.EmissionModule emission = ps.emission;
                emission.rateOverTime = 0f;
                ParticleSystem.ShapeModule shape = ps.shape;
                shape.shapeType = ParticleSystemShapeType.Sphere;
                shape.radius = 0.2f;
                ps.GetComponent<ParticleSystemRenderer>().sharedMaterial = _mist;
                ps.Play();
                ps.Emit(k == 0 ? 220 : 45);
                Object.Destroy(go, 2.5f);
            }
        }

        /// <summary>A generic stand-in lying in the pool.</summary>
        private static void Body(Vector3 floor, Vector3 dir)
        {
            var body = new GameObject("stand-in").transform;
            body.SetParent(_root, false);
            body.SetPositionAndRotation(floor, Quaternion.LookRotation(dir) * Quaternion.Euler(0f, Random.Range(-40f, 40f), 0f));
            Quaternion flat = Quaternion.Euler(90f, 0f, 0f);
            Part(body, PrimitiveType.Capsule, new Vector3(0f, 0.17f, 0f), new Vector3(0.42f, 0.34f, 0.3f), flat);
            Part(body, PrimitiveType.Sphere, new Vector3(0.09f, 0.18f, 0.55f), new Vector3(0.34f, 0.3f, 0.34f), Quaternion.identity);
            Part(body, PrimitiveType.Capsule, new Vector3(-0.38f, 0.07f, 0.2f), new Vector3(0.12f, 0.27f, 0.12f), Quaternion.Euler(90f, -65f, 0f));
            Part(body, PrimitiveType.Capsule, new Vector3(0.36f, 0.07f, 0.02f), new Vector3(0.12f, 0.27f, 0.12f), Quaternion.Euler(90f, 35f, 0f));
            Part(body, PrimitiveType.Capsule, new Vector3(-0.18f, 0.09f, -0.57f), new Vector3(0.16f, 0.3f, 0.16f), Quaternion.Euler(90f, 18f, 0f));
            Part(body, PrimitiveType.Capsule, new Vector3(0.24f, 0.09f, -0.52f), new Vector3(0.16f, 0.3f, 0.16f), Quaternion.Euler(90f, -38f, 0f));
            for (int i = 0; i < 7; i++)
            {
                Vector3 local = i < 5
                    ? new Vector3(Random.Range(-0.1f, 0.1f), 0.325f, Random.Range(-0.25f, 0.25f))
                    : new Vector3(0.09f + Random.Range(-0.06f, 0.06f), 0.332f, 0.55f + Random.Range(-0.06f, 0.06f));
                Piece(_blobs[Random.Range(0, _blobs.Length)], _blood[0], body.TransformPoint(local),
                    body.rotation * Quaternion.Euler(0f, Random.Range(0f, 360f), 0f), Random.Range(0.07f, 0.17f));
            }
        }

        private static void Part(Transform parent, PrimitiveType type, Vector3 pos, Vector3 scale, Quaternion rot) =>
            ViewLook.Primitive(type, parent, pos, scale, rot, _dummy);

        // ---- generated meshes, textures, sound ---------------------------------------------------------

        private static void Prepare()
        {
            if (_blobs != null && _blood[0] != null) return;
            _blobs = new Mesh[8];
            for (int i = 0; i < _blobs.Length; i++) _blobs[i] = Blob(i * 37 + 5, 0.32f, 4 + i % 5, i % 2 == 0 ? 9 : 5);
            _pool = Blob(999, 0.12f, 0, 0);
            _drip = Drip();
            Texture2D tex = BloodTexture();
            _blood = new[]
            {
                ViewLook.Material(new Color(0.62f, 0.02f, 0.02f), 0.06f, tex, 0.75f),
                ViewLook.Material(new Color(0.45f, 0f, 0f), 0.04f, tex, 0.65f),
                ViewLook.Material(new Color(0.8f, 0.04f, 0.03f), 0.08f, tex, 0.8f)
            };
            _dummy = ViewLook.Material(new Color(0.42f, 0.43f, 0.47f), 0f, null);

            Shader sprite = Shader.Find("Sprites/Default") ?? Shader.Find("Legacy Shaders/Particles/Alpha Blended Premultiply");
            if (sprite != null) _mist = new Material(sprite) { mainTexture = Soft(), hideFlags = HideFlags.HideAndDontSave };
            else Kit.Warn("no particle shader: burst disabled");

            string custom = ViewFiles.Find("gore.wav");
            _splat = (custom != null ? ViewFiles.Wav(custom) : null) ?? SplatSound();
        }

        private static Texture2D BloodTexture()
        {
            const int n = 128;
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float u = x / (float)n, v = y / (float)n;
                    float noise = Mathf.PerlinNoise(u * 6f, v * 6f) * 0.65f + Mathf.PerlinNoise(u * 23f + 9f, v * 23f) * 0.35f;
                    float rim = Mathf.Clamp01(new Vector2(u - 0.5f, v - 0.5f).magnitude * 2f);
                    float shade = Mathf.Clamp01(0.55f + noise * 0.7f - rim * rim * 0.3f);
                    byte r = (byte)(255f * shade), g = (byte)(160f * shade * shade);
                    px[y * n + x] = new Color32(r, g, g, 255);
                }
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, true) { name = "diva blood", hideFlags = HideFlags.HideAndDontSave };
            tex.SetPixels32(px);
            tex.Apply(true);
            return tex;
        }

        private static Texture2D Soft()
        {
            const int n = 32;
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float d = new Vector2(x - n * 0.5f + 0.5f, y - n * 0.5f + 0.5f).magnitude / (n * 0.5f);
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(255f * Mathf.Clamp01((1f - d) * 2.2f)));
                }
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            tex.SetPixels32(px);
            tex.Apply(false);
            return tex;
        }

        /// <summary>A splatter shape about 1 m across in the XZ plane, facing +Y: wobbly centre, tapered rays, loose dots.</summary>
        private static Mesh Blob(int seed, float wobble, int rays, int dots)
        {
            var rng = new System.Random(seed);
            float F(float a, float b) => a + (float)rng.NextDouble() * (b - a);
            var verts = new List<Vector3> { Vector3.zero };
            var tris = new List<int>();

            const int ring = 72;
            var rayAt = new int[rays];
            var rayLength = new float[rays];
            for (int i = 0; i < rays; i++) { rayAt[i] = rng.Next(ring); rayLength[i] = F(0.12f, 0.3f); }
            float phase = F(0f, 6f), phase2 = F(0f, 6f);
            for (int i = 0; i < ring; i++)
            {
                float a = i * Mathf.PI * 2f / ring;
                float radius = 0.3f * (1f + wobble * (0.6f * Mathf.Sin(3f * a + phase) + 0.4f * Mathf.Sin(7f * a + phase2)));
                for (int k = 0; k < rays; k++)
                {
                    int gap = Mathf.Abs(i - rayAt[k]);
                    gap = Mathf.Min(gap, ring - gap);
                    if (gap < 4) radius += rayLength[k] * Mathf.Pow(1f - gap / 4f, 2f);
                }
                verts.Add(new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius));
            }
            for (int i = 0; i < ring; i++) { tris.Add(0); tris.Add(1 + (i + 1) % ring); tris.Add(1 + i); }

            for (int d = 0; d < dots; d++)
            {
                float a = F(0f, Mathf.PI * 2f), at = F(0.4f, 0.62f), r = F(0.012f, 0.045f);
                var c = new Vector3(Mathf.Cos(a) * at, 0f, Mathf.Sin(a) * at);
                int first = verts.Count;
                verts.Add(c);
                for (int i = 0; i < 10; i++)
                {
                    float b = i * Mathf.PI * 0.2f;
                    verts.Add(c + new Vector3(Mathf.Cos(b) * r, 0f, Mathf.Sin(b) * r));
                }
                for (int i = 0; i < 10; i++) { tris.Add(first); tris.Add(first + 1 + (i + 1) % 10); tris.Add(first + 1 + i); }
            }
            return FlatMesh("blob", verts, tris, 0.75f);
        }

        /// <summary>A drip 1 unit wide and 1 long, running along +Z from the origin, with a round end.</summary>
        private static Mesh Drip()
        {
            var verts = new List<Vector3>();
            var tris = new List<int>();
            const int steps = 12;
            for (int i = 0; i <= steps; i++)
            {
                float z = i / (float)steps;
                float w = z < 0.8f ? Mathf.Lerp(0.65f, 0.35f, z / 0.8f) : 0.85f * Mathf.Sin(Mathf.Clamp01((z - 0.74f) / 0.26f) * Mathf.PI);
                if (i == steps) w = 0.05f;
                verts.Add(new Vector3(-w * 0.5f, 0f, z));
                verts.Add(new Vector3(w * 0.5f, 0f, z));
            }
            for (int i = 0; i < steps; i++)
            {
                int a = i * 2;
                tris.Add(a); tris.Add(a + 2); tris.Add(a + 1);
                tris.Add(a + 1); tris.Add(a + 2); tris.Add(a + 3);
            }
            return FlatMesh("drip", verts, tris, 0.4f);
        }

        private static Mesh FlatMesh(string name, List<Vector3> verts, List<int> tris, float uvScale)
        {
            var uv = new Vector2[verts.Count];
            var normals = new Vector3[verts.Count];
            for (int i = 0; i < uv.Length; i++)
            {
                uv[i] = new Vector2(0.5f + verts[i].x * uvScale, 0.5f + verts[i].z * uvScale);
                normals[i] = Vector3.up;
            }
            var m = new Mesh { name = "diva " + name, hideFlags = HideFlags.HideAndDontSave };
            m.SetVertices(verts);
            m.uv = uv;
            m.normals = normals;
            m.SetTriangles(tris, 0);
            m.RecalculateBounds();
            return m;
        }

        private static AudioClip SplatSound()
        {
            const int rate = 22050;
            var data = new float[(int)(rate * 0.9f)];
            var rng = new System.Random(7);
            float low = 0f;
            for (int i = 0; i < data.Length; i++)
            {
                float t = i / (float)rate;
                float noise = (float)rng.NextDouble() * 2f - 1f;
                low += (noise - low) * Mathf.Lerp(0.5f, 0.06f, Mathf.Clamp01(t * 3f));
                float wet = low * (Mathf.Exp(-t * 9f) + 0.5f * Mathf.Exp(-Mathf.Abs(t - 0.22f) * 30f) + 0.3f * Mathf.Exp(-Mathf.Abs(t - 0.45f) * 40f));
                float thump = Mathf.Sin(2f * Mathf.PI * 70f * t) * Mathf.Exp(-t * 14f);
                data[i] = Mathf.Clamp(wet * 1.6f + thump * 0.8f, -1f, 1f);
            }
            AudioClip clip = AudioClip.Create("diva splat", data.Length, 1, rate, false);
            clip.SetData(data, 0);
            clip.hideFlags = HideFlags.HideAndDontSave;
            return clip;
        }
    }
}
