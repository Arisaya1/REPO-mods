using System.Collections;
using System.Collections.Generic;
using RepoModKit;
using UnityEngine;

namespace YandereMod
{
    /// <summary>
    /// Holds one door shut on this machine. The game has no door lock, so this refreshes its timed grab-disable and (host)
    /// kinematic overrides and keeps the door in its closed pose, until a deadline of its own. If anything else in the mod
    /// dies, the overrides simply lapse.
    /// </summary>
    internal sealed class DoorHold : MonoBehaviour
    {
        private const float SlamTime = 0.3f;

        internal static readonly List<DoorHold> All = new List<DoorHold>();

        private PhysGrabHinge _door;
        private float _start, _until;
        private Vector3 _fromPos;
        private Quaternion _fromRot;
        private bool _slammed, _wasKinematic;

        internal PhysGrabHinge Door => _door;

        internal static void Add(PhysGrabHinge door, float seconds)
        {
            PhysGrabObject o = door.physGrabObject;
            if (o == null || o.rb == null || door.GetComponent<DoorHold>() != null) return;
            DoorHold h = door.gameObject.AddComponent<DoorHold>();
            h._door = door;
            h._start = Time.time;
            h._until = Time.time + Mathf.Clamp(seconds, 1f, DoorLock.MaxSeconds);
            h._fromPos = o.rb.position;
            h._fromRot = o.rb.rotation;
            h._wasKinematic = o.rb.isKinematic;
            All.Add(h);
        }

        private bool Usable => _door != null && !_door.broken && !_door.dead && _door.physGrabObject != null && _door.physGrabObject.rb != null;

        private void Update()
        {
            if (!Usable || Time.time >= _until || !LevelState.Playable()) { Destroy(this); return; }
            _door.physGrabObject.OverrideGrabDisable(0.2f);
            if (!LevelState.IsHost) return;
            _door.physGrabObject.OverrideKinematic(0.2f);
            // the swinging door must not hurt anyone caught by its edge
            if (Time.time < _start + 1f && _door.impactDetector != null) _door.impactDetector.PlayerHitDisableSet();
        }

        private void FixedUpdate()
        {
            if (!LevelState.IsHost || !Usable || Time.time >= _until) return;
            Rigidbody rb = _door.physGrabObject.rb;
            float k = Mathf.Clamp01((Time.time - _start) / SlamTime);
            if (!rb.isKinematic) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
            rb.MovePosition(Vector3.Lerp(_fromPos, _door.restPosition, k * k));
            rb.MoveRotation(Quaternion.Slerp(_fromRot, _door.restRotation, k * k));
            if (k < 1f) return;
            if (!_slammed)
            {
                _slammed = true;
                try { _door.CloseImpulse(true, true); }   // the game's own slam, heard by everyone
                catch (System.Exception e) { Kit.Warn("door slam: " + e.Message); }
            }
            _door.closed = true;
            _door.closing = false;
        }

        private void OnDestroy()
        {
            All.Remove(this);
            // belt and braces: never leave a door frozen if the game's override does not undo itself
            if (LevelState.IsHost && !_wasKinematic && _door != null && Runner.Instance != null) Runner.Instance.StartCoroutine(Thaw(_door));
        }

        private static IEnumerator Thaw(PhysGrabHinge door)
        {
            yield return new WaitForSeconds(0.5f);
            if (door == null || door.GetComponent<DoorHold>() != null || door.broken || door.dead) yield break;
            Rigidbody rb = door.physGrabObject != null ? door.physGrabObject.rb : null;
            if (rb != null && rb.isKinematic) { rb.isKinematic = false; Kit.Info("door was still frozen after release, thawed"); }
        }
    }

    /// <summary>Which doors she may hold, and (host) every reason to let go again.</summary>
    internal static class DoorLock
    {
        internal const float MaxSeconds = 30f;
        private const float SafeRadius = 12f;   // truck and extraction points

        internal struct Door { public PhysGrabHinge Hinge; public Vector3 Center, Normal; public float Half; }

        private static readonly List<PlayerAvatar> Alive = new List<PlayerAvatar>();
        private static PlayerAvatar _inside;
        private static float _until, _nextAllowed, _nextLetGo;
        private static int _completed;

        internal static bool Active { get; private set; }

        internal static bool IsHeld(PhysGrabHinge h) => h != null && h.GetComponent<DoorHold>() != null;

        // ------------------------------------------------------------------ may she?
        internal static string Refuse(PlayerAvatar darling, bool forced)
        {
            if (!Cfg.LockDoors.Value) return "door locking is off";
            if (Active) return "doors are already held";
            if (!forced && Time.time < _nextAllowed) return "cooldown";
            if (RoundDirector.instance != null && RoundDirector.instance.allExtractionPointsCompleted) return "everyone has to get to the truck";
            if (InSafeZone(darling)) return "in the truck or an extraction point";
            if (EnemyNear(PlayerUtil.Pos(darling), 14f)) return "a monster is too close";
            return null;
        }

        internal static bool InSafeZone(PlayerAvatar p)
        {
            RoomVolumeCheck check = p.RoomVolumeCheck;
            if (check == null) return false;
            if (check.inTruck || check.inExtractionPoint) return true;
            foreach (RoomVolume v in check.CurrentRooms)
                if (v != null && (v.Truck || v.Extraction)) return true;
            return false;
        }

        internal static bool EnemyNear(Vector3 at, float radius)
        {
            if (EnemyDirector.instance == null) return false;
            foreach (EnemyParent ep in EnemyDirector.instance.enemiesSpawned)
            {
                if (ep == null || !ep.Spawned || ep.Enemy == null || ep.Enemy.CurrentState == EnemyState.Despawn) continue;
                Enemy e = ep.Enemy;
                Vector3 p = e.HasRigidbody && e.Rigidbody != null ? e.Rigidbody.transform.position : e.transform.position;
                if (Vector3.Distance(p, at) < radius) return true;
            }
            return false;
        }

        private static Module ModuleAt(Vector3 p) =>
            LevelGenerator.Instance != null && LevelGenerator.Instance.TryGetModuleAtPosition(p, out Module m) ? m : null;

        private static bool OtherNear(Vector3 at, float radius, PlayerAvatar except)
        {
            foreach (PlayerAvatar p in SemiFunc.PlayerGetAll())
                if (p != except && PlayerUtil.Alive(p) && Vector3.Distance(PlayerUtil.Pos(p) + Vector3.up, at) < radius) return true;
            return false;
        }

        // ------------------------------------------------------------------ which doors
        /// <summary>Real doorways only: a tall, intact door with floor on both sides, away from truck and extraction.</summary>
        private static List<Door> Lockable(UnityEngine.AI.NavMeshQueryFilter filter)
        {
            var safe = new List<Vector3>();
            if (LevelGenerator.Instance != null && LevelGenerator.Instance.LevelPathTruck != null)
                safe.Add(LevelGenerator.Instance.LevelPathTruck.transform.position);
            foreach (ExtractionPoint e in Object.FindObjectsByType<ExtractionPoint>(FindObjectsSortMode.None)) safe.Add(e.transform.position);

            var doors = new List<Door>();
            foreach (PhysGrabHinge h in Object.FindObjectsByType<PhysGrabHinge>(FindObjectsSortMode.None))
            {
                PhysGrabObject o = h.physGrabObject;
                if (h.broken || h.dead || o == null || o.rb == null || o.boundingBox.y <= 1.5f) continue;
                if (Vector3.Distance(h.restPosition, o.rb.position) > 2.5f) continue;   // closed pose unknown
                Vector3 center = h.restPosition + h.restRotation * Quaternion.Inverse(o.rb.rotation) * (o.centerPoint - o.rb.position);
                Vector3 width = center - (h.hingePoint != null ? h.hingePoint.position : h.restPosition);
                width.y = 0f;
                if (width.magnitude < 0.25f) continue;
                Vector3 normal = Vector3.Cross(Vector3.up, width.normalized);
                Vector3 floor = center - Vector3.up * (o.boundingBox.y * 0.5f);
                if (!Nav.Sample(filter, floor + normal * 0.8f, 0.6f, out _) || !Nav.Sample(filter, floor - normal * 0.8f, 0.6f, out _))
                    continue;   // cupboards and hatches have a wall behind them
                bool blocked = false;
                foreach (Vector3 s in safe) if (Vector3.Distance(s, center) < SafeRadius) { blocked = true; break; }
                Module m = ModuleAt(center);
                if (blocked || (m != null && m.StartRoom)) continue;
                doors.Add(new Door { Hinge = h, Center = center, Normal = normal, Half = Mathf.Clamp(width.magnitude, 0.4f, 1.2f) });
            }
            return doors;
        }

        /// <summary>Nobody and nothing in the doorway, so the slam cannot crush or wedge anything.</summary>
        internal static bool Clear(Door d)
        {
            if (OtherNear(d.Center, d.Half + 0.55f, null)) return false;
            if (ValuableDirector.instance != null)
                foreach (ValuableObject v in ValuableDirector.instance.valuableList)
                    if (v != null && v.physGrabObject != null && Vector3.Distance(v.physGrabObject.centerPoint, d.Center) < d.Half + 0.5f)
                        return false;
            foreach (PhysGrabCart c in Object.FindObjectsByType<PhysGrabCart>(FindObjectsSortMode.None))
                if (PlayerUtil.FlatDist(c.transform.position, d.Center) < d.Half + 0.7f && Mathf.Abs(c.transform.position.y - d.Center.y) < 2f)
                    return false;
            return true;
        }

        /// <summary>Would this closed door stand between the two points?</summary>
        internal static bool Separates(Door d, Vector3 a, Vector3 b)
        {
            float sa = Vector3.Dot(a - d.Center, d.Normal), sb = Vector3.Dot(b - d.Center, d.Normal);
            if (sa * sb >= 0f) return false;
            return PlayerUtil.FlatDist(Vector3.Lerp(a, b, sa / (sa - sb)), d.Center) < d.Half + 0.3f;
        }

        /// <summary>The doors of the room her darling is in; null (with why) when it is not just the two of them.</summary>
        internal static List<Door> Room(PlayerAvatar darling, UnityEngine.AI.NavMeshQueryFilter filter, out string why)
        {
            why = null;
            Vector3 at = PlayerUtil.Pos(darling);
            Module room = ModuleAt(at);
            if (room == null) { why = "cannot tell which room this is"; return null; }
            if (room.StartRoom) { why = "the start room"; return null; }
            foreach (PlayerAvatar p in SemiFunc.PlayerGetAll())
                if (p != darling && PlayerUtil.Alive(p) && ModuleAt(PlayerUtil.Pos(p)) == room) { why = "someone else is in the room"; return null; }

            var doors = new List<Door>();
            foreach (Door d in Lockable(filter))
            {
                if (PlayerUtil.FlatDist(d.Center, at) > 14f || Mathf.Abs(d.Center.y - at.y) > 3f) continue;
                if (ModuleAt(d.Center + d.Normal * 0.7f) != room && ModuleAt(d.Center - d.Normal * 0.7f) != room) continue;
                if (OtherNear(d.Center, 2.5f, darling)) { why = "someone else is at a door"; return null; }
                doors.Add(d);
            }
            if (doors.Count == 0) { why = "no door to shut here"; return null; }
            return doors;
        }

        /// <summary>One door just ahead of her darling.</summary>
        internal static bool Ahead(PlayerAvatar darling, UnityEngine.AI.NavMeshQueryFilter filter, Vector3 heading, out Door best)
        {
            best = default(Door);
            Vector3 at = PlayerUtil.Pos(darling);
            float score = float.MinValue;
            foreach (Door d in Lockable(filter))
            {
                Vector3 to = d.Center - at;
                if (Mathf.Abs(to.y - 1.1f) > 1.6f) continue;
                to.y = 0f;
                float dist = to.magnitude, ahead = Vector3.Dot(heading, to.normalized);
                if (dist < 1.8f || dist > 9f || ahead < 0.2f || !Clear(d) || OtherNear(d.Center, 3.5f, darling)) continue;
                float s = ahead * 3f - dist * 0.3f;
                if (s <= score) continue;
                score = s;
                best = d;
            }
            return score > float.MinValue;
        }

        // ------------------------------------------------------------------ lock and release (host)
        internal static float Lock(List<Door> doors, PlayerAvatar darling)
        {
            float seconds = Mathf.Clamp(Random.Range(Cfg.LockMin.Value, Cfg.LockMax.Value), 3f, MaxSeconds);
            Active = true;
            _inside = darling;
            _until = Time.time + seconds;
            _completed = RoundDirector.instance != null ? RoundDirector.instance.extractionPointsCompleted : 0;
            Alive.Clear();
            foreach (PlayerAvatar p in SemiFunc.PlayerGetAll()) if (PlayerUtil.Alive(p)) Alive.Add(p);
            var rest = new List<Vector3>();
            foreach (Door d in doors) rest.Add(d.Hinge.restPosition);
            foreach (Door d in doors) LetGo(d.Hinge);
            _nextLetGo = Time.time + 1f;
            Kit.Info($"DOORS LOCKED: {doors.Count} for {seconds:0} s");
            Net.DoorLock(seconds, rest);
            return seconds;
        }

        private static void LetGo(PhysGrabHinge h)
        {
            PhysGrabObject o = h != null ? h.physGrabObject : null;
            if (o == null) return;
            int view = o.photonView != null ? o.photonView.ViewID : 0;
            foreach (PhysGrabber g in new List<PhysGrabber>(o.playerGrabbing))
                if (g != null && g.playerAvatar != null) Net.Release(PlayerUtil.ActorOf(g.playerAvatar), view);
        }

        /// <summary>Runs from the plugin, not from her, so it still works if she breaks or vanishes.</summary>
        internal static void HostTick()
        {
            if (!Active) return;
            string why = null;
            Brain brain = Director.Brain;
            if (Time.time >= _until) why = "time is up";
            else if (!LevelState.Playable()) why = "level over";
            else if (brain == null) why = "she is gone";
            else if (brain.Mood.Strikes >= 4) why = "she snapped";
            else if (Alive.Exists(p => !PlayerUtil.Alive(p))) why = "a player died or left";
            else if (RoundDirector.instance != null && (RoundDirector.instance.allExtractionPointsCompleted ||
                     RoundDirector.instance.extractionPointsCompleted != _completed)) why = "extraction";
            else if (_inside != null && EnemyNear(PlayerUtil.Pos(_inside), 9f)) why = "a monster is close";
            if (why != null) { Release(why); return; }

            if (Time.time < _nextLetGo) return;
            _nextLetGo = Time.time + 1f;
            foreach (DoorHold h in DoorHold.All) if (h != null) LetGo(h.Door);
        }

        internal static void Release(string why)
        {
            if (!Active) return;
            Active = false;
            _nextAllowed = Time.time + Cfg.LockCooldown.Value;
            Kit.Info("DOORS RELEASED: " + why);
            Net.DoorUnlock(why);
            OpenLocal();   // events are dropped outside a level
        }

        /// <summary>Everyone: hold the doors whose closed positions the host named.</summary>
        internal static void HoldLocal(float seconds, List<Vector3> rest)
        {
            int held = 0;
            foreach (PhysGrabHinge h in Object.FindObjectsByType<PhysGrabHinge>(FindObjectsSortMode.None))
                if (rest.Exists(p => Vector3.Distance(p, h.restPosition) < 0.3f)) { DoorHold.Add(h, seconds); held++; }
            Kit.Info($"holding {held}/{rest.Count} doors shut for {seconds:0} s");
        }

        internal static void OpenLocal()
        {
            for (int i = DoorHold.All.Count - 1; i >= 0; i--)
                if (DoorHold.All[i] != null) Object.Destroy(DoorHold.All[i]);
        }

        internal static void Reset()
        {
            Active = false;
            _nextAllowed = 0f;
            Alive.Clear();
            OpenLocal();
        }
    }
}
