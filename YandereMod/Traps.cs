using System.Collections.Generic;
using RepoModKit;
using UnityEngine;

namespace YandereMod
{
    internal enum TrapType { Drop = 0, Pad = 1, Slip = 2 }

    /// <summary>One rigged trap as everyone sees it: built from primitives, no colliders, animated when it fires.</summary>
    internal sealed class Trap : MonoBehaviour
    {
        internal int Id, Variant;
        internal TrapType Type;
        internal float Size, Born;   // Drop: hanging height. Tripwire: wire length.
        internal bool Fired;
        internal Transform Load, Rope;

        private float _speed, _age;
        private bool _landed;

        internal Vector3 Floor => transform.position;

        internal string Label => Type == TrapType.Drop ? (Variant == 0 ? "bucket" : Variant == 1 ? "crate" : "anvil")
            : Type == TrapType.Pad ? "trampoline pad" : Variant == 1 ? "tripwire" : "banana peel";

        internal void Fire()
        {
            if (Fired) return;
            Fired = true;
            if (Rope != null) Destroy(Rope.gameObject);
            Voice.PlaySfx(Type == TrapType.Drop ? "cloth_rip" : "bonk", null, Floor + Vector3.up, Type == TrapType.Drop ? 0.6f : 1f);
        }

        private void Update()
        {
            if (!Fired || Load == null) return;
            float dt = Time.deltaTime;
            _age += dt;
            if (Type == TrapType.Drop)
            {
                if (!_landed)
                {
                    _speed += 14.7f * dt;
                    float y = Load.localPosition.y - _speed * dt;
                    if (y <= 0.22f)
                    {
                        y = 0.22f;
                        _landed = true;
                        Load.localRotation = Quaternion.Euler(Random.Range(-25f, 25f), Random.Range(0f, 360f), Random.Range(-25f, 25f));
                        Voice.PlaySfx("bonk", null, Floor + Vector3.up * 0.3f);
                    }
                    Load.localPosition = new Vector3(0f, y, 0f);
                }
            }
            else if (Type == TrapType.Pad)
                Load.localPosition = new Vector3(0f, Mathf.Abs(Mathf.Sin(_age * 16f)) * Mathf.Max(0f, 0.4f - _age * 0.5f), 0f);
            else
            {
                Load.localPosition += new Vector3(0f, Mathf.Max(-1f, 3f - 9f * _age) * dt, 3f * dt);
                Load.Rotate(500f * dt, 300f * dt, 0f, Space.Self);
                if (Load.localPosition.y < 0f) Load.localPosition = new Vector3(0f, 0f, Load.localPosition.z);
            }
            if (_age > (Type == TrapType.Drop ? 5f : 1.5f)) Destroy(gameObject);
        }

        private void OnDestroy() => Traps.Forget(this);
    }

    /// <summary>Visuals on every client; arming, triggers and hits on the host only.</summary>
    internal static class Traps
    {
        private const float FallTime = 0.3f, ArmDelay = 1.5f;

        private static readonly Dictionary<int, Trap> All = new Dictionary<int, Trap>();
        private static readonly Dictionary<PlayerAvatar, Vector3> LastPos = new Dictionary<PlayerAvatar, Vector3>();
        private static readonly Dictionary<PlayerAvatar, Vector3> Velocity = new Dictionary<PlayerAvatar, Vector3>();
        private static readonly List<(float at, Trap trap, PlayerAvatar victim)> Falling = new List<(float, Trap, PlayerAvatar)>();
        private static readonly List<Trap> Scratch = new List<Trap>();
        private static readonly Dictionary<Color, Material> Materials = new Dictionary<Color, Material>();
        private static int _nextId;

        internal static int Armed
        {
            get { int n = 0; foreach (Trap t in All.Values) if (!t.Fired) n++; return n; }
        }

        internal static bool IsArmed(int id) => All.TryGetValue(id, out Trap t) && t != null && !t.Fired;

        internal static bool Near(Vector3 p, float radius)
        {
            foreach (Trap t in All.Values) if (t != null && Vector3.Distance(t.Floor, p) < radius) return true;
            return false;
        }

        internal static void Forget(Trap t)
        {
            if (All.TryGetValue(t.Id, out Trap found) && found == t) All.Remove(t.Id);
        }

        // ------------------------------------------------------------------ everyone
        internal static void Spawn(int id, TrapType type, int variant, Vector3 floor, float yaw, float size)
        {
            Remove(id);
            var go = new GameObject("YumiTrap");
            go.transform.SetPositionAndRotation(floor, Quaternion.Euler(0f, yaw, 0f));
            Trap t = go.AddComponent<Trap>();
            t.Id = id; t.Type = type; t.Variant = variant; t.Size = size; t.Born = Time.time;
            Build(t);
            All[id] = t;
            Kit.Info($"trap {id} set: {t.Label} at {floor}");
        }

        internal static void Fire(int id)
        {
            if (All.TryGetValue(id, out Trap t) && t != null) { t.Fire(); Kit.Info($"trap {id} ({t.Label}) went off"); }
        }

        internal static void Remove(int id)
        {
            if (!All.TryGetValue(id, out Trap t)) return;
            All.Remove(id);
            if (t != null) Object.Destroy(t.gameObject);
        }

        internal static void Clear()
        {
            foreach (Trap t in All.Values) if (t != null) Object.Destroy(t.gameObject);
            All.Clear(); Falling.Clear(); LastPos.Clear(); Velocity.Clear();
        }

        private static void Build(Trap t)
        {
            var load = new GameObject("load").transform;
            load.SetParent(t.transform, false);
            t.Load = load;
            var grey = new Color(0.45f, 0.47f, 0.5f);
            var dark = new Color(0.13f, 0.13f, 0.15f);
            var wood = new Color(0.45f, 0.27f, 0.12f);
            var plank = new Color(0.25f, 0.14f, 0.06f);
            var yellow = new Color(0.95f, 0.82f, 0.1f);

            if (t.Type == TrapType.Drop)
            {
                load.localPosition = new Vector3(0f, t.Size, 0f);
                if (t.Variant == 0)
                {
                    Part(load, PrimitiveType.Cylinder, Vector3.zero, new Vector3(0.42f, 0.2f, 0.42f), grey);
                    Part(load, PrimitiveType.Cylinder, new Vector3(0f, 0.2f, 0f), new Vector3(0.48f, 0.015f, 0.48f), dark);
                    Part(load, PrimitiveType.Cube, new Vector3(0f, 0.3f, 0f), new Vector3(0.44f, 0.02f, 0.02f), dark);
                }
                else if (t.Variant == 1)
                {
                    Part(load, PrimitiveType.Cube, Vector3.zero, new Vector3(0.5f, 0.45f, 0.5f), wood);
                    for (int x = -1; x <= 1; x += 2)
                        for (int z = -1; z <= 1; z += 2)
                            Part(load, PrimitiveType.Cube, new Vector3(x * 0.24f, 0f, z * 0.24f), new Vector3(0.07f, 0.48f, 0.07f), plank);
                    Part(load, PrimitiveType.Cube, new Vector3(0f, 0.23f, 0f), new Vector3(0.54f, 0.03f, 0.1f), plank);
                }
                else
                {
                    Part(load, PrimitiveType.Cube, new Vector3(0f, -0.13f, 0f), new Vector3(0.44f, 0.1f, 0.28f), dark);
                    Part(load, PrimitiveType.Cube, Vector3.zero, new Vector3(0.2f, 0.18f, 0.16f), dark);
                    Part(load, PrimitiveType.Cube, new Vector3(0f, 0.15f, 0f), new Vector3(0.66f, 0.16f, 0.28f), dark);
                    Part(load, PrimitiveType.Cube, new Vector3(0.42f, 0.17f, 0f), new Vector3(0.2f, 0.08f, 0.14f), dark);
                }
                float ceiling = Nav.Ceiling(t.Floor);
                float length = ceiling - (t.Size + 0.25f);
                if (length > 0.05f)
                    t.Rope = Part(t.transform, PrimitiveType.Cylinder, new Vector3(0f, t.Size + 0.25f + length * 0.5f, 0f),
                        new Vector3(0.025f, length * 0.5f, 0.025f), plank);
            }
            else if (t.Type == TrapType.Pad)
            {
                Part(load, PrimitiveType.Cylinder, new Vector3(0f, 0.02f, 0f), new Vector3(1f, 0.02f, 1f), new Color(0.09f, 0.08f, 0.1f));
                Part(load, PrimitiveType.Cylinder, new Vector3(0f, 0.035f, 0f), new Vector3(0.6f, 0.012f, 0.6f), new Color(0.28f, 0.07f, 0.17f));
            }
            else if (t.Variant == 1)
            {
                Transform wire = Part(load, PrimitiveType.Cylinder, new Vector3(0f, 0.18f, 0f), new Vector3(0.015f, t.Size * 0.5f, 0.015f), grey);
                wire.localRotation = Quaternion.Euler(0f, 0f, 90f);
                for (int x = -1; x <= 1; x += 2)
                    Part(t.transform, PrimitiveType.Cube, new Vector3(x * t.Size * 0.5f, 0.11f, 0f), new Vector3(0.05f, 0.22f, 0.05f), dark);
            }
            else
            {
                for (int i = -2; i <= 2; i++)
                {
                    float a = i * 25f * Mathf.Deg2Rad;
                    Transform seg = Part(load, PrimitiveType.Capsule, new Vector3(Mathf.Sin(a) * 0.2f, 0.05f, Mathf.Cos(a) * 0.2f - 0.17f),
                        new Vector3(0.09f - Mathf.Abs(i) * 0.012f, 0.06f, 0.09f - Mathf.Abs(i) * 0.012f), Mathf.Abs(i) == 2 ? plank : yellow);
                    seg.localRotation = Quaternion.Euler(0f, i * 25f, 90f);
                }
            }
        }

        private static Transform Part(Transform parent, PrimitiveType type, Vector3 pos, Vector3 scale, Color colour)
        {
            GameObject g = GameObject.CreatePrimitive(type);
            Object.DestroyImmediate(g.GetComponent<Collider>());
            g.transform.SetParent(parent, false);
            g.transform.localPosition = pos;
            g.transform.localScale = scale;
            if (!Materials.TryGetValue(colour, out Material m) || m == null)
            {
                Shader shader = Shader.Find("Standard");
                m = shader != null ? new Material(shader) : new Material(g.GetComponent<Renderer>().sharedMaterial);
                m.color = colour;
                Materials[colour] = m;
            }
            g.GetComponent<Renderer>().sharedMaterial = m;
            return g.transform;
        }

        // ------------------------------------------------------------------ host
        internal static int Place(TrapType type, int variant, Vector3 floor, float yaw, float size)
        {
            int id = ++_nextId;
            Net.TrapSpawn(id, (int)type, variant, floor, yaw, size);
            return id;
        }

        internal static void HostTick(Brain brain)
        {
            float now = Time.time, dt = Mathf.Max(0.001f, Time.deltaTime);
            List<PlayerAvatar> players = SemiFunc.PlayerGetAll();
            foreach (PlayerAvatar p in players)
            {
                if (p == null) continue;
                Vector3 at = PlayerUtil.Pos(p);
                if (LastPos.TryGetValue(p, out Vector3 last))
                {
                    Vector3 v = (at - last) / dt;
                    v.y = 0f;
                    Velocity.TryGetValue(p, out Vector3 old);
                    if (v.magnitude < 20f) Velocity[p] = Vector3.Lerp(old, v, 0.25f);
                }
                LastPos[p] = at;
            }

            for (int i = Falling.Count - 1; i >= 0; i--)
            {
                if (now < Falling[i].at) continue;
                (float _, Trap trap, PlayerAvatar victim) = Falling[i];
                Falling.RemoveAt(i);
                if (trap == null || !PlayerUtil.Alive(victim)) continue;
                Vector3 pos = PlayerUtil.Pos(victim);
                bool hit = PlayerUtil.FlatDist(pos, trap.Floor) < 1.1f;
                if (hit)
                {
                    Vector3 push = Flat(Velocity, victim) * 0.4f + Random.insideUnitSphere + Vector3.up;
                    Net.Prank(PlayerUtil.ActorOf(victim), push, Cfg.TrapDamage.Value, 1.3f, 4f, pos + Vector3.up * 1.4f);
                }
                brain.OnTrapResult(trap.Id, trap.Label, victim, hit);
            }

            if (All.Count == 0) return;
            Scratch.Clear();
            Scratch.AddRange(All.Values);
            foreach (Trap t in Scratch)
            {
                if (t == null || t.Fired) continue;
                if (now - t.Born > Cfg.TrapLifetime.Value) { Kit.Info($"trap {t.Id} ({t.Label}) expired"); Net.TrapRemove(t.Id); continue; }
                if (now - t.Born < ArmDelay) continue;
                foreach (PlayerAvatar p in players)
                {
                    if (!PlayerUtil.Alive(p) || p.isTumbling || !Triggers(t, p)) continue;
                    Net.TrapFire(t.Id);
                    int actor = PlayerUtil.ActorOf(p);
                    Vector3 pos = PlayerUtil.Pos(p);
                    Vector3 go = Flat(Velocity, p);
                    go = go.sqrMagnitude > 0.25f ? go.normalized : Nav.ViewForward(p);
                    if (t.Type == TrapType.Drop) Falling.Add((now + FallTime, t, p));
                    else
                    {
                        if (t.Type == TrapType.Pad) Net.Prank(actor, go * 2.5f + Vector3.up * 10f, 0, 2.2f, 7f, pos);
                        else Net.Prank(actor, go * 4.5f + Vector3.up * 2.5f, 3, 1.5f, 8f, pos);
                        brain.OnTrapResult(t.Id, t.Label, p, true);
                    }
                    break;
                }
            }
        }

        private static Vector3 Flat(Dictionary<PlayerAvatar, Vector3> map, PlayerAvatar p) =>
            map.TryGetValue(p, out Vector3 v) ? v : Vector3.zero;

        private static bool Triggers(Trap t, PlayerAvatar p)
        {
            Vector3 pos = PlayerUtil.Pos(p);
            float dy = pos.y - t.Floor.y;
            if (dy < -0.6f || dy > 1f) return false;
            if (t.Type == TrapType.Slip && t.Variant == 1)
            {
                Vector3 local = t.transform.InverseTransformPoint(pos);
                return Mathf.Abs(local.z) < 0.3f && Mathf.Abs(local.x) < t.Size * 0.5f + 0.1f;
            }
            // a falling object is aimed where a walking player is about to be
            if (t.Type == TrapType.Drop && PlayerUtil.FlatDist(pos + Flat(Velocity, p) * FallTime, t.Floor) < 0.6f) return true;
            return PlayerUtil.FlatDist(pos, t.Floor) < (t.Type == TrapType.Drop ? 0.6f : 0.55f);
        }
    }
}
