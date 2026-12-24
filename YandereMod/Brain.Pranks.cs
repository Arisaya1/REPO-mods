using System.Collections.Generic;
using RepoModKit;
using UnityEngine;

namespace YandereMod
{
    /// <summary>
    /// Smaller mischief: a tap on the shoulder, footsteps with nobody there, a helium voice, floating loot, making you
    /// look, a party popper in the face and a heart balloon tied to you. None of it hurts.
    /// </summary>
    internal sealed partial class Brain
    {
        private readonly List<(PhysGrabObject o, float until)> _floating = new List<(PhysGrabObject, float)>();

        private bool ShoulderTap()
        {
            if (!EnsureNear(14f)) return false;
            float giveUp = Time.time + 15f, tappedAt = 0f;
            StartJob("sneaking up to tap your darling on the shoulder", now =>
            {
                Vector3 p = PlayerUtil.Pos(_her), view = Nav.ViewForward(_her);
                Vector3 to = transform.position - p; to.y = 0f;
                if (tappedAt <= 0f)
                {
                    bool behind = Vector3.Dot(view, to.normalized) < 0.1f;
                    if (!behind || to.magnitude > 1.5f || Mathf.Abs(p.y - transform.position.y) > 1.3f)
                    {
                        Vector3 goal = p - view * (behind ? 0.8f : 2.2f);
                        Sneak();
                        MoveTo(Nav.Sample(_filter, goal, 1f, out Vector3 g) ? g : p, to.magnitude > 5f ? Cfg.RunSpeed.Value : Cfg.FollowSpeed.Value, 0.2f);
                        return now > giveUp;
                    }
                    Hold();
                    LookAt(p);
                    tappedAt = now;
                    Show.Act("point", Emotes.Heart, "giggle");
                    Net.Tap(PlayerUtil.ActorOf(_her));
                    return false;
                }
                Hold();
                LookAt(p);
                if (now < tappedAt + 0.7f) return false;
                // gone before they have turned round, unless they are already looking
                if (!Nav.Seen(transform.position) && Nav.SpotNear(_filter, p, 5f, 10f, true, out Vector3 spot))
                    TeleportTo(spot, "vanishing after a tap");
                else Show.Once("wave");
                return true;
            });
            return true;
        }

        private bool PhantomSteps()
        {
            if (!Voice.Has("footsteps_skip") && !Voice.Has("giggle")) return false;
            Net.Steps(PlayerUtil.ActorOf(_her), 5f);
            Kit.Info("phantom footsteps around " + Director.Name(_her));
            return true;
        }

        private bool Helium()
        {
            if (!SemiFunc.IsMultiplayer() || _her.voiceChat == null) return false;   // nobody to hear it
            Net.Helium(PlayerUtil.ActorOf(_her), 14f);
            Show.Act("blush", null, "giggle");
            Kit.Info("helium voice for " + Director.Name(_her));
            return true;
        }

        /// <summary>The small loot around them lifts off the floor and hangs there, unbreakable.</summary>
        private bool Poltergeist()
        {
            if (ValuableDirector.instance == null) return false;
            Vector3 me = PlayerUtil.Pos(_her);
            var near = new List<PhysGrabObject>();
            foreach (ValuableObject v in ValuableDirector.instance.valuableList)
            {
                if (v == null || near.Count >= 4) continue;
                PhysGrabObject o = v.physGrabObject;
                if (!Usable(o) || o.rb.mass > Cfg.MaxStealMass.Value || Vector3.Distance(o.transform.position, me) > 7f) continue;
                if (o.impactDetector != null && o.impactDetector.inCart) continue;
                RoomVolumeCheck room = v.roomVolumeCheck;
                if (room != null && (room.inTruck || room.inExtractionPoint)) continue;
                near.Add(o);
            }
            if (near.Count == 0 || !EnsureNear(16f)) return false;
            float until = Time.time + 4f;
            foreach (PhysGrabObject o in near)
            {
                _floating.Add((o, until));
                _protect[o] = until + 3f;   // the fall must not cost money either
                o.rb.WakeUp();
                o.rb.linearVelocity = Vector3.up * Random.Range(0.8f, 1.4f);
                o.rb.angularVelocity = Random.onUnitSphere * 1.5f;
            }
            Show.Act("celebrate", null, "hum");
            Gloat(3f);
            Kit.Info($"poltergeist: {near.Count} valuables afloat by {Director.Name(_her)}");
            return true;
        }

        private void FloatTick()
        {
            for (int i = _floating.Count - 1; i >= 0; i--)
            {
                var f = _floating[i];
                if (f.o == null || f.o.dead || Time.time > f.until || f.o.playerGrabbing.Count > 0) { _floating.RemoveAt(i); continue; }
                f.o.OverrideZeroGravity(0.2f);
                f.o.rb.linearVelocity *= 0.98f;
            }
        }

        /// <summary>Your view is pulled round to where she is waving from.</summary>
        private bool MadeYouLook()
        {
            Vector3 p = PlayerUtil.Pos(_her), view = Nav.ViewForward(_her);
            float first = Random.value < 0.5f ? 1f : -1f;
            foreach (float side in new[] { first, -first })
            {
                Vector3 want = p + Quaternion.AngleAxis(side * Random.Range(80f, 130f), Vector3.up) * view * Random.Range(2.5f, 4.5f);
                if (!Nav.Sample(_filter, want, 0.6f, out Vector3 spot) || Mathf.Abs(spot.y - p.y) > 0.8f) continue;
                if (!Nav.Clear(Nav.Head(_her), spot + Vector3.up * 1.35f)) continue;
                if (!_forced && Nav.Seen(spot)) continue;
                TeleportTo(spot, "made you look");
                Vector3 look = p - spot; look.y = 0f;
                if (look.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(look);
                Net.Look(PlayerUtil.ActorOf(_her), spot + Vector3.up * 1.35f, 1.3f);
                Show.Act("wave", Emotes.Heart, "giggle");
                float until = Time.time + 2.8f;
                StartJob("making your darling look", now =>
                {
                    Hold();
                    LookAt(PlayerUtil.Pos(_her));
                    return now > until;
                });
                return true;
            }
            return false;
        }

        private bool Popper()
        {
            if (!EnsureNear(12f)) return false;
            float giveUp = Time.time + 10f, poppedAt = 0f;
            StartJob("bringing your darling a party popper", now =>
            {
                Vector3 p = PlayerUtil.Pos(_her);
                if (poppedAt <= 0f)
                {
                    if (Flat(p) > 2f || Mathf.Abs(p.y - transform.position.y) > 1.3f)
                    {
                        MoveTo(p, Cfg.RunSpeed.Value, 1.6f);
                        return now > giveUp;
                    }
                    Hold();
                    LookAt(p);
                    poppedAt = now;
                    Vector3 face = Nav.Head(_her) + Nav.LookDir(_her) * 0.9f;
                    Net.Burst(face, 0);
                    Net.Sound("bonk", face, 15f);
                    Show.Act("clap", Emotes.Exclaim, "giggle");
                    return false;
                }
                Hold();
                LookAt(p);
                return now > poppedAt + 2f;
            });
            return true;
        }

        private bool BalloonTie()
        {
            if (!EnsureNear(14f)) return false;
            Net.Balloon(PlayerUtil.ActorOf(_her), 45f);
            Show.Act("blush", Emotes.Heart, "giggle");
            Kit.Info("tied a balloon to " + Director.Name(_her));
            return true;
        }
    }
}
