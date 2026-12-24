using System.Collections.Generic;
using RepoModKit;
using UnityEngine;

namespace YandereMod
{
    /// <summary>The two door pranks: one door slammed in the way, or the whole room shut with both of them inside.</summary>
    internal sealed partial class Brain
    {
        private bool MayLock(out string why)
        {
            why = DoorLock.Refuse(_her, _forced);
            if (why == null) return true;
            Kit.Info("no door lock: " + why);
            return false;
        }

        private void LockDoors(List<DoorLock.Door> doors)
        {
            float seconds = DoorLock.Lock(doors, _her);
            _nextMischief = Mathf.Max(_nextMischief, Time.time + seconds + 10f);
        }

        private bool LockDoor()
        {
            if (!MayLock(out _) || !DoorLock.Ahead(_her, _filter, Heading(), out DoorLock.Door door) || !EnsureNear(14f)) return false;
            float slam = Time.time + 0.5f, end = 0f;
            Arms(0.7f);
            StartJob("slamming a door in your darling's way", now =>
            {
                Hold();
                LookAt(door.Center);
                if (end > 0f) return now > end;
                if (now < slam) return false;
                if (door.Hinge == null || !DoorLock.Clear(door) || !MayLock(out _)) return true;
                LockDoors(new List<DoorLock.Door> { door });
                Show.Act("shush", Emotes.Heart, "giggle");
                end = now + 3.5f;
                return false;
            });
            return true;
        }

        private bool LockIn()
        {
            if (!MayLock(out _)) return false;
            if (DoorLock.Room(_her, _filter, out string no) == null) { Kit.Info("no lock-in: " + no); return false; }

            float giveUp = Time.time + 9f, nextTry = 0f;
            bool locked = false, slipped = false;
            StartJob("shutting yourself in a room alone with your darling", now =>
            {
                Vector3 p = PlayerUtil.Pos(_her);
                if (!locked)
                {
                    bool beside = Flat(p) < 2.8f && Mathf.Abs(p.y - transform.position.y) < 1.2f &&
                                  Nav.Clear(transform.position + Vector3.up, p + Vector3.up);
                    if (!beside)
                    {
                        MoveTo(p, Cfg.RunSpeed.Value, 1.5f);
                        if (now < giveUp) return false;
                        if (slipped) return now > giveUp + 4f;
                        if (!Nav.SpotNear(_filter, p, 1.2f, 2.4f, false, out Vector3 spot)) return true;
                        slipped = true;
                        TeleportTo(spot, "slipping in beside her darling");
                        return false;
                    }
                    Hold();
                    LookAt(p);
                    if (now < nextTry) return false;
                    nextTry = now + 0.5f;
                    if (!MayLock(out _)) return true;
                    int shut = ShutRoom(_her, out bool stop);
                    if (shut == 0) return stop || now > giveUp + 4f;
                    locked = true;
                    Show.Act("shush", Emotes.Heart, "giggle");
                    return false;
                }
                if (Flat(p) > 2.2f) MoveTo(p, Cfg.FollowSpeed.Value, 1.5f);
                else Hold();
                LookAt(p);
                return !DoorLock.Active;
            });
            // however this ends (cancelled, sweet-talked down, debug key), the doors open with it
            _job.End = () => { if (locked) DoorLock.Release("she stopped"); };
            return true;
        }

        /// <summary>Shut every door of the room they are in. 0 doors: not now (`stop` = not in this room at all).</summary>
        private int ShutRoom(PlayerAvatar who, out bool stop)
        {
            stop = false;
            List<DoorLock.Door> room = DoorLock.Room(who, _filter, out string why);
            if (room == null) { Kit.Info("lock-in abandoned: " + why); stop = true; return 0; }
            // a door between them, or someone standing in one, is left alone
            Vector3 p = PlayerUtil.Pos(who);
            List<DoorLock.Door> doors = room.FindAll(d => DoorLock.Clear(d) && !DoorLock.Separates(d, transform.position, p));
            if (doors.Count == 0) return 0;
            LockDoors(doors);
            Kit.Info($"LOCK-IN with {Director.Name(who)} ({doors.Count} of {room.Count} doors)");
            return doors.Count;
        }

        /// <summary>Sweet-talked out of a rage: sometimes she wants you all to herself for a moment.</summary>
        private void LockInAfterRage()
        {
            if (_state != S.Follow || Mood.Strikes < 2 || Mood.Strikes > 3 || !PlayerUtil.Alive(_her) || !Cfg.Mischief.Value) return;
            TryPrank(Prank.LockIn);
        }
    }
}
