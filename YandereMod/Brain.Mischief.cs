using System.Collections.Generic;
using RepoModKit;
using UnityEngine;
using UnityEngine.AI;

namespace YandereMod
{
    /// <summary>The mischief director: picks a prank for her mood (never the same twice running) and acts it out.</summary>
    internal sealed partial class Brain
    {
        private enum Prank { DropTrap, Trampoline, Slip, Shove, Steal, Slap, Flashlight, Lights, Door, Lure, Jumpscare, FakeLead, CartToss, Nudge, Throw, LockDoor, LockIn,
            BackHug, Drag, Ambush, FakeSweet, ShoulderTap, PhantomSteps, Helium, Poltergeist, MadeYouLook, Popper, BalloonTie }

        private static readonly Prank[] Petty =
            { Prank.DropTrap, Prank.Slip, Prank.Steal, Prank.Flashlight, Prank.Lights, Prank.Door, Prank.Jumpscare, Prank.Nudge, Prank.LockDoor, Prank.LockIn,
              Prank.BackHug, Prank.Ambush, Prank.FakeSweet, Prank.ShoulderTap, Prank.PhantomSteps, Prank.Helium, Prank.Poltergeist,
              Prank.MadeYouLook, Prank.Popper, Prank.BalloonTie };
        private static readonly Prank[] Nasty =
            { Prank.Trampoline, Prank.Shove, Prank.Slap, Prank.Lure, Prank.FakeLead, Prank.CartToss, Prank.Throw, Prank.Drag };

        /// <summary>A prank in progress; Step returns true when it is over.</summary>
        private sealed class Job { public string Doing; public System.Func<float, bool> Step; public System.Action End; public bool Sticky; }

        private Job _job;
        private Prank? _lastPrank;
        private float _nextMischief, _armsUntil, _lookUntil, _nextTrack;
        private Vector3 _lookAt, _herLast, _herVelocity;
        private bool _forced, _armsOut;
        private int _forceIndex;
        private PhysGrabObject _stolen;
        private PlayerAvatar _stolenFrom;
        private readonly HashSet<int> _quietTraps = new HashSet<int>();   // already talked about: no line when they go off
        private float _stolenAt;

        private bool PrankMood => Mood.Strikes < 4 && (_forced || Mood.Strikes >= 2);

        private void LookAt(Vector3 p) { _lookAt = p; _lookUntil = Time.time + 0.3f; }
        private void Arms(float seconds) { _armsUntil = Time.time + seconds; _armsOut = true; }
        private void EndJob() { _job?.End?.Invoke(); _job = null; _nextMischief = Mathf.Max(_nextMischief, Time.time + 8f); }

        private void StartJob(string doing, System.Func<float, bool> step, bool sticky = false)
        {
            _job?.End?.Invoke();   // one job may hand over to the next (a lure turning into a drag)
            _job = new Job { Doing = doing, Step = step, Sticky = sticky };
            Go(S.Prank, doing);
        }

        private void PrankTick(float now)
        {
            if (_job == null) { Go(S.Follow, "no job"); return; }
            if (!PlayerUtil.Alive(_her) || Mood.Strikes >= 4 || (!_job.Sticky && !PrankMood)) { DropErrand("prank cancelled"); return; }
            Job job = _job;
            if (job.Step(now) && _job == job) Go(S.Follow, "prank done");
        }

        // ------------------------------------------------------------------ director
        private void Mischief(float now)
        {
            if (!Cfg.Mischief.Value || Mood.Strikes < 2 || Mood.Strikes > 3 || now < _nextMischief || now < _sweetUntil) return;
            if (!PlayerUtil.Alive(_her) || _her.isTumbling) return;

            var bag = new List<Prank>(Petty);
            if (Mood.Strikes == 3)
            {
                bag.AddRange(Nasty);
                bag.AddRange(Nasty);
                // near a drop or with something in hand: a shove is extra tempting
                if (HeldBy(_her) != null || (ShoveDirection(PlayerUtil.Pos(_her), Nav.ViewForward(_her), 100, out _, out bool ledge) && ledge))
                { bag.Add(Prank.Shove); bag.Add(Prank.Shove); bag.Add(Prank.Shove); }
            }
            var tried = new HashSet<Prank>();
            if (_lastPrank.HasValue) tried.Add(_lastPrank.Value);
            while (bag.Count > 0)
            {
                Prank k = bag[Random.Range(0, bag.Count)];
                bag.RemoveAll(x => x == k);
                if (tried.Add(k) && TryPrank(k)) return;
            }
            _nextMischief = now + 8f;
        }

        private bool TryPrank(Prank k)
        {
            bool ok;
            switch (k)
            {
                case Prank.DropTrap: ok = RigTrap(TrapType.Drop); break;
                case Prank.Trampoline: ok = RigTrap(TrapType.Pad); break;
                case Prank.Slip: ok = RigTrap(TrapType.Slip); break;
                case Prank.Shove: ok = Shove(); break;
                case Prank.Steal: ok = Steal(); break;
                case Prank.Slap: ok = Slap(); break;
                case Prank.Flashlight: ok = SwitchOff(); break;
                case Prank.Lights: ok = FlickerLights(); break;
                case Prank.Door: ok = DoorInFace(); break;
                case Prank.Lure: ok = Lure(); break;
                case Prank.Jumpscare: ok = Jumpscare(); break;
                case Prank.FakeLead: ok = FakeLead(); break;
                case Prank.CartToss: ok = CartToss(); break;
                case Prank.Nudge: ok = StartNudge(); break;
                case Prank.LockDoor: ok = LockDoor(); break;
                case Prank.LockIn: ok = LockIn(); break;
                case Prank.BackHug: ok = BackHug(); break;
                case Prank.Drag: ok = Drag(); break;
                case Prank.Ambush: ok = Ambush(); break;
                case Prank.FakeSweet: ok = FakeSweet(); break;
                case Prank.ShoulderTap: ok = ShoulderTap(); break;
                case Prank.PhantomSteps: ok = PhantomSteps(); break;
                case Prank.Helium: ok = Helium(); break;
                case Prank.Poltergeist: ok = Poltergeist(); break;
                case Prank.MadeYouLook: ok = MadeYouLook(); break;
                case Prank.Popper: ok = Popper(); break;
                case Prank.BalloonTie: ok = BalloonTie(); break;
                default: ok = StartThrow(); break;
            }
            if (!ok) { Kit.Info($"prank {k}: not possible right now"); return false; }
            _lastPrank = k;
            float gap = Cfg.MischiefCooldown.Value * (Mood.Strikes >= 3 ? 0.7f : 1f) * Random.Range(0.8f, 1.3f);
            _nextMischief = Time.time + gap;
            Kit.Info($"prank {k} started on {Director.Name(_her)} (next in {gap:0} s or more)");
            return true;
        }

        internal void DebugPrank()
        {
            if (!DebugReady()) return;
            int count = System.Enum.GetValues(typeof(Prank)).Length;
            for (int i = 0; i < count; i++)
            {
                _forced = true;
                bool ok = TryPrank((Prank)(_forceIndex++ % count));
                if (!ok || _state == S.Follow) _forced = false;
                if (ok) return;
            }
            Kit.Info("F6: no prank is possible here");
        }

        internal void DebugDropTrap() => DebugDo(Prank.DropTrap);
        internal void DebugFakeSweet() => DebugDo(Prank.FakeSweet);
        internal void DebugAmbush() => DebugDo(Prank.Ambush);
        internal void DebugHug() => DebugDo(Prank.BackHug);
        internal void DebugDrag() => DebugDo(Prank.Drag);

        private void DebugDo(Prank k)
        {
            if (!DebugReady()) return;
            _forced = true;
            if (!TryPrank(k) || _state == S.Follow) _forced = false;
        }

        private bool DebugReady()
        {
            if (Mood.Strikes >= 4) { Kit.Info("debug prank: not while she is snapped"); return false; }
            if (_her == null) Imprint(SemiFunc.PlayerAvatarLocal(), "debug key");
            if (_state != S.Follow) DropErrand("debug prank");
            return _state == S.Follow && PlayerUtil.Alive(_her);
        }

        /// <summary>The giggle a prank earns, a moment later.</summary>
        private void Gloat(float delay)
        {
            Later(delay, () =>
            {
                if (Mood.Strikes < 4) React(Feel.Gloat);
            });
        }

        internal void OnTrapResult(int id, string label, PlayerAvatar victim, bool hit)
        {
            Kit.Info($"trap {label}: {(hit ? "got" : "missed")} {Director.Name(victim)}");
            if (Mood.Strikes >= 4) return;
            // she is meant to be watching
            if (PlayerUtil.Alive(victim) && Vector3.Distance(transform.position, PlayerUtil.Pos(victim)) > 14f && _state != S.CarryLoot &&
                (_job == null || !_job.Sticky))
                TeleportNear(victim, 3.5f, 7f, "watching her trap", true);
            if (_state == S.Follow && PlayerUtil.Alive(_her))
            {
                float linger = 0f;
                StartJob("watching the result of your trap", now => Watched(now, ref linger), true);
            }
            if (_quietTraps.Contains(id)) return;
            if (hit) Gloat(1.3f);
            else Later(0.8f, () => { if (Mood.Strikes < 4) React(Feel.Miss); });
        }

        // ------------------------------------------------------------------ helpers
        private void TrackDarling()
        {
            if (_her == null || Time.time < _nextTrack) return;
            Vector3 p = PlayerUtil.Pos(_her);
            float dt = Time.time - _nextTrack + 0.25f;
            Vector3 v = (p - _herLast) / Mathf.Max(0.25f, dt);
            v.y = 0f;
            if (v.magnitude < 12f) _herVelocity = Vector3.Lerp(_herVelocity, v, 0.6f);
            _herLast = p;
            _nextTrack = Time.time + 0.25f;
        }

        /// <summary>Which way her darling is probably going.</summary>
        private Vector3 Heading() => _herVelocity.magnitude > 0.8f ? _herVelocity.normalized : Nav.ViewForward(_her);

        /// <summary>Close enough to prank in person; otherwise slip over there unseen.</summary>
        private bool EnsureNear(float max)
        {
            Vector3 p = PlayerUtil.Pos(_her);
            if (Vector3.Distance(transform.position, p) <= max && Mathf.Abs(p.y - transform.position.y) < 3f) return true;
            return TeleportNear(_her, 4f, Mathf.Max(6f, max - 2f), "sneaking up", !_forced);
        }

        private float Flat(Vector3 p) => PlayerUtil.FlatDist(transform.position, p);

        private PhysGrabObject HeldBy(PlayerAvatar p)
        {
            if (ValuableDirector.instance == null || p == null) return null;
            foreach (ValuableObject v in ValuableDirector.instance.valuableList)
            {
                if (v == null || v.physGrabObject == null || v.physGrabObject.dead) continue;
                foreach (PhysGrabber g in v.physGrabObject.playerGrabbing)
                    if (g != null && g.playerAvatar == p) return v.physGrabObject;
            }
            return null;
        }

        private static int ViewId(PhysGrabObject o) => o.photonView != null ? o.photonView.ViewID : 0;

        private void MakeThemLetGo(PhysGrabObject o)
        {
            foreach (PhysGrabber g in new List<PhysGrabber>(o.playerGrabbing))
                if (g != null && g.playerAvatar != null) Net.Release(PlayerUtil.ActorOf(g.playerAvatar), ViewId(o));
        }

        // ------------------------------------------------------------------ traps
        private struct Spot { public Vector3 floor; public float yaw, width, ceiling; public bool passage; }

        private bool FindTrapSpot(TrapType type, out Spot best)
        {
            best = default(Spot);
            Vector3 me = PlayerUtil.Pos(_her);
            if (!Nav.Sample(_filter, me, 2f, out Vector3 start)) return false;
            Vector3 heading = Heading();

            var candidates = new List<(Vector3 pos, float bonus, bool doorway)>();
            if (LevelGenerator.Instance != null)
                foreach (LevelPoint lp in LevelGenerator.Instance.LevelPathPoints)
                    if (lp != null) candidates.Add((lp.transform.position, lp.ModuleConnect && type == TrapType.Drop ? 1.5f : 0f, lp.ModuleConnect));
            if (type == TrapType.Drop)
                foreach (PhysGrabHinge h in FindObjectsByType<PhysGrabHinge>(FindObjectsSortMode.None))
                    if (IsDoor(h)) candidates.Add((h.physGrabObject.centerPoint, 1.5f, true));
            foreach (Vector3 p in Route(start, me + heading * 16f)) candidates.Add((p, 0.8f, false));

            float bestScore = float.MinValue;
            var path = new NavMeshPath();
            foreach (var c in candidates)
            {
                float d = PlayerUtil.FlatDist(c.pos, me);
                if (d < 3.5f || d > 22f || Mathf.Abs(c.pos.y - me.y) > 3f) continue;
                if (!Nav.Sample(_filter, Ground.FloorPoint(c.pos, 0.9f, 3.5f), 0.9f, out Vector3 floor)) continue;
                if (Mathf.Abs(floor.y - me.y) > 2.5f || Traps.Near(floor, 4f)) continue;
                bool passage = Nav.Passage(floor, out float yaw, out float width);
                float ceiling = Nav.Ceiling(floor);
                if (type == TrapType.Drop && (ceiling < 2.1f || (!passage && !c.doorway))) continue;
                if (!NavMesh.CalculatePath(start, floor, _filter, path) || path.status != NavMeshPathStatus.PathComplete) continue;
                Vector3 to = floor - me; to.y = 0f;
                float score = c.bonus + (passage ? 1f : 0f) + Vector3.Dot(heading, to.normalized) * 1.5f - Mathf.Abs(d - 8f) / 8f + Random.value * 0.5f;
                if (!Nav.Seen(floor)) score += 0.8f;
                if (score <= bestScore) continue;
                bestScore = score;
                best = new Spot { floor = floor, yaw = yaw, width = width, ceiling = ceiling, passage = passage };
            }
            return bestScore > float.MinValue;
        }

        /// <summary>Points along the walk from here towards there.</summary>
        private List<Vector3> Route(Vector3 from, Vector3 towards)
        {
            var points = new List<Vector3>();
            var path = new NavMeshPath();
            if (!Nav.Sample(_filter, towards, 5f, out Vector3 goal) || !NavMesh.CalculatePath(from, goal, _filter, path)) return points;
            Vector3[] c = path.corners;
            float walked = 0f, next = 3.5f;
            for (int i = 1; i < c.Length && next < 22f; i++)
            {
                float len = Vector3.Distance(c[i - 1], c[i]);
                while (walked + len >= next && next < 22f)
                {
                    points.Add(Vector3.Lerp(c[i - 1], c[i], (next - walked) / Mathf.Max(0.01f, len)));
                    next += 1.2f;
                }
                walked += len;
            }
            return points;
        }

        private static int PlaceTrap(TrapType type, Spot spot)
        {
            int variant = type == TrapType.Drop ? Random.Range(0, 3) : type == TrapType.Slip ? (spot.passage ? 1 : 0) : 0;
            float size = type == TrapType.Drop ? Mathf.Clamp(spot.ceiling - 0.45f, 1.8f, 2.5f) : Mathf.Clamp(spot.width, 1f, 2.8f);
            return Traps.Place(type, variant, spot.floor, spot.yaw, size);
        }

        /// <summary>After her trap goes off she stays put, watching, long enough to say her piece.</summary>
        private bool Watched(float now, ref float linger)
        {
            if (linger <= 0f) linger = now + 4.5f;
            Hold();
            LookAt(PlayerUtil.Pos(_her));
            return now > linger;
        }

        private bool RigTrap(TrapType type)
        {
            if (Traps.Armed >= Cfg.MaxTraps.Value) { Kit.Info($"already {Traps.Armed} traps waiting"); return false; }
            if (!FindTrapSpot(type, out Spot spot)) return false;
            if (!Nav.SpotNear(_filter, spot.floor, 0.8f, 1.6f, false, out Vector3 stand)) stand = spot.floor;
            // she has to be able to get there: far away or cut off means slipping over unseen
            var path = new NavMeshPath();
            if (Flat(stand) > 14f || !NavMesh.CalculatePath(transform.position, stand, _filter, path) || path.status != NavMeshPathStatus.PathComplete)
            {
                if (!_forced && Nav.Seen(stand)) return false;
                TeleportTo(stand, "off to rig a trap");
            }

            int phase = 0, id = 0;
            float until = Time.time + 10f, linger = 0f;
            Vector3 watch = stand;
            StartJob("rigging a trap for your darling", now =>
            {
                if (phase == 0)
                {
                    Sneak();
                    MoveTo(stand, Flat(stand) > 5f ? Cfg.RunSpeed.Value : Cfg.FollowSpeed.Value, 0.4f);
                    if (Flat(stand) < 1.1f) { phase = 1; until = now + 1.8f; }
                    else if (now > until)
                    {
                        if (!_forced && Nav.Seen(stand)) return true;
                        TeleportTo(stand, "rigging");
                        phase = 1; until = now + 1.8f;
                    }
                }
                else if (phase == 1)
                {
                    Hold();
                    LookAt(spot.floor);
                    if (type == TrapType.Drop) Arms(0.2f);
                    if (now < until) return false;
                    id = PlaceTrap(type, spot);
                    Kit.Info($"trap {id} rigged at {spot.floor}, {PlayerUtil.FlatDist(spot.floor, PlayerUtil.Pos(_her)):0.0} m from her darling");
                    if (!Nav.SpotNear(_filter, spot.floor, 4f, 7f, false, out watch) || !Nav.Clear(watch + Vector3.up * 1.2f, spot.floor + Vector3.up * 1.2f))
                        watch = stand;
                    phase = 2; until = now + 25f;
                }
                else
                {
                    // stand by and watch
                    if (!Traps.IsArmed(id)) return Watched(now, ref linger);
                    if (Flat(watch) > 0.8f) MoveTo(watch, Cfg.FollowSpeed.Value, 0.4f);
                    else { Hold(); LookAt(PlayerUtil.Pos(_her)); }
                    return now > until || PlayerUtil.FlatDist(PlayerUtil.Pos(_her), spot.floor) > 24f;
                }
                return false;
            });
            return true;
        }

        private bool FakeLead()
        {
            if (Traps.Armed >= Cfg.MaxTraps.Value || LevelGenerator.Instance == null) return false;
            Vector3 me = PlayerUtil.Pos(_her);
            if (!Nav.Sample(_filter, me, 2f, out Vector3 start)) return false;
            List<LevelPoint> points = LevelGenerator.Instance.LevelPathPoints;
            var path = new NavMeshPath();
            for (int i = 0; i < 25 && points.Count > 0; i++)
            {
                LevelPoint lp = points[Random.Range(0, points.Count)];
                if (lp == null) continue;
                float d = PlayerUtil.FlatDist(lp.transform.position, me);
                if (d < 9f || d > 24f || !Nav.Sample(_filter, lp.transform.position, 1.5f, out Vector3 goal)) continue;
                if (!NavMesh.CalculatePath(start, goal, _filter, path) || path.status != NavMeshPathStatus.PathComplete) continue;
                List<Vector3> route = Route(start, goal);
                if (route.Count < 3) continue;
                Vector3 at = route[route.Count - 2];
                if (PlayerUtil.FlatDist(at, me) < 4f || !Nav.Sample(_filter, Ground.FloorPoint(at), 0.9f, out Vector3 floor)) continue;
                if (Traps.Near(floor, 4f) || (!_forced && Nav.Seen(floor))) continue;

                bool passage = Nav.Passage(floor, out float yaw, out float width);
                var spot = new Spot { floor = floor, yaw = yaw, width = width, ceiling = Nav.Ceiling(floor), passage = passage };
                int id = PlaceTrap(Random.value < 0.5f ? TrapType.Pad : TrapType.Slip, spot);
                if (Flat(goal) > 8f && !Nav.Seen(goal)) TeleportTo(goal, "waiting past her trap");
                _quietTraps.Add(id);   // the call below is this prank's one line
                float until = Time.time + 45f, linger = 0f;
                StartJob("leading your darling into a trap with a fake loot find", now =>
                {
                    if (!Traps.IsArmed(id)) return Watched(now, ref linger);
                    if (Flat(goal) > 1.2f) MoveTo(goal, Cfg.RunSpeed.Value, 0.6f);
                    else
                    {
                        Hold();
                        LookAt(PlayerUtil.Pos(_her));
                    }
                    return now > until;
                });
                React(Feel.Beckon);
                return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ hands-on pranks
        private bool ShoveDirection(Vector3 feet, Vector3 forward, int health, out Vector3 dir, out bool ledge)
        {
            dir = forward; ledge = false;
            foreach (float angle in new[] { 0f, 40f, -40f, 90f, -90f, 180f })
            {
                Vector3 d = Quaternion.AngleAxis(angle, Vector3.up) * forward;
                float worst = 0f;
                for (float r = 1.5f; r <= 4.5f; r += 1.5f)
                {
                    Vector3 probe = feet + d * r + Vector3.up;
                    if (Nav.Open(feet + Vector3.up, d, r) < r - 0.05f) break;   // a wall stops them first
                    float drop = Ground.Ray(probe, 10f, out RaycastHit hit, transform) ? feet.y - hit.point.y : 99f;
                    worst = Mathf.Max(worst, drop);
                }
                if (worst > 4.5f || (worst > 1.2f && health <= 25)) continue;   // never into a pit or a deadly fall
                dir = d;
                ledge = worst > 1.2f;
                return true;
            }
            return false;
        }

        private bool Shove()
        {
            if (!EnsureNear(12f)) return false;
            float until = Time.time + 18f;
            StartJob("sneaking up behind your darling to shove them", now =>
            {
                Vector3 p = PlayerUtil.Pos(_her);
                Vector3 view = Nav.ViewForward(_her);
                Vector3 to = transform.position - p; to.y = 0f;
                bool behind = Vector3.Dot(view, to.normalized) < 0.1f;
                if (to.magnitude < 1.5f && Mathf.Abs(p.y - transform.position.y) < 1.5f && behind &&
                    Nav.Clear(transform.position + Vector3.up, p + Vector3.up))
                {
                    int health = _her.playerHealth != null ? _her.playerHealth.health : 0;
                    if (!ShoveDirection(p, view, health, out Vector3 dir, out bool ledge)) return true;
                    Arms(0.7f);
                    LookAt(p);
                    Net.Prank(PlayerUtil.ActorOf(_her), dir * 7f + Vector3.up * 2.5f, 3, 1.5f, 6f, p + Vector3.up);
                    Kit.Info($"shoved {Director.Name(_her)}{(ledge ? " off a ledge" : "")}");
                    Gloat(1.2f);
                    return true;
                }
                // circle round to their back
                Vector3 goal = p - view * (behind ? 0.7f : 2f);
                Sneak();
                MoveTo(Nav.Sample(_filter, goal, 1f, out Vector3 g) ? g : p, to.magnitude > 5f ? Cfg.RunSpeed.Value : Cfg.FollowSpeed.Value, 0.2f);
                return now > until;
            });
            return true;
        }

        private bool Slap()
        {
            PhysGrabObject item = HeldBy(_her);
            if (item == null || !EnsureNear(10f)) return false;
            float until = Time.time + 12f, hitAt = 0f;
            StartJob("about to slap the valuable out of your darling's grip", now =>
            {
                if (item == null || item.dead) return true;
                Vector3 p = PlayerUtil.Pos(_her);
                if (hitAt == 0f)
                {
                    if (HeldBy(_her) != item || now > until) return true;
                    MoveTo(p, Cfg.RunSpeed.Value, 0.8f);
                    if (Flat(p) > 1.9f || Mathf.Abs(p.y - transform.position.y) > 1.8f) return false;
                    Arms(0.6f);
                    MakeThemLetGo(item);
                    Shield(item, 2.5f);
                    hitAt = now + 0.35f;
                    return false;
                }
                Hold();
                LookAt(p);
                if (now < hitAt) return false;
                if (item.playerGrabbing.Count > 0) { Kit.Info("slap: could not knock it out of their hands"); return true; }
                Vector3 side = Vector3.Cross(Vector3.up, p - transform.position).normalized * (Random.value < 0.5f ? 1f : -1f);
                item.rb.WakeUp();
                item.rb.linearVelocity = side * 3.5f + Vector3.up * 2f;
                _protect[item] = now + 2.5f;   // the mischief is the drop, not the lost money
                Kit.Info($"slapped {item.name} out of {Director.Name(_her)}'s grip");
                Gloat(0.5f);
                return true;
            });
            return true;
        }

        private bool Stealable(ValuableObject v, PhysGrabObject o)
        {
            if (o == null || o.dead || o.rb == null || !o.gameObject.activeInHierarchy || o.rb.mass > Cfg.MaxStealMass.Value) return false;
            RoomVolumeCheck room = v.roomVolumeCheck;
            if (room != null && (room.inTruck || room.inExtractionPoint)) return false;
            return !_skip.TryGetValue(o, out float until) || Time.time >= until;
        }

        private PhysGrabObject LootToSteal()
        {
            if (ValuableDirector.instance == null) return null;
            PhysGrabObject held = HeldBy(_her);
            if (held != null)
            {
                ValuableObject v = held.GetComponent<ValuableObject>();
                if (v != null && Stealable(v, held)) return held;
            }
            // otherwise the most precious thing in a nearby cart
            PhysGrabObject best = null;
            float value = 0f;
            Vector3 me = PlayerUtil.Pos(_her);
            foreach (ValuableObject v in ValuableDirector.instance.valuableList)
            {
                if (v == null) continue;
                PhysGrabObject o = v.physGrabObject;
                if (!Stealable(v, o) || o.playerGrabbing.Count > 0 || o.impactDetector == null || !o.impactDetector.inCart) continue;
                if (Vector3.Distance(o.transform.position, me) > 15f || v.dollarValueCurrent <= value) continue;
                best = o;
                value = v.dollarValueCurrent;
            }
            return best;
        }

        private bool Steal()
        {
            if (_stolen != null && Time.time - _stolenAt < 180f) return false;   // one hostage at a time
            PhysGrabObject item = LootToSteal();
            if (item == null || !EnsureNear(14f)) return false;
            int phase = 0, tries = 0;
            float until = Time.time + 14f;
            Vector3 hide = transform.position;
            StartJob("stealing a valuable from your darling to hide it", now =>
            {
                if (item == null || item.dead) return true;
                if (phase == 0)
                {
                    Vector3 p = item.transform.position;
                    MoveTo(p, Cfg.RunSpeed.Value, 0.6f);
                    if (now > until) return true;
                    if (Flat(p) > 1.8f || Mathf.Abs(p.y - transform.position.y) > 2.2f) return false;
                    Arms(0.5f);
                    MakeThemLetGo(item);
                    phase = 1; until = now + 0.55f;
                }
                else if (phase == 1)
                {
                    Hold();
                    if (now < until) return false;
                    if (item.playerGrabbing.Count > 0)
                    {
                        if (++tries > 2) { Kit.Info("steal: could not pull it out of their hands"); return true; }
                        MakeThemLetGo(item);
                        until = now + 0.55f;
                        return false;
                    }
                    PickUp(item);
                    _stolen = item;
                    _stolenFrom = _her;
                    _stolenAt = now;
                    Vector3 me = PlayerUtil.Pos(_her);
                    if (!Nav.SpotNear(_filter, me, 13f, 26f, true, out hide) && !PickRoamGoal(out hide)) hide = transform.position;
                    Show.Act(null, null, "giggle");
                    phase = 2; until = now + 22f;
                }
                else
                {
                    if (_held != item) return true;
                    MoveTo(hide, Cfg.RunSpeed.Value, 0.8f);
                    if (Flat(hide) > 1.5f && now < until) return false;
                    Vector3 feet = transform.position + transform.forward * 0.6f;
                    feet = Ground.Ray(feet + Vector3.up, 4f, out RaycastHit hit, transform) ? hit.point : transform.position;
                    PutDown(item, feet, "hidden");
                    Kit.Info($"stolen {item.name} hidden at {feet}; a compliment gets it back");
                    return true;
                }
                return false;
            });
            return true;
        }

        private void PutDown(PhysGrabObject o, Vector3 floor, string why)
        {
            if (_held == o) Release(why, true);
            _protect[o] = Time.time + 2.5f;
            o.Teleport(floor + Vector3.up * (Mathf.Clamp(o.boundingBox.y * 0.5f, 0.05f, 0.6f) + 0.1f), o.transform.rotation);
            if (o.rb != null) { o.rb.linearVelocity = Vector3.zero; o.rb.angularVelocity = Vector3.zero; }
        }

        /// <summary>Found it themselves: she takes that personally.</summary>
        private void CheckStolen()
        {
            if (ReferenceEquals(_stolen, null) || (_stolen != null && (_stolen == _held || _stolen.playerGrabbing.Count == 0))) return;
            PhysGrabObject o = _stolen;
            _stolen = null;
            Kit.Info("the stolen valuable has been found or is gone");
            PlayerAvatar thief = o != null && o.playerGrabbing.Count > 0 && o.playerGrabbing[0] != null ? o.playerGrabbing[0].playerAvatar : null;
            if (thief != null) Offence(thief, "took back what she stole");
        }

        /// <summary>Sweet talk gets the stolen thing back.</summary>
        private bool GiveBack(PlayerAvatar sweetTalker)
        {
            PhysGrabObject item = _stolen;
            if (item == null || item.dead) { _stolen = null; return false; }
            PlayerAvatar owner = PlayerUtil.Alive(_stolenFrom) ? _stolenFrom : sweetTalker;
            _stolen = null;
            if (item.playerGrabbing.Count > 0) return false;   // they already have it
            if (_held == item) DropErrand("giving it back");
            Vector3 me = PlayerUtil.Pos(owner);
            Vector3 feet = me + Nav.ViewForward(owner) * 0.9f;
            feet = Ground.Ray(feet + Vector3.up, 4f, out RaycastHit hit, transform) ? hit.point : me;
            PutDown(item, feet, "given back");
            Kit.Info($"gave {item.name} back to {Director.Name(owner)} after sweet talk");
            return true;
        }

        private bool SwitchOff()
        {
            if (_her.flashlightController == null || !_her.flashlightController.LightActive || !EnsureNear(16f)) return false;
            Net.Flashlight(PlayerUtil.ActorOf(_her), Cfg.FlashlightOff.Value);
            Kit.Info($"switched off {Director.Name(_her)}'s flashlight");
            Gloat(1.2f);
            return true;
        }

        private bool FlickerLights()
        {
            Vector3 me = PlayerUtil.Pos(_her);
            bool any = false;
            if (LightManager.instance != null)
                foreach (PropLight p in LightManager.instance.propLights)
                    if (p != null && p.lightComponent != null && p.lightComponent.enabled && Vector3.Distance(p.transform.position, me) < 9f) { any = true; break; }
            if (!any || !EnsureNear(16f)) return false;
            Net.Lights(me, 10f, 5f);
            Kit.Info($"flickering the lights around {Director.Name(_her)}");
            Gloat(1.5f);
            return true;
        }

        private static bool IsDoor(PhysGrabHinge h) =>
            h != null && !h.broken && !h.dead && h.physGrabObject != null && h.physGrabObject.rb != null && h.physGrabObject.boundingBox.y > 1.5f;

        private bool DoorInFace()
        {
            Vector3 me = PlayerUtil.Pos(_her);
            Vector3 view = Nav.ViewForward(_her);
            PhysGrabHinge door = null;
            float best = 6f;
            foreach (PhysGrabHinge h in FindObjectsByType<PhysGrabHinge>(FindObjectsSortMode.None))
            {
                if (!IsDoor(h) || h.physGrabObject.playerGrabbing.Count > 0 || DoorLock.IsHeld(h)) continue;
                Vector3 to = h.physGrabObject.centerPoint - me;
                if (Mathf.Abs(to.y) > 2.2f) continue;
                to.y = 0f;
                float d = to.magnitude - Vector3.Dot(view, to.normalized);   // rather one they are looking at
                if (d < best) { best = d; door = h; }
            }
            if (door == null || !EnsureNear(16f)) return false;

            PhysGrabObject o = door.physGrabObject;
            (door.restRotation * Quaternion.Inverse(o.rb.rotation)).ToAngleAxis(out float angle, out Vector3 axis);
            if (angle > 180f) { angle = 360f - angle; axis = -axis; }
            bool closed = door.closed || angle < 8f;
            float sign;
            if (closed)
            {
                // fling it open at them
                door.OpenImpulse();
                door.closed = false;
                door.closing = false;
                door.closeDisableTimer = 2f;
                Vector3 pivot = door.hingePoint != null ? door.hingePoint.position : door.transform.position;
                sign = Vector3.Dot(Vector3.Cross(Vector3.up, o.centerPoint - pivot), me - o.centerPoint) >= 0f ? 1f : -1f;
            }
            else sign = Mathf.Sign(Vector3.Dot(axis, Vector3.up));
            o.rb.WakeUp();
            o.rb.angularVelocity = Vector3.up * (sign * (closed ? 6f : 8f));

            Vector3 away = me - o.centerPoint; away.y = 0f;
            if (away.magnitude < 1.4f)
                Net.Prank(PlayerUtil.ActorOf(_her), away.normalized * 4f + Vector3.up * 2f, 4, 1.2f, 4f, me + Vector3.up);
            string what = closed ? "flung a door open" : "slammed a door";
            Kit.Info($"{what} by {Director.Name(_her)} ({away.magnitude:0.0} m, angle was {angle:0})");
            Show.Once("stomp");
            Gloat(1f);
            return true;
        }

        private bool Lure()
        {
            bool any = false;
            if (EnemyDirector.instance != null)
                foreach (EnemyParent ep in EnemyDirector.instance.enemiesSpawned)
                    if (ep != null && ep.Spawned && ep.Enemy != null && ep.Enemy.CurrentState != EnemyState.Despawn) { any = true; break; }
            if (!any || !EnsureNear(16f)) return false;
            Vector3 me = PlayerUtil.Pos(_her);
            SemiFunc.EnemyInvestigate(me, 40f, false);
            Net.Sound("knife_hit", transform.position + Vector3.up, 40f);
            Net.Sound("bonk", transform.position + Vector3.up, 40f);
            Kit.Info($"made a racket to lure monsters to {Director.Name(_her)}");
            Show.Once("beckon");
            Gloat(0.8f);
            return true;
        }

        private bool Jumpscare()
        {
            Vector3 p = PlayerUtil.Pos(_her);
            Vector3 view = Nav.ViewForward(_her);
            float first = Random.value < 0.5f ? 1f : -1f;
            foreach (float side in new[] { first, -first })
            {
                Vector3 want = p + view * (side * 1f);
                if (!Nav.Sample(_filter, want, 0.5f, out Vector3 spot) || Mathf.Abs(spot.y - p.y) > 0.7f) continue;
                if (!Nav.Clear(Nav.Head(_her), spot + Vector3.up * 1.35f)) continue;
                TeleportTo(spot, side > 0f ? "jumpscare, in their face" : "jumpscare, behind them");
                Vector3 look = p - spot; look.y = 0f;
                if (look.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(look);
                Net.Jumpscare(PlayerUtil.ActorOf(_her));
                Show.Act("head_tilt", Emotes.Exclaim, "scream_laugh");
                float until = Time.time + 2.5f;
                StartJob("jumpscaring your darling", now =>
                {
                    Hold();
                    LookAt(PlayerUtil.Pos(_her));
                    return now > until;
                });
                return true;
            }
            return false;
        }

        private bool CartToss()
        {
            Vector3 me = PlayerUtil.Pos(_her);
            PhysGrabCart cart = null;
            float best = 15f;
            foreach (PhysGrabCart c in FindObjectsByType<PhysGrabCart>(FindObjectsSortMode.None))
            {
                PhysGrabObject o = c.physGrabObject;
                if (o == null || o.rb == null || o.playerGrabbing.Count > 0 || c.cartBeingPulled) continue;
                RoomVolumeCheck room = o.roomVolumeCheck;
                if (room != null && (room.inTruck || room.inExtractionPoint)) continue;
                float d = Vector3.Distance(c.transform.position, me);
                if (d < best) { best = d; cart = c; }
            }
            if (cart == null || !EnsureNear(16f)) return false;
            float until = Time.time + 14f;
            StartJob("about to send the cart flying", now =>
            {
                if (cart == null || cart.physGrabObject == null || cart.physGrabObject.playerGrabbing.Count > 0 || now > until) return true;
                Vector3 at = cart.transform.position;
                MoveTo(at, Cfg.RunSpeed.Value, 1f);
                if (Flat(at) > 2.2f) return false;
                Vector3 away = at - PlayerUtil.Pos(_her); away.y = 0f;
                if (away.sqrMagnitude < 0.01f) away = transform.forward;
                foreach (PhysGrabObject item in cart.itemsInCart)
                    if (item != null) _protect[item] = now + 4f;
                Arms(0.7f);
                LookAt(at);
                Rigidbody rb = cart.physGrabObject.rb;
                rb.WakeUp();
                rb.linearVelocity = away.normalized * 4.5f + Vector3.up * 2f;
                rb.angularVelocity = Random.onUnitSphere * 2.5f;
                Kit.Info("tossed the cart");
                Show.Once("stomp");
                Gloat(0.8f);
                return true;
            });
            return true;
        }

        private bool StartNudge()
        {
            PhysGrabObject o = FindLoot(PlayerUtil.Pos(_her), 7f);
            if (o == null || !EnsureNear(12f)) return false;
            _loot = o;
            Go(S.Nudge, "going to nudge " + o.name);
            return true;
        }

        private bool StartThrow()
        {
            PhysGrabObject o = FindLoot(PlayerUtil.Pos(_her), 9f);
            if (o == null || !EnsureNear(12f)) return false;
            _loot = o;
            Go(S.FetchThrow, "fetching " + o.name + " to throw");
            return true;
        }
    }
}
