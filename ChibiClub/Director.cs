using System.Collections.Generic;
using RepoModKit;
using UnityEngine;
using UnityEngine.AI;

namespace ChibiClub
{
    /// <summary>Level lifecycle, spawning, the shared jobs of the club (host) and the network events (everyone).</summary>
    internal static class Director
    {
        internal static readonly List<ChibiBrain> Chibis = new List<ChibiBrain>();
        internal static GirlBrain Girl;
        /// <summary>Where the club hangs out.</summary>
        internal static Vector3 Center;

        private static readonly HashSet<int> Dead = new HashSet<int>();
        private static readonly List<ValuableObject> Loot = new List<ValuableObject>();
        private static bool _wantSpawn, _girlGone;
        private static int _level, _tries;
        private static float _nextTry, _nextThink, _nextSync, _nextLoot, _nextCenter, _guideReady, _healReady;

        // ------------------------------------------------------------------ level lifecycle
        /// <summary>Forget everything that belongs to another level.</summary>
        private static void Fresh()
        {
            int level = Puppet.CurrentLevel();
            if (level == _level) return;
            _level = level;
            Clear();
        }

        private static void Clear()
        {
            Chibis.Clear();
            Girl = null;
            Dead.Clear();
            Loot.Clear();
            ChibiView.Clear();
            GirlView.Clear();
            Gore.Clear();
            _wantSpawn = false;
            _girlGone = false;
            _tries = 0;
            _guideReady = Time.time + 12f;
            _healReady = Time.time + 30f;
            _nextLoot = 0f;
        }

        internal static void NewLevel() => Fresh();

        internal static void LeftLevel()
        {
            bool had = ChibiView.All.Count > 0 || GirlView.Current != null;
            Clear();
            _level = 0;
            if (had) Kit.Info("level left, club cleared");
        }

        internal static void HostRoll()
        {
            Fresh();
            if (StalkerRoll.Winner() != StalkerRoll.Club) return;
            _wantSpawn = true;
            _nextTry = Time.time;
        }

        /// <summary>Force-start key: the club appears next to the host.</summary>
        internal static void ForceStart()
        {
            Fresh();
            if (YandereLink.Active()) { Kit.Info("force start refused: the Yandere is already active in this level"); return; }
            if (StalkerRoll.Winner() == StalkerRoll.Yandere && YandereLink.Installed)
            {
                Kit.Info("force start refused: the Yandere was picked for this level");
                return;
            }
            // before anything else can happen: from here on YandereMod's force key must see 2 for this level
            if (!StalkerRoll.ForceClub())
            {
                Kit.Info("force start refused: the stalker roll cannot be recorded here");
                return;
            }
            PlayerAvatar host = SemiFunc.PlayerAvatarLocal();
            if (Chibis.Count > 0 || Girl != null)
            {
                Kit.Info($"force start: the club is already out ({Chibis.Count} chibis, girl {(Girl != null ? Girl.Phase.ToString() : "gone")})");
                if (host == null || (Girl != null && Girl.Phase != Phase.Lurk)) return;
                Center = PosOf(host);
                foreach (ChibiBrain c in Chibis)
                    if (Nav.SpotNear(Center, 1.5f, 3.5f, out Vector3 p))
                    {
                        Nav.Warp(c.View.GetComponent<NavMeshAgent>(), p);
                        c.Roam();
                    }
                return;
            }
            _wantSpawn = false;
            if (!TrySpawn(host))
            {
                _wantSpawn = true;
                _nextTry = Time.time + 1f;
                Kit.Info("force start: no navmesh spot yet, queued");
            }
        }

        internal static void DebugSnap()
        {
            if (Girl != null) Girl.Snap();
            else Kit.Info("no girl to upset");
        }

        internal static void DebugCalm()
        {
            if (Girl != null) Girl.Calm();
            else Kit.Info("no girl to calm");
        }

        internal static void OnNoise(Vector3 at, float reach)
        {
            if (Girl != null && LevelState.IsHost) Girl.Hear(at, reach);
        }

        // ------------------------------------------------------------------ host: spawning
        private static bool TrySpawn(PlayerAvatar near)
        {
            if (Chibis.Count > 0 || Girl != null) return true;
            PlayerAvatar anchor = near;
            if (anchor == null)
            {
                var alive = new List<PlayerAvatar>();
                foreach (PlayerAvatar p in SemiFunc.PlayerGetAll())
                    if (PlayerUtil.Alive(p)) alive.Add(p);
                if (alive.Count == 0) return false;
                anchor = alive[Random.Range(0, alive.Count)];
            }
            Vector3 from = PosOf(anchor);
            if (!Nav.Ready(from)) return false;

            Vector3 center;
            if (near != null)
            {
                if (!Nav.SpotNear(from, 2f, 5f, out center) && !Nav.Sample(from, 3f, out center)) return false;
            }
            else if (!ClubSpot(from, out center)) return false;

            var spots = new List<Vector3>();
            for (int i = 0; i < Cfg.ChibiCount.Value; i++)
                spots.Add(Nav.SpotNear(center, 0.5f, 2.5f, out Vector3 p) ? p : center);

            Vector3 low = center + Vector3.up * 0.35f;
            float minR = near != null ? 5f : 7f, maxR = near != null ? 10f : 14f, up = 1.35f * Cfg.GirlScale.Value;
            if (!Nav.SpotNear(center, minR, maxR, out Vector3 girl, p => Nav.Sight(p + Vector3.up * up, low) && !Nav.Seen(p)) &&
                !Nav.SpotNear(center, minR, maxR, out girl, p => Nav.Sight(p + Vector3.up * up, low)) &&
                !Nav.SpotNear(center, 3f, maxR, out girl))
                girl = center;

            Center = center;
            _nextCenter = Time.time + 10f;
            _girlGone = false;
            Dead.Clear();
            Vector3 look = center - girl;
            look.y = 0f;
            float yaw = look.sqrMagnitude > 0.01f ? Quaternion.LookRotation(look).eulerAngles.y : 0f;

            Net.Spawn(girl, yaw, spots);   // creates the views everywhere, this machine included

            for (int i = 0; i < spots.Count; i++)
                if (ChibiView.All.TryGetValue(i, out ChibiView v))
                    Chibis.Add(new ChibiBrain(v, Nav.AddAgent(v.gameObject, spots[i], 0.18f, 0.55f)));
            if (GirlView.Current != null) Girl = new GirlBrain(GirlView.Current, Nav.AddAgent(GirlView.Current.gameObject, girl, 0.25f, 1.5f));

            Kit.Info($"SPAWN club: {Chibis.Count} chibis at {center}, girl at {girl}");
            return true;
        }

        /// <summary>Somewhere walkable, out of the truck but not at the far end of the map.</summary>
        private static bool ClubSpot(Vector3 from, out Vector3 spot)
        {
            spot = from;
            LevelGenerator level = LevelGenerator.Instance;
            Vector3 truck = level.LevelPathTruck != null ? level.LevelPathTruck.transform.position : from;
            var points = new List<Vector3>();
            foreach (LevelPoint point in level.LevelPathPoints)
            {
                if (point == null || point.Truck) continue;
                float d = Vector3.Distance(point.transform.position, truck);
                if (d > 10f && d < 40f) points.Add(point.transform.position);
            }
            for (int i = 0; i < 20 && points.Count > 0; i++)
            {
                int pick = Random.Range(0, points.Count);
                if (Nav.Sample(points[pick], 2f, out Vector3 p) && Nav.Reachable(from, p)) { spot = p; return true; }
                points.RemoveAt(pick);
            }
            return Nav.SpotNear(from, 8f, 18f, out spot);
        }

        // ------------------------------------------------------------------ host: tick
        internal static void Tick()
        {
            if (!LevelState.Playable() || !LevelState.IsHost) return;
            if (_wantSpawn && Time.time >= _nextTry)
            {
                _nextTry = Time.time + 1f;
                if (YandereLink.Active()) { _wantSpawn = false; Kit.Info("club spawn dropped: the Yandere is active"); }
                else if (TrySpawn(null)) _wantSpawn = false;
                else if (++_tries % 10 == 1) Kit.Info("spawn: no navmesh spot yet, retrying (try " + _tries + ")");
            }
            if (Chibis.Count == 0 && Girl == null) return;

            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            Chibis.RemoveAll(c => c.View == null);
            if (Time.time >= _nextThink)
            {
                _nextThink = Time.time + 0.5f;
                Think();
            }
            foreach (ChibiBrain c in Chibis) c.Tick(dt);
            Girl?.Tick(dt);

            if (Time.time >= _nextSync)
            {
                _nextSync = Time.time + 0.1f;
                Net.State(Chibis, Girl);
            }
        }

        private static bool Rampaging => Girl != null && Girl.Phase != Phase.Lurk && Girl.Phase != Phase.Leaving;

        private static void Think()
        {
            if (Rampaging || Chibis.Count == 0) return;
            MoveCenter();
            Alarms();
            if (Cfg.CarryHelp.Value) Carriers();
            Gifts();
            Guides();
        }

        /// <summary>The club drifts toward players, so it can actually be met.</summary>
        private static void MoveCenter()
        {
            if (Time.time < _nextCenter) return;
            _nextCenter = Time.time + 8f;
            PlayerAvatar near = PlayerUtil.NearestAlive(Center);
            if (near == null) return;
            if (Vector3.Distance(PosOf(near), Center) > 22f && (Girl == null || Girl.Jealousy < 0.25f) &&
                Nav.SpotNear(PosOf(near), 7f, 14f, out Vector3 spot))
            {
                Center = spot;
                Kit.Info("club wanders toward " + Name(near));
            }
            foreach (ChibiBrain c in Chibis)
                if (c.Free && Vector3.Distance(c.Pos, Center) > 40f && !Nav.Seen(c.Pos) && Nav.SpotNear(Center, 0.5f, 3f, out Vector3 p) && !Nav.Seen(p))
                    Nav.Warp(c.View.GetComponent<NavMeshAgent>(), p);
        }

        private static void Alarms()
        {
            if (EnemyDirector.instance == null) return;
            float range = Cfg.AlarmRange.Value;
            int shouting = 0;
            foreach (ChibiBrain c in Chibis)
                if (c.Job == Job.Alarm) shouting++;
            foreach (ChibiBrain c in Chibis)
            {
                if (shouting >= 2) break;   // two sirens are plenty
                if (c.Job == Job.Alarm || c.Job == Job.Carry || Time.time < c.AlarmReady) continue;
                PlayerAvatar near = PlayerUtil.NearestAlive(c.Pos);
                if (near == null || Vector3.Distance(PosOf(near), c.Pos) > 16f) continue;

                Transform best = null;
                float bd = range;
                foreach (EnemyParent parent in EnemyDirector.instance.enemiesSpawned)
                {
                    if (parent == null || !parent.Spawned) continue;
                    Enemy enemy = parent.GetComponentInChildren<Enemy>();
                    if (enemy == null) continue;
                    Transform t = enemy.CenterTransform != null ? enemy.CenterTransform : enemy.transform;
                    float d = Vector3.Distance(t.position, c.Pos);
                    if (d < bd && Mathf.Abs(t.position.y - c.Pos.y) < 4f) { bd = d; best = t; }
                }
                if (best != null) { c.Alarm(best); shouting++; }
            }
        }

        private static void Carriers()
        {
            RefreshLoot();
            foreach (ValuableObject v in Loot)
            {
                if (v == null) continue;
                PhysGrabObject body = v.GetComponent<PhysGrabObject>();
                if (body == null || body.massOriginal < Cfg.CarryMinMass.Value || body.playerGrabbing.Count == 0) continue;
                int helpers = 0;
                foreach (ChibiBrain c in Chibis)
                    if (c.Job == Job.Carry && c.Carried == body) helpers++;
                if (helpers >= 2) continue;

                foreach (PhysGrabber grabber in body.playerGrabbing)
                {
                    PlayerAvatar who = grabber != null ? grabber.playerAvatar : null;
                    if (!PlayerUtil.Alive(who)) continue;
                    ChibiBrain best = Closest(PosOf(who), 14f, c => c.Free || c.Job == Job.Guide);
                    if (best != null) best.Carry(who, body);
                    break;
                }
            }
        }

        private static void Gifts()
        {
            if (Time.time < _healReady) return;
            foreach (ChibiBrain c in Chibis)
                if (c.Job == Job.Gift) return;
            foreach (PlayerAvatar p in SemiFunc.PlayerGetAll())
            {
                if (!PlayerUtil.Alive(p) || p.playerHealth == null || p.playerHealth.health > p.playerHealth.maxHealth - 15) continue;
                ChibiBrain best = Closest(PosOf(p), 10f, c => c.Free);
                if (best == null || !Nav.Reachable(best.Pos, PosOf(p))) continue;
                best.Gift(p);
                return;
            }
        }

        private static void Guides()
        {
            if (Time.time < _guideReady) return;
            foreach (ChibiBrain c in Chibis)
                if (c.Job == Job.Guide) return;
            foreach (ChibiBrain c in Chibis)
            {
                if (!c.Free) continue;
                PlayerAvatar p = PlayerUtil.NearestAlive(c.Pos);
                if (p == null || Vector3.Distance(PosOf(p), c.Pos) > 5.5f || !Nav.Sight(c.Pos + Vector3.up * 0.4f, Nav.Head(p))) continue;
                if (Unfound(PosOf(p), out ValuableObject loot, out Vector3 goal) && Nav.Reachable(c.Pos, goal)) c.Guide(p, loot, goal);
                else _guideReady = Time.time + 5f;
                return;
            }
        }

        /// <summary>The nearest valuable nobody has discovered, with a place to stand next to it.</summary>
        private static bool Unfound(Vector3 from, out ValuableObject loot, out Vector3 goal)
        {
            RefreshLoot();
            loot = null;
            goal = from;
            var near = new List<ValuableObject>();
            foreach (ValuableObject v in Loot)
            {
                if (v == null || v.discovered || Grabbed(v)) continue;
                PhysGrabObjectImpactDetector impact = v.GetComponent<PhysGrabObjectImpactDetector>();
                if (impact != null && impact.inCart) continue;
                float d = Vector3.Distance(v.transform.position, from);
                if (d > 4f && d < 32f) near.Add(v);
            }
            near.Sort((a, b) => (a.transform.position - from).sqrMagnitude.CompareTo((b.transform.position - from).sqrMagnitude));
            for (int i = 0; i < near.Count && i < 8; i++)
            {
                Vector3 at = near[i].transform.position;
                if (!Nav.Sample(at + Vector3.down * 0.6f, 2f, out Vector3 p) || Mathf.Abs(p.y - at.y) > 2.5f) continue;
                if (!Nav.Reachable(from, p)) continue;
                loot = near[i];
                goal = p;
                return true;
            }
            return false;
        }

        private static void RefreshLoot()
        {
            if (Time.time < _nextLoot) return;
            _nextLoot = Time.time + 4f;
            Loot.Clear();
            Loot.AddRange(Object.FindObjectsByType<ValuableObject>(FindObjectsSortMode.None));
        }

        private static ChibiBrain Closest(Vector3 to, float max, System.Predicate<ChibiBrain> ok)
        {
            ChibiBrain best = null;
            float bd = max;
            foreach (ChibiBrain c in Chibis)
            {
                float d = Vector3.Distance(c.Pos, to);
                if (d < bd && ok(c)) { bd = d; best = c; }
            }
            return best;
        }

        internal static void GuideEnded() => _guideReady = Time.time + Cfg.GuideCooldown.Value;
        internal static void GiftFailed() => _healReady = Time.time + 15f;

        internal static void GiveHeal(PlayerAvatar p, Vector3 at)
        {
            _healReady = Time.time + Cfg.HealCooldown.Value;
            Net.Gift(PlayerUtil.ActorOf(p), Cfg.HealAmount.Value, at);
        }

        internal static void KillChibi(ChibiBrain c)
        {
            if (!Chibis.Remove(c)) return;
            Vector3 floor = c.Pos;
            Net.ChibiDeath(c.View.Id, floor);
            Kit.Info($"chibi {c.View.Id} is gone, {Chibis.Count} left");
        }

        // ------------------------------------------------------------------ shared helpers
        internal static bool Grabbed(ValuableObject v)
        {
            PhysGrabObject body = v != null ? v.GetComponent<PhysGrabObject>() : null;
            return body != null && body.playerGrabbing.Count > 0;
        }

        internal static bool Holds(PlayerAvatar p, PhysGrabObject body)
        {
            foreach (PhysGrabber g in body.playerGrabbing)
                if (g != null && g.playerAvatar == p) return true;
            return false;
        }

        /// <summary>Where a player really is: a tumbling player's body leaves the avatar root behind.</summary>
        internal static Vector3 PosOf(PlayerAvatar p)
        {
            if (p != null && p.isTumbling && p.tumble != null && p.tumble.physGrabObject != null)
                return p.tumble.physGrabObject.transform.position + Vector3.down * 0.3f;
            return PlayerUtil.Pos(p);
        }

        internal static string Name(PlayerAvatar p) => p == null ? "nobody" : (string.IsNullOrEmpty(p.playerName) ? "player" : p.playerName) + "#" + PlayerUtil.ActorOf(p);

        // ------------------------------------------------------------------ everyone: events
        internal static void OnSpawn(object[] d)
        {
            Fresh();
            ChibiView.Clear();
            GirlView.Clear();
            Dead.Clear();
            _girlGone = false;
            GirlView.Create(Net.V(d, 0), NetEvents.F(d, 3));
            int count = Mathf.Clamp(NetEvents.I(d, 4), 0, 32);
            for (int i = 0; i < count; i++) ChibiView.Create(i, Net.V(d, 5 + i * 3));
            Kit.Info($"club views created: {count} chibis and the girl");
        }

        /// <summary>Clients only. Also rebuilds any view a client somehow missed.</summary>
        internal static void OnState(object[] d)
        {
            if (LevelState.IsHost) return;
            Fresh();
            int count = Mathf.Clamp(NetEvents.I(d, 0), 0, 32), i = 1;
            for (int n = 0; n < count; n++, i += 10)
            {
                int id = NetEvents.I(d, i);
                if (Dead.Contains(id)) continue;
                Vector3 pos = Net.V(d, i + 1);
                ChibiView v = ChibiView.Create(id, pos);
                v.SetNet(pos, NetEvents.F(d, i + 4));
                v.Pose = (ChibiPose)NetEvents.I(d, i + 5);
                v.HasAim = NetEvents.I(d, i + 6) != 0;
                v.Aim = Net.V(d, i + 7);
            }
            if (NetEvents.I(d, i) == 0 || _girlGone) return;
            Vector3 at = Net.V(d, i + 1);
            GirlView girl = GirlView.Create(at, NetEvents.F(d, i + 4));
            girl.SetNet(at, NetEvents.F(d, i + 4));
            girl.SetPose((GirlPose)NetEvents.I(d, i + 5));
            girl.HasAim = NetEvents.I(d, i + 6) != 0;
            girl.Aim = Net.V(d, i + 7);
        }

        internal static void OnFx(object[] d)
        {
            Fresh();
            switch ((Fx)NetEvents.I(d, 0))
            {
                case Fx.Sound:
                {
                    int id = NetEvents.I(d, 1);
                    var sound = (Snd)NetEvents.I(d, 2);
                    if (id < 0)
                    {
                        GirlView g = GirlView.Current;
                        if (g != null) Sfx.Play(sound, g.transform.position + Vector3.up * 1.3f, 1f, g.transform);
                    }
                    else if (ChibiView.All.TryGetValue(id, out ChibiView v) && v != null)
                    {
                        v.Squeak();
                        Sfx.Play(sound, v.transform.position + Vector3.up * 0.3f, v.Voice * Random.Range(0.96f, 1.05f), v.transform);
                    }
                    break;
                }
                case Fx.ChibiDeath:
                {
                    int id = NetEvents.I(d, 1);
                    Vector3 floor = Net.V(d, 2);
                    Color color = Models.ChibiColor(id % Models.Variants);
                    float voice = 1f;
                    Dead.Add(id);
                    if (ChibiView.All.TryGetValue(id, out ChibiView v) && v != null)
                    {
                        voice = v.Voice;
                        v.Die();
                    }
                    Gore.ChibiBurst(floor, color, NetEvents.I(d, 5));
                    Sfx.Play(Snd.Death, floor + Vector3.up * 0.3f, voice);
                    Sfx.Play(Snd.Splat, floor + Vector3.up * 0.3f, Random.Range(0.85f, 1.1f));
                    break;
                }
                case Fx.Gift:
                {
                    Vector3 at = Net.V(d, 3);
                    Gore.Sparkles(at + Vector3.up * 0.6f);
                    Sfx.Play(Snd.Happy, at + Vector3.up * 0.3f, 1.1f);
                    PlayerAvatar me = SemiFunc.PlayerAvatarLocal();
                    if (NetEvents.I(d, 1) != PlayerUtil.LocalActor() || me == null || me.playerHealth == null) break;
                    int amount = Mathf.Clamp(NetEvents.I(d, 2), 0, 50);
                    me.playerHealth.Heal(amount, true);
                    Kit.Info("a chibi healed you for " + amount);
                    break;
                }
                case Fx.Kill:
                {
                    Vector3 floor = Net.V(d, 2);
                    Gore.PlayerBurst(floor, NetEvents.I(d, 5));
                    Sfx.Play(Snd.Splat, floor + Vector3.up, 0.8f);
                    if (NetEvents.I(d, 1) == PlayerUtil.LocalActor()) KillLocal();
                    break;
                }
                case Fx.GirlGone:
                    Kit.Info("girl gone: " + NetEvents.S(d, 1));
                    _girlGone = true;
                    Girl = null;
                    GirlView.Clear();
                    break;
            }
        }

        private static void KillLocal()
        {
            PlayerAvatar me = SemiFunc.PlayerAvatarLocal();
            if (me == null || me.playerHealth == null || !PlayerUtil.Alive(me)) return;
            Kit.Info("the girl got you");
            SemiFunc.CameraShake(8f, 0.5f);
            me.playerHealth.invincibleTimer = 0f;
            me.playerHealth.Hurt(9999, false, -1, false);
        }
    }
}
