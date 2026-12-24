using System.Collections.Generic;
using RepoModKit;
using UnityEngine;

namespace YandereMod
{
    /// <summary>Back-hug, drag and lock in, lights out and ambush, and the fake-sweet lure. Each is one job.</summary>
    internal sealed partial class Brain
    {
        /// <summary>Someone she can take hold of without getting them killed or stuck outside the level.</summary>
        private bool Grabbable(PlayerAvatar p) => PlayerUtil.Alive(p) && !p.isTumbling &&
            (_forced || (!DoorLock.InSafeZone(p) && !DoorLock.EnemyNear(PlayerUtil.Pos(p), 14f)));

        private bool Within(Vector3 p, float range) => Flat(p) < range && Mathf.Abs(p.y - transform.position.y) < 1.5f &&
            Nav.Clear(transform.position + Vector3.up, p + Vector3.up);

        // ------------------------------------------------------------------ back-hug
        private bool BackHug()
        {
            if (!Grabbable(_her) || !EnsureNear(12f)) return false;
            PlayerAvatar who = _her;
            int actor = PlayerUtil.ActorOf(who);
            float giveUp = Time.time + 12f, holdUntil = 0f, squeeze = 0f;
            StartJob("coming up behind to hug", now =>
            {
                if (!PlayerUtil.Alive(who)) return true;
                Vector3 p = PlayerUtil.Pos(who), view = Nav.ViewForward(who);
                if (holdUntil <= 0f)
                {
                    Vector3 to = transform.position - p; to.y = 0f;
                    bool behind = Vector3.Dot(view, to.normalized) < 0.1f;
                    if (behind && Within(p, 1.6f) && Grabbable(who))
                    {
                        holdUntil = now + Cfg.HugSeconds.Value;
                        _freed = false;
                        _gripped = actor;
                        Hold();
                        _agent.updatePosition = false;   // she clings to them, not to the navmesh
                        if (Mood.Strikes >= 3) _violentUntil = holdUntil;
                        Net.Grip(actor, GripKind.Hug, Cfg.HugSeconds.Value, Cfg.HugPresses.Value);
                        Show.Act("backhug", Emotes.Heart, "giggle");
                        squeeze = now + Mathf.Max(1f, Stage.LastDuration - 0.15f);
                        Kit.Info("BACK-HUG on " + Director.Name(who));
                        return false;
                    }
                    Vector3 goal = p - view * (behind ? 0.6f : 2f);
                    Sneak();
                    MoveTo(Nav.Sample(_filter, goal, 1f, out Vector3 g) ? g : p, Flat(p) > 5f ? Cfg.RunSpeed.Value : Cfg.FollowSpeed.Value, 0.15f);
                    return now > giveUp;
                }
                if (_freed || who.isTumbling) return true;
                if (now >= holdUntil)
                {
                    // never broke free: when she is in a bad mood she throws them down
                    if (Violent) Net.Prank(actor, view * 4f + Vector3.up * 2.5f, 5, 1.6f, 6f, p + Vector3.up);
                    return true;
                }
                Hold();
                transform.position = p - view * 0.4f;
                if (now >= squeeze)
                {
                    Show.Once("backhug");
                    squeeze = now + Mathf.Max(1f, Stage.LastDuration - 0.15f);
                }
                LookAt(p + view * 2f);
                return false;
            }, true);
            _job.End = () =>
            {
                if (holdUntil <= 0f) return;
                Net.GripEnd(actor);
                _gripped = 0;
                _freed = false;
                if (_violentUntil <= holdUntil) _violentUntil = 0f;
                _nextHug = Time.time + Cfg.HugEvery.Value;
                // back onto the navmesh
                _agent.updatePosition = true;
                _agent.Warp(Nav.Sample(_filter, transform.position, 2f, out Vector3 floor) ? floor : transform.position);
            };
            return true;
        }

        // ------------------------------------------------------------------ drag and block the door
        /// <summary>A spot in their room as far from every door as she can find.</summary>
        private Vector3 DragGoal(Vector3 from)
        {
            PhysGrabHinge[] doors = FindObjectsByType<PhysGrabHinge>(FindObjectsSortMode.None);
            Module room = null;
            LevelGenerator level = LevelGenerator.Instance;
            if (level != null) level.TryGetModuleAtPosition(from, out room);
            Vector3 best = from;
            float bestScore = float.MinValue;
            for (int i = 0; i < 8; i++)
            {
                if (!Nav.SpotNear(_filter, from, 2.5f, 5.5f, false, out Vector3 spot)) continue;
                float score = 20f;
                foreach (PhysGrabHinge h in doors)
                    if (IsDoor(h)) score = Mathf.Min(score, Vector3.Distance(h.physGrabObject.centerPoint, spot));
                if (room != null && level.TryGetModuleAtPosition(spot, out Module m) && m == room) score += 30f;
                if (score <= bestScore) continue;
                bestScore = score;
                best = spot;
            }
            return best;
        }

        private bool Drag()
        {
            if (!Grabbable(_her) || !EnsureNear(12f)) return false;
            PlayerAvatar who = _her;
            int actor = PlayerUtil.ActorOf(who);
            float giveUp = Time.time + 12f, dragUntil = 0f, stay = 0f;
            bool shut = false;
            Vector3 goal = default(Vector3);
            StartJob("dragging them off", now =>
            {
                if (!PlayerUtil.Alive(who)) return true;
                Vector3 p = PlayerUtil.Pos(who);
                if (dragUntil <= 0f)
                {
                    MoveTo(p, Cfg.RunSpeed.Value, 0.8f);
                    if (!Within(p, 1.7f)) return now > giveUp;
                    if (!Grabbable(who)) return true;
                    goal = DragGoal(p);
                    dragUntil = now + Cfg.DragSeconds.Value;
                    _dragged = who;
                    _gripped = actor;
                    _violentUntil = dragUntil + 5f;
                    Net.Grip(actor, GripKind.Drag, Cfg.DragSeconds.Value, 0);
                    Net.Sound("bonk", p + Vector3.up, 25f);
                    Show.Act(null, Emotes.Anger, "scream_laugh");
                    Kit.Info($"DRAG {Director.Name(who)} towards {goal}");
                    return false;
                }
                if (stay <= 0f)
                {
                    MoveTo(goal, 2.2f, 0.2f);
                    Arms(0.3f);
                    if (now < dragUntil && Flat(goal) > 0.6f) return false;
                    Net.GripEnd(actor);
                    _dragged = null;
                    stay = now + 4f;
                    // she shuts the doors on the two of them
                    if (DoorLock.Refuse(who, true) == null && ShutRoom(who, out _) > 0) shut = true;
                    else Kit.Info("drag: no door to block here");
                    return false;
                }
                if (Flat(p) > 2.2f) MoveTo(p, Cfg.FollowSpeed.Value, 1.5f);
                else Hold();
                LookAt(p);
                return shut ? !DoorLock.Active : now > stay;
            }, true);
            _job.End = () =>
            {
                if (dragUntil > 0f) Net.GripEnd(actor);
                _dragged = null;
                _gripped = 0;
                if (shut) DoorLock.Release("she stopped");
            };
            return true;
        }

        /// <summary>Every physics step while dragging: haul the tumbled body along behind her (the host owns its physics).</summary>
        private void DragTick()
        {
            if (_dragged == null) return;
            PlayerTumble t = _dragged.tumble;
            if (t == null || !t.isTumbling || t.rb == null || t.rb.isKinematic) return;
            Vector3 side = t.rb.position - transform.position; side.y = 0f;
            Vector3 to = transform.position + side.normalized * 0.7f - t.rb.position; to.y = 0f;
            Vector3 v = Vector3.ClampMagnitude(to * 4f, 4f);
            t.rb.linearVelocity = new Vector3(v.x, t.rb.linearVelocity.y, v.z);
        }

        // ------------------------------------------------------------------ lights out
        private bool Ambush()
        {
            if (!Grabbable(_her)) return false;
            PlayerAvatar who = _her;
            int actor = PlayerUtil.ActorOf(who);
            Vector3 start = PlayerUtil.Pos(who);
            if (!PickCover(start, 4f, 10f, 6f, 40f, out Vector3 cover, out _, out _)) return false;

            Net.Blackout(start, 18f, Cfg.BlackoutSeconds.Value);
            Net.Flashlight(actor, 5f);
            Show.Act("shush", null, "hum");
            if (!Nav.Seen(cover)) TeleportTo(cover, "hiding in the dark");

            float armed = Time.time + 2.5f, until = Time.time + Cfg.BlackoutSeconds.Value;
            StartJob("waiting in the dark", now =>
            {
                Vector3 p = PlayerUtil.Pos(who);
                if (now < armed || !Within(p, 3.2f))
                {
                    if (Flat(cover) > 0.7f) MoveTo(cover, Cfg.RunSpeed.Value, 0.3f);
                    else { Stare(p); Pose("hide_crouch"); }
                    return now > until;
                }
                if (!Grabbable(who)) return true;
                Kit.Info("AMBUSH on " + Director.Name(who));
                if (BehindSpot(out Vector3 spot)) TeleportTo(spot, "pouncing from the dark");
                Net.Jumpscare(actor);
                _violentUntil = now + 6f;
                // hands over to the next job; if neither is possible the scare was it
                return !(Mood.Strikes >= 3 ? Drag() : BackHug());
            });
            return true;
        }

        // ------------------------------------------------------------------ fake sweet
        private bool FakeSweet()
        {
            if (!Grabbable(_her) || !EnsureNear(14f)) return false;
            PlayerAvatar who = _her;
            int actor = PlayerUtil.ActorOf(who);
            float giveUp = Time.time + 20f, saidAt = 0f, struckAt = 0f, again = 0f;
            StartJob("acting sweet to lure them in", now =>
            {
                Vector3 p = PlayerUtil.Pos(who);
                if (struckAt > 0f) { Hold(); LookAt(p); return now > struckAt + 3f; }
                if (saidAt <= 0f)
                {
                    if (!Within(p, 5f)) { MoveTo(p, Cfg.FollowSpeed.Value, 4f); return now > giveUp; }
                    Hold();
                    LookAt(p);
                    saidAt = now;
                    again = now + 4f;
                    Show.Act("beckon", Emotes.Heart, "hum");
                    return false;
                }
                Hold();
                LookAt(p);
                if (now >= again)
                {
                    again = now + 4f;
                    Show.Act(Random.value < 0.5f ? "beckon" : "head_tilt", Emotes.Heart);
                }
                if (now - saidAt < 1.2f || !Within(p, 2.2f)) return now > saidAt + 20f;

                // they came: the mask drops
                Kit.Info("the sweetness was an act, she attacks " + Director.Name(who));
                _actSweet = false;
                struckAt = now;
                Show.Act(null, Emotes.Anger, "scream_laugh");
                Net.Jumpscare(actor);
                _violentUntil = now + 6f;
                if (Mood.Strikes >= 3 && Drag()) return false;
                Vector3 away = p - transform.position; away.y = 0f;
                Net.Prank(actor, away.normalized * 5f + Vector3.up * 3f, 5, 1.8f, 6f, p + Vector3.up);
                return false;
            });
            _actSweet = true;   // after StartJob, which ends whatever job was before
            _job.End = () => _actSweet = false;
            return true;
        }
    }
}
