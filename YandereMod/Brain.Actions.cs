using System.Collections.Generic;
using RepoModKit;
using UnityEngine;
using YandereMod.Logic;

namespace YandereMod
{
    /// <summary>
    /// What players do counts for more than what they say: leaving her, ignoring her, hitting or grabbing her, taking back
    /// what she stole. And enough praise while she is sweet makes her go after monsters, until she feels used.
    /// </summary>
    internal sealed partial class Brain
    {
        private float _apart, _looked, _beside, _nextAttend, _nextAbandon, _nextHit, _nextGrabbed;
        private bool _apartWarned;
        private PlayerAvatar _dragged;
        private int _gripped;   // actor she is holding or dragging
        private bool _freed;
        private static readonly Collider[] Touching = new Collider[24];

        private readonly List<float> _praise = new List<float>();
        private int _fights;
        private float _foughtAt;

        private void Offence(PlayerAvatar who, string cause, Feel? feel = null)
        {
            if (!PlayerUtil.Alive(who)) return;
            int before = Mood.Strikes;
            if (before >= 4) { _offender = who; return; }
            if (_her == null) Imprint(who, cause);
            Apply(Mood.Offend(), before, who, cause, feel);
        }

        private void ActionsTick(float now)
        {
            TrackDarling();
            if (_her == null || Mood.Strikes >= 4) { _apart = _looked = _beside = 0f; return; }
            Vector3 p = PlayerUtil.Pos(_her);
            float d = Vector3.Distance(p, transform.position), dt = Time.deltaTime;

            // ignoring her: looking at her or staying beside her is attention, without saying a word
            _looked = d < 10f && Sees(_her, transform.position) && Vector3.Angle(Nav.LookDir(_her), transform.position + Vector3.up - Nav.Head(_her)) < 28f
                ? _looked + dt : Mathf.Max(0f, _looked - dt * 0.25f);
            _beside = d < 2.8f ? _beside + dt : 0f;
            if (now >= _nextAttend && (_looked > 1.2f || _beside > 4f))
            {
                Kit.Info($"attention ({(_looked > 1.2f ? "looked at her" : "stayed beside her")}): neglect pushed back");
                Mood.Attend(now, 35f);
                if (_looked > 1.2f && Mood.Strikes <= 1 && _state == S.Follow && !Sneaking && now >= _nextWave)
                {
                    _nextWave = now + 60f;
                    Show.Act(Random.value < 0.6f ? "wave" : "blush", Emotes.Heart);
                }
                _nextAttend = now + 20f;
                _looked = _beside = 0f;
            }

            // leaving her: only while she is following (her own errands and pranks don't count)
            if (_state != S.Follow || now < _slinkUntil) return;
            Vector3 away = p - transform.position; away.y = 0f;
            bool fleeing = d > 10f && _herVelocity.magnitude > 3f && Vector3.Dot(_herVelocity.normalized, away.normalized) > 0.5f;
            if (fleeing || d > Cfg.AbandonDistance.Value) _apart += dt;
            else if (d < 9f) _apart = Mathf.Max(0f, _apart - dt * 1.5f);

            if (_apart <= 0f) _apartWarned = false;
            if (now < _nextAbandon) { _apart = Mathf.Min(_apart, Cfg.AbandonSeconds.Value * 0.5f); return; }
            if (!_apartWarned && _apart >= Cfg.AbandonSeconds.Value * 0.6f)
            {
                _apartWarned = true;
                Kit.Info($"warning: {Director.Name(_her)} keeps leaving her ({d:0} m)");
                React(Feel.Ignored);
            }
            if (_apart < Cfg.AbandonSeconds.Value) return;
            _apart = 0f;
            _nextAbandon = now + Cfg.AbandonCooldown.Value;
            Offence(_her, "ran off and left her");
        }

        // ------------------------------------------------------------------ hit and grabbed
        /// <summary>
        /// Every physics step: something a player threw, a weapon they swung or their own tumbling body passes through her.
        /// Loot merely carried past or riding in the cart does not count.
        /// </summary>
        private void HitTick()
        {
            float now = Time.time;
            if (now < _nextHit) return;
            Vector3 at = transform.position;
            int n = Physics.OverlapCapsuleNonAlloc(at + Vector3.up * 0.35f, at + Vector3.up * 1.3f, 0.35f, Touching, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                PhysGrabObject o = Touching[i] != null ? Touching[i].GetComponentInParent<PhysGrabObject>() : null;
                if (o == null || o.rb == null || o == _held || o == _thrown || _protect.ContainsKey(o) ||
                    o.rb.linearVelocity.magnitude < Cfg.HitSpeed.Value ||
                    o.GetComponent<PhysGrabCart>() != null || o.GetComponent<PhysGrabHinge>() != null ||
                    (o.impactDetector != null && o.impactDetector.inCart) || (o.playerGrabbing.Count > 0 && !o.isMelee)) continue;
                PlayerTumble tumble = o.GetComponent<PlayerTumble>();
                // a tumbling body is a tackle, unless she sent it flying herself
                if (tumble != null && (!tumble.isTumbling || Hunting || _state == S.Prank)) continue;
                PlayerAvatar who = tumble != null ? tumble.playerAvatar
                    : o.playerGrabbing.Count > 0 && o.playerGrabbing[0] != null ? o.playerGrabbing[0].playerAvatar : o.lastPlayerGrabbing;
                if (!PlayerUtil.Alive(who)) continue;
                _nextHit = now + 8f;
                Kit.Info($"{Director.Name(who)} HIT her with {o.name} at {o.rb.linearVelocity.magnitude:0.0} m/s");
                Net.Sound("bonk", at + Vector3.up, 25f);
                if (Hunting) Heard(PlayerUtil.Pos(who), "the hit");
                Offence(who, "hit her");
                return;
            }
        }

        internal void OnAct(PlayerAvatar who, Act what, int arg)
        {
            if (!PlayerUtil.Alive(who)) return;
            if (what == Act.Interact) { OnInteract(who, arg); return; }
            if (what == Act.BrokeFree)
            {
                if (PlayerUtil.ActorOf(who) == _gripped) { _freed = true; Kit.Info(Director.Name(who) + " broke free"); }
                return;
            }
            if (Time.time < _nextGrabbed || PlayerUtil.ActorOf(who) == _gripped ||
                Vector3.Distance(PlayerUtil.Pos(who), transform.position) > 3.5f) return;
            _nextGrabbed = Time.time + 10f;
            Kit.Info(Director.Name(who) + " grabbed at her");
            if (Hunting) { _offender = who; Heard(PlayerUtil.Pos(who), "their hand"); }
            else Offence(who, "grabbed at her");
        }

        // ------------------------------------------------------------------ praise and fighting
        /// <summary>A counted compliment while she is perfectly sweet.</summary>
        private void Praised(PlayerAvatar who, float now)
        {
            _praise.RemoveAll(t => now - t > Cfg.PraiseWindow.Value);
            _praise.Add(now);
            Kit.Info($"praise for a fight: {_praise.Count}/{Cfg.PraiseForFight.Value}");
            if (_praise.Count >= Cfg.PraiseForFight.Value) Fight(who, false);
        }

        internal void DebugFight()
        {
            if (!DebugReady()) return;
            if (!Fight(SemiFunc.PlayerAvatarLocal(), true)) Kit.Info($"F1: no non-boss monster within {Cfg.FightRange.Value:0} m");
        }

        /// <summary>Monsters near someone that she is willing to take on (never difficulty 3), closest first, two at most.</summary>
        private static List<EnemyParent> Prey(Vector3 around)
        {
            var found = new List<(float d, EnemyParent ep)>();
            if (EnemyDirector.instance != null)
                foreach (EnemyParent ep in EnemyDirector.instance.enemiesSpawned)
                {
                    if (ep == null || !ep.Spawned || ep.Enemy == null || ep.difficulty == EnemyParent.Difficulty.Difficulty3) continue;
                    Enemy e = ep.Enemy;
                    if (e.CurrentState == EnemyState.Despawn || (e.HasHealth && e.Health != null && e.Health.dead)) continue;
                    float d = Vector3.Distance(EnemyPos(e), around);
                    if (d <= Cfg.FightRange.Value) found.Add((d, ep));
                }
            found.Sort((a, b) => a.d.CompareTo(b.d));
            var prey = new List<EnemyParent>();
            for (int i = 0; i < found.Count && i < 2; i++) prey.Add(found[i].ep);
            return prey;
        }

        private bool Fight(PlayerAvatar who, bool forced)
        {
            if (_state == S.Prank) return false;
            List<EnemyParent> prey = Prey(PlayerUtil.Pos(who));
            if (prey.Count == 0) return false;
            float now = Time.time;
            _praise.Clear();
            if (now - _foughtAt > Cfg.UsedForget.Value) _fights = 0;
            _foughtAt = now;
            int use = ++_fights;
            if (use >= 3 && !forced)
            {
                Kit.Info($"asked to fight {use} times: she feels used");
                Offence(who, "she feels used", Feel.Used);
                return true;
            }
            DropErrand("going to fight");
            Kit.Info($"FIGHT for {Director.Name(who)}: {prey.Count} monster(s), time {use}");

            int index = 0, struck = 0;
            float giveUp = now + 5f, hitAt = 0f;
            StartJob("fighting monsters for praise", t =>
            {
                if (index >= prey.Count)
                {
                    if (struck > 0) React(Feel.Proud);
                    if (use >= 2) Later(4.5f, () => React(Feel.Used));
                    return true;
                }
                EnemyParent ep = prey[index];
                if (ep == null || !ep.Spawned || ep.Enemy == null) { index++; hitAt = 0f; giveUp = t + 5f; return false; }
                Vector3 at = EnemyPos(ep.Enemy);
                if (hitAt <= 0f)
                {
                    MoveTo(at, Cfg.ChaseSpeed.Value, 1.2f);
                    bool reach = Flat(at) < 2.3f && Mathf.Abs(at.y - transform.position.y) < 2.5f;
                    if (!reach && t < giveUp) return false;
                    if (!reach && Nav.SpotNear(_filter, at, 1f, 2.5f, false, out Vector3 spot)) TeleportTo(spot, "getting at a monster");
                    Net.Swing(0);
                    _violentUntil = t + 3f;
                    hitAt = t + SwingWindup;
                    return false;
                }
                Hold();
                LookAt(at);
                if (t < hitAt) return false;
                Smite(ep, at);
                struck++;
                index++;
                hitAt = 0f;
                giveUp = t + 5f;
                return false;
            }, true);
            return true;
        }

        /// <summary>Stun, hurt and drive off one monster through the game's own enemy components.</summary>
        private void Smite(EnemyParent ep, Vector3 at)
        {
            Enemy e = ep.Enemy;
            Vector3 dir = at - transform.position; dir.y = 0f;
            if (e.HasStateStunned && e.StateStunned != null) e.StateStunned.Set(Cfg.FightStun.Value);
            if (e.HasHealth && e.Health != null) e.Health.Hurt(Cfg.FightDamage.Value, dir.normalized);
            ep.SpawnedTimerSet(Cfg.FightStun.Value + 3f);   // it has had enough and leaves
            Net.Sound("knife_hit", at, 30f);
            Net.Sound("bonk", at, 30f);
            Kit.Info($"struck {ep.enemyName}: stunned {Cfg.FightStun.Value:0} s, {Cfg.FightDamage.Value} damage");
        }
    }
}
