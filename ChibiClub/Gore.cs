using System;
using System.Collections.Generic;
using RepoModKit;
using UnityEngine;
using Random = System.Random;

namespace ChibiClub
{
    /// <summary>
    /// Over-the-top cartoon mess: fountains, floor and wall splats, bouncing bits. Local and visual only; the
    /// seed comes from the host so everyone sees about the same thing. All of it goes when the level does.
    /// </summary>
    internal static class Gore
    {
        private const int MaxSplats = 420, MaxBits = 400;

        private static readonly Queue<GameObject> Splats = new Queue<GameObject>();
        private static readonly Queue<GameObject> Bits = new Queue<GameObject>();
        private static readonly Mesh[] SplatMeshes = new Mesh[5];
        private static Transform _root;

        private static Material Blood => Models.Mat(new Color(0.72f, 0.01f, 0.03f), 0.16f, 0.82f);

        private static Transform Root
        {
            get
            {
                if (_root == null) _root = new GameObject("ChibiClubGore").transform;
                return _root;
            }
        }

        internal static void Clear()
        {
            if (_root != null) UnityEngine.Object.Destroy(_root.gameObject);
            _root = null;
            Splats.Clear();
            Bits.Clear();
        }

        internal static void ChibiBurst(Vector3 floor, Color color, int seed)
        {
            try
            {
                var rng = new Random(seed);
                Vector3 at = floor + Vector3.up * 0.3f;
                Burst(at, color, rng, 85, 16, 1f);
                var spray = new GameObject("Spray").AddComponent<Spray>();
                spray.transform.SetParent(Root, false);
                spray.transform.position = at;
                spray.Rng = new Random(seed + 1);

                // the floor pool and its satellites
                if (Hit(at, Vector3.down, 2f, out RaycastHit h))
                {
                    Splat(h.point, h.normal, 0.75f, rng, 0.35f);
                    for (int i = 0; i < 14; i++)
                    {
                        Vector3 off = new Vector3(Range(rng, -1f, 1f), 0f, Range(rng, -1f, 1f)) * 1.6f;
                        if (Hit(at + off * 0.999f, Vector3.down, 2f, out RaycastHit s)) Splat(s.point, s.normal, Range(rng, 0.08f, 0.28f), rng, 0f);
                    }
                }
                // walls all around, and the ceiling if it is low
                for (int i = 0; i < 12; i++)
                {
                    float a = i * Mathf.PI / 6f + Range(rng, -0.2f, 0.2f);
                    var dir = new Vector3(Mathf.Sin(a), Range(rng, -0.05f, 0.45f), Mathf.Cos(a)).normalized;
                    if (Hit(at, dir, 3.2f, out RaycastHit w)) Splat(w.point, w.normal, Range(rng, 0.14f, 0.5f) * (1.2f - w.distance / 4f), rng, 0f);
                }
                if (Hit(at, Vector3.up, 3.5f, out RaycastHit c)) Splat(c.point, c.normal, 0.3f, rng, 0f);
                SemiFunc.CameraShakeDistance(at, 3f, 0.25f, 2f, 12f);
            }
            catch (Exception e) { Kit.Warn("gore failed: " + e.Message); }
        }

        /// <summary>The smaller version for a caught player.</summary>
        internal static void PlayerBurst(Vector3 floor, int seed)
        {
            try
            {
                var rng = new Random(seed);
                Vector3 at = floor + Vector3.up * 0.9f;
                Burst(at, new Color(0.72f, 0.01f, 0.03f), rng, 60, 6, 1.2f);
                if (Hit(at, Vector3.down, 3f, out RaycastHit h)) Splat(h.point, h.normal, 0.8f, rng, 0.3f);
            }
            catch (Exception e) { Kit.Warn("gore failed: " + e.Message); }
        }

        /// <summary>Two little steam puffs: she is fuming.</summary>
        internal static void Puffs(Vector3 at, Vector3 right)
        {
            Material m = Models.Mat(new Color(1f, 0.75f, 0.72f), 0.5f);
            for (int side = -1; side <= 1; side += 2)
                for (int i = 0; i < 3; i++)
                    Float(at + right * (side * (0.16f + i * 0.04f)), right * (side * (0.5f - i * 0.1f)) + Vector3.up * (0.25f + i * 0.12f), 0.075f - i * 0.012f, m, 0.55f);
        }

        /// <summary>Pink sparkles rising from a gift.</summary>
        internal static void Sparkles(Vector3 at)
        {
            Material m = Models.Mat(new Color(1f, 0.45f, 0.7f), 1.4f);
            for (int i = 0; i < 18; i++)
            {
                Vector3 off = UnityEngine.Random.insideUnitSphere * 0.4f;
                Float(at + off, Vector3.up * UnityEngine.Random.Range(0.5f, 1.3f) + off * 0.6f, UnityEngine.Random.Range(0.03f, 0.07f), m, 1.2f);
            }
        }

        private static void Float(Vector3 at, Vector3 velocity, float size, Material m, float life)
        {
            GameObject go = Models.Shape(PrimitiveType.Sphere, Root, Vector3.zero, Vector3.one * size, m).gameObject;
            go.transform.position = at;
            var bit = go.AddComponent<Bit>();
            bit.Velocity = velocity;
            bit.Gravity = 0f;
            bit.Life = life;
        }

        private static void Burst(Vector3 at, Color color, Random rng, int drops, int giblets, float power)
        {
            for (int i = 0; i < drops; i++) Drop(at, Out(rng, 1.5f, 5f) * power, rng);
            Material body = Models.Mat(color, 0.12f);
            Material white = Models.Mat(new Color(0.95f, 0.92f, 0.85f), 0.1f);
            for (int i = 0; i < giblets; i++)
            {
                float size = Range(rng, 0.05f, 0.11f);
                PrimitiveType shape = i % 3 == 0 ? PrimitiveType.Cube : i % 3 == 1 ? PrimitiveType.Sphere : PrimitiveType.Capsule;
                Material m = i % 5 == 4 ? white : i % 2 == 0 ? body : Blood;
                GameObject go = Models.Shape(shape, Root, Vector3.zero, new Vector3(size, size * 0.8f, size * Range(rng, 0.8f, 1.5f)), m).gameObject;
                go.transform.position = at;
                var bit = go.AddComponent<Bit>();
                bit.Velocity = Out(rng, 1.5f, 4f) * power;
                bit.Spin = new Vector3(Range(rng, -600f, 600f), Range(rng, -600f, 600f), Range(rng, -600f, 600f));
                bit.Bounces = 3;
                bit.Splatter = 0.14f;
                Keep(Bits, go, MaxBits);
            }
        }

        private static void Drop(Vector3 at, Vector3 velocity, Random rng)
        {
            float size = Range(rng, 0.025f, 0.075f);
            GameObject go = Models.Shape(PrimitiveType.Sphere, Root, Vector3.zero, Vector3.one * size, Blood).gameObject;
            go.transform.position = at;
            var bit = go.AddComponent<Bit>();
            bit.Velocity = velocity;
            bit.Splatter = size * 2.2f;
            bit.Life = 3f;
        }

        private static Vector3 Out(Random rng, float min, float max)
        {
            float a = Range(rng, 0f, Mathf.PI * 2f);
            return new Vector3(Mathf.Sin(a), Range(rng, 0.25f, 2f), Mathf.Cos(a)).normalized * Range(rng, min, max);
        }

        private static float Range(Random rng, float a, float b) => a + (float)rng.NextDouble() * (b - a);

        private static bool Hit(Vector3 from, Vector3 dir, float max, out RaycastHit hit)
        {
            if (!Physics.Raycast(from, dir, out hit, max, SemiFunc.LayerMaskGetVisionObstruct(), QueryTriggerInteraction.Ignore)) return false;
            // no decals on things that move: they would be left hanging in the air
            Collider c = hit.collider;
            return c.GetComponentInParent<PlayerAvatar>() == null && c.GetComponentInParent<PlayerController>() == null &&
                   c.GetComponentInParent<PhysGrabObject>() == null;
        }

        private static void Splat(Vector3 point, Vector3 normal, float radius, Random rng, float thickness)
        {
            var go = new GameObject("Splat");
            go.transform.SetParent(Root, false);
            go.transform.position = point + normal * (0.006f + Range(rng, 0f, 0.006f));
            go.transform.rotation = Quaternion.FromToRotation(Vector3.up, normal) * Quaternion.Euler(0f, Range(rng, 0f, 360f), 0f);
            go.transform.localScale = Vector3.one * Mathf.Max(0.02f, radius);
            go.AddComponent<MeshFilter>().sharedMesh = SplatMesh(rng.Next(SplatMeshes.Length));
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = Blood;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (thickness > 0f) go.AddComponent<Spread>().Full = go.transform.localScale;
            Keep(Splats, go, MaxSplats);
        }

        /// <summary>A lumpy flat star of radius about 1, facing +Y.</summary>
        private static Mesh SplatMesh(int variant)
        {
            if (SplatMeshes[variant] != null) return SplatMeshes[variant];
            var rng = new Random(100 + variant);
            const int n = 22;
            var verts = new Vector3[n + 1];
            var normals = new Vector3[n + 1];
            var tris = new int[n * 3];
            normals[0] = Vector3.up;
            for (int i = 0; i < n; i++)
            {
                float a = i * Mathf.PI * 2f / n;
                float r = i % 4 == 0 ? Range(rng, 0.9f, 1.55f) : Range(rng, 0.5f, 0.9f);
                verts[i + 1] = new Vector3(Mathf.Sin(a) * r, 0f, Mathf.Cos(a) * r);
                normals[i + 1] = Vector3.up;
                tris[i * 3] = 0;
                tris[i * 3 + 1] = i + 1;
                tris[i * 3 + 2] = (i + 1) % n + 1;
            }
            var mesh = new Mesh { name = "splat" + variant, hideFlags = HideFlags.HideAndDontSave };
            mesh.vertices = verts;
            mesh.normals = normals;
            mesh.triangles = tris;
            mesh.RecalculateBounds();
            return SplatMeshes[variant] = mesh;
        }

        private static void Keep(Queue<GameObject> queue, GameObject go, int max)
        {
            queue.Enqueue(go);
            while (queue.Count > max)
            {
                GameObject old = queue.Dequeue();
                if (old != null) UnityEngine.Object.Destroy(old);
            }
        }

        /// <summary>A flying drop, giblet or sparkle. Giblets bounce and then lie where they fall.</summary>
        private sealed class Bit : MonoBehaviour
        {
            internal Vector3 Velocity, Spin;
            internal float Gravity = 9.8f, Life = 8f, Splatter;
            internal int Bounces;
            private float _age;

            private void Update()
            {
                float dt = Mathf.Min(Time.deltaTime, 0.05f);
                _age += dt;
                Velocity += Vector3.down * (Gravity * dt);
                Vector3 step = Velocity * dt;
                float length = step.magnitude;
                if (Gravity > 0f && length > 0.0001f && Hit(transform.position, step / length, length + 0.02f, out RaycastHit h))
                {
                    if (Splatter > 0f) Splat(h.point, h.normal, Splatter * UnityEngine.Random.Range(0.6f, 1.4f), new Random(UnityEngine.Random.Range(0, int.MaxValue)), 0f);
                    transform.position = h.point + h.normal * 0.02f;
                    if (Bounces-- <= 0 || Velocity.magnitude < 0.8f)
                    {
                        if (Spin == Vector3.zero) Destroy(gameObject);   // a drop becomes its splat
                        else enabled = false;                            // a giblet stays on the floor
                        return;
                    }
                    Velocity = Vector3.Reflect(Velocity, h.normal) * 0.4f;
                    Splatter *= 0.6f;
                    return;
                }
                transform.position += step;
                transform.Rotate(Spin * dt, Space.Self);
                if (_age > Life) Destroy(gameObject);
            }
        }

        /// <summary>A second and a half of fountain, because once is not enough.</summary>
        private sealed class Spray : MonoBehaviour
        {
            internal Random Rng;
            private float _age, _next;

            private void Update()
            {
                _age += Time.deltaTime;
                if (_age > 1.5f) { Destroy(gameObject); return; }
                if (_age < _next) return;
                _next = _age + 0.04f;
                float strength = 1f - _age / 2f;
                for (int i = 0; i < 3; i++)
                    Drop(transform.position, new Vector3(Range(Rng, -0.6f, 0.6f), Range(Rng, 3f, 5f) * strength, Range(Rng, -0.6f, 0.6f)), Rng);
            }
        }

        /// <summary>The pool grows for a few seconds.</summary>
        private sealed class Spread : MonoBehaviour
        {
            internal Vector3 Full;
            private float _age;

            private void Update()
            {
                _age += Time.deltaTime;
                transform.localScale = Full * Mathf.Lerp(0.35f, 1.25f, _age / 3f);
                if (_age >= 3f) enabled = false;
            }
        }
    }
}
