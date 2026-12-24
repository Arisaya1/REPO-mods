using System.Collections.Generic;
using RepoModKit;
using UnityEngine;

namespace YandereMod
{
    /// <summary>
    /// Loot errands. A carried valuable is held kinematic in front of her with the game's own indestructible /
    /// break-effect / impact overrides refreshed every physics tick, and let go the moment anyone grabs it.
    /// </summary>
    internal sealed partial class Brain
    {
        private PhysGrabObject _loot;          // errand target
        private PhysGrabObject _held;          // in her hands
        private PhysGrabObjectImpactDetector _heldDetector;
        private bool _heldHurtDisable, _heldObstacle;
        private Vector3 _holdOffset;
        private float _nextLoot, _nextCartScan, _nextShield;
        private PhysGrabCart _cart;

        private PhysGrabObject _thrown;
        private PlayerAvatar _thrownAt;
        private float _thrownUntil;
        private bool _thrownHurtDisable;

        private readonly Dictionary<PhysGrabObject, float> _skip = new Dictionary<PhysGrabObject, float>();
        private readonly Dictionary<PhysGrabObject, float> _protect = new Dictionary<PhysGrabObject, float>();
        private readonly List<PhysGrabObject> _expired = new List<PhysGrabObject>();
        private static readonly Collider[] Near = new Collider[48];

        /// <summary>Helpful errands (0-1 strikes). Nudging and throwing are picked by the mischief director.</summary>
        private void Errands(float now)
        {
            if (now < _nextLoot) return;
            _nextLoot = now + 3f;
            _loot = FindLoot(PlayerUtil.Pos(_her), 10f);
            // at 1 strike she would rather watch than help
            if (_loot != null) { _nextLoot = now + Cfg.LootCooldown.Value * (Mood.Strikes > 0 ? 2f : 1f); Go(S.FetchLoot, "fetching " + _loot.name); }
        }

        private bool Usable(PhysGrabObject o) =>
            o != null && o.gameObject.activeInHierarchy && !o.dead && o.rb != null && !o.grabbed && o.playerGrabbing.Count == 0;

        private PhysGrabObject FindLoot(Vector3 around, float radius)
        {
            if (ValuableDirector.instance == null) return null;
            PhysGrabObject best = null;
            float bestDist = radius;
            foreach (ValuableObject v in ValuableDirector.instance.valuableList)
            {
                if (v == null) continue;
                PhysGrabObject o = v.physGrabObject != null ? v.physGrabObject : v.GetComponent<PhysGrabObject>();
                if (!Usable(o)) continue;
                float d = Vector3.Distance(o.transform.position, around);
                if (d >= bestDist) continue;
                if (v.volumeType != ValuableVolume.Type.Tiny && v.volumeType != ValuableVolume.Type.Small) continue;
                if (o.rb.mass > Cfg.MaxCarryMass.Value || o.rb.linearVelocity.sqrMagnitude > 0.25f) continue;
                if (o.impactDetector != null && o.impactDetector.inCart) continue;
                RoomVolumeCheck room = v.roomVolumeCheck;
                if (room != null && (room.inTruck || room.inExtractionPoint)) continue;
                if (_skip.TryGetValue(o, out float until) && Time.time < until) continue;
                // only what she can actually stand next to (shelved loot used to strand her)
                if (!Nav.Sample(_filter, o.transform.position, 1.8f, out Vector3 floor) || o.transform.position.y - floor.y > 1.6f ||
                    PlayerUtil.FlatDist(floor, o.transform.position) > 1.1f) continue;
                best = o;
                bestDist = d;
            }
            return best;
        }

        private void Fetch(float now)
        {
            bool toThrow = _state == S.FetchThrow;
            if (!Usable(_loot) || (toThrow ? !PrankMood : Mood.Strikes > 1)) { Go(S.Follow, "errand cancelled"); return; }
            Vector3 p = _loot.transform.position;
            MoveTo(p, Cfg.FollowSpeed.Value, 0.6f);
            if (PlayerUtil.FlatDist(transform.position, p) < 1.3f && Mathf.Abs(p.y - transform.position.y) < 2f)
            {
                PickUp(_loot);
                if (toThrow) Go(S.Aim, "got something to throw");
                else { Show.Sound("hum"); Go(S.CarryLoot, "picked up"); }
            }
            else if (Elapsed > 12f)
            {
                _skip[_loot] = now + 60f;
                Go(S.Follow, "could not reach loot");
            }
        }

        private void PickUp(PhysGrabObject o)
        {
            _held = o;
            _heldDetector = o.impactDetector;
            if (_heldDetector != null)
            {
                _heldHurtDisable = _heldDetector.playerHurtDisable;
                _heldDetector.playerHurtDisable = true;
            }
            ValuableObject v = o.GetComponent<ValuableObject>();
            _heldObstacle = v != null && v.navMeshObstacle != null && v.navMeshObstacle.enabled;
            if (_heldObstacle) v.navMeshObstacle.enabled = false;
            _holdOffset = o.rb.position - o.centerPoint;
            if (o.centerPoint == Vector3.zero || _holdOffset.magnitude > 1.5f) _holdOffset = Vector3.zero;
            Shield(o, 0.5f);
            Kit.Info($"picked up {o.name} (mass {o.rb.mass:0.00}, size {o.boundingBox}, value {(v != null ? v.dollarValueCurrent : 0f):0})");
        }

        private static void Shield(PhysGrabObject o, float seconds)
        {
            o.OverrideIndestructible(seconds);
            o.OverrideBreakEffects(seconds);
            if (o.impactDetector != null) o.impactDetector.ImpactDisable(seconds);
        }

        private void Release(string why, bool still)
        {
            PhysGrabObject o = _held;
            _held = null;
            if (o == null) return;
            if (o == _stolen && why == "grabbed by a player")
            {
                _stolen = null;
                PlayerAvatar thief = o.playerGrabbing.Count > 0 && o.playerGrabbing[0] != null ? o.playerGrabbing[0].playerAvatar : null;
                if (thief != null) Later(0f, () => Offence(thief, "snatched back what she stole"));
            }
            if (_heldDetector != null) _heldDetector.playerHurtDisable = _heldHurtDisable;
            ValuableObject v = o.GetComponent<ValuableObject>();
            if (_heldObstacle && v != null && v.navMeshObstacle != null) v.navMeshObstacle.enabled = true;
            float value = v != null ? v.dollarValueCurrent : 0f;
            o.overrideKinematicTimer = 0f;
            if (o.rb != null)
            {
                o.rb.isKinematic = false;
                if (still && !o.grabbed) { o.rb.linearVelocity = Vector3.zero; o.rb.angularVelocity = Vector3.zero; }
                o.rb.WakeUp();
            }
            _protect[o] = Time.time + 2.5f;
            _skip[o] = Time.time + 90f;
            Kit.Info($"released {o.name} ({why}), value {value:0}");
        }

        private void DropErrand(string why)
        {
            if (_held != null) Release(why, true);
            _loot = null;
            if (_state == S.FetchLoot || _state == S.CarryLoot || _state == S.FetchThrow || _state == S.Aim || _state == S.Nudge ||
                _state == S.Prank)
                Go(S.Follow, why);
        }

        private void Carry(float now)
        {
            if (_held == null) { Go(S.Follow, "nothing in hand"); return; }
            if (Mood.Strikes > 1 || _her == null) { DropErrand("not helping anymore"); return; }
            Vector3 me = PlayerUtil.Pos(_her);

            if (now >= _nextCartScan)
            {
                _nextCartScan = now + 1f;
                _cart = null;
                float best = Cfg.CartRange.Value;
                foreach (PhysGrabCart c in FindObjectsByType<PhysGrabCart>(FindObjectsSortMode.None))
                {
                    float d = Vector3.Distance(c.transform.position, me);
                    if (d < best && c.inCart != null) { best = d; _cart = c; }
                }
            }

            Vector3 goal = _cart != null ? _cart.transform.position : me;
            MoveTo(goal, Cfg.RunSpeed.Value, _cart != null ? 1.1f : 1.2f);
            float left = PlayerUtil.FlatDist(transform.position, goal);
            if (_cart != null && left < 1.8f) Deliver(_cart.inCart.position + Vector3.up * 0.45f, "into the cart");
            else if (_cart == null && left < 1.7f)
            {
                Vector3 towards = transform.position - me; towards.y = 0f;
                Vector3 feet = me + (towards.sqrMagnitude > 0.01f ? towards.normalized : transform.forward) * 0.7f;
                feet = Ground.Ray(feet + Vector3.up, 4f, out RaycastHit hit, transform) ? hit.point : new Vector3(feet.x, me.y, feet.z);
                Deliver(feet + Vector3.up * (Mathf.Clamp(_held.boundingBox.y * 0.5f, 0.05f, 0.5f) + 0.08f), "at your feet");
            }
            else if (Elapsed > 30f)
                Deliver(transform.position + transform.forward * 0.6f + Vector3.up * 0.4f, "gave up, put down here");
        }

        private void Deliver(Vector3 at, string where)
        {
            PhysGrabObject o = _held;
            Release("delivered " + where, true);
            if (o != null)
            {
                o.Teleport(at + _holdOffset, o.transform.rotation);
                if (o.rb != null) { o.rb.linearVelocity = Vector3.zero; o.rb.angularVelocity = Vector3.zero; }
            }
            Go(S.Follow, "delivered");
            React(Feel.Give);
        }

        private void Aim(float now)
        {
            if (_held == null) { Go(S.Follow, "nothing to throw"); return; }
            if (!PrankMood || !PlayerUtil.Alive(_her) || Elapsed > 14f) { DropErrand("throw cancelled"); return; }
            Vector3 p = PlayerUtil.Pos(_her);
            float d = PlayerUtil.FlatDist(transform.position, p);
            bool sight = Nav.Clear(transform.position + Vector3.up * 1.2f, p + Vector3.up);
            if (d > 7f || !sight) { MoveTo(p, Cfg.RunSpeed.Value, 3.5f); return; }
            Hold();
            FacePoint(p, 10f);
            if (Elapsed > 0.8f) Throw(_her);
        }

        private void Throw(PlayerAvatar victim)
        {
            PhysGrabObject o = _held;
            Release("thrown", false);
            if (o == null || o.rb == null) return;
            Vector3 from = o.rb.position;
            Vector3 to = PlayerUtil.Pos(victim) + Vector3.up * 1f;
            float t = Mathf.Clamp(Vector3.Distance(from, to) / 11f, 0.2f, 0.9f);
            o.rb.linearVelocity = (to - from) / t - 0.5f * Physics.gravity * t;
            o.rb.angularVelocity = Random.onUnitSphere * 8f;
            _thrown = o;
            _thrownAt = victim;
            _thrownUntil = Time.time + t + 0.6f;
            if (o.impactDetector != null)
            {
                _thrownHurtDisable = o.impactDetector.playerHurtDisable;
                o.impactDetector.playerHurtDisable = true;   // the hit is ours: fixed damage
            }
            Kit.Info($"threw {o.name} at {Director.Name(victim)}, speed {o.rb.linearVelocity.magnitude:0.0}");
            Show.Act("toss", null, "giggle");
            Go(S.Follow, "threw");
        }

        private void Nudge(float now)
        {
            if (!Usable(_loot) || !PrankMood || Elapsed > 10f) { Go(S.Follow, "nudge cancelled"); return; }
            Vector3 p = _loot.transform.position;
            MoveTo(p, Cfg.FollowSpeed.Value, 0.5f);
            if (PlayerUtil.FlatDist(transform.position, p) > 1.3f) return;
            Vector2 side = Random.insideUnitCircle.normalized * 1.6f;
            _loot.rb.WakeUp();
            _loot.rb.linearVelocity = new Vector3(side.x, 1.4f, side.y);
            _skip[_loot] = now + 45f;
            Kit.Info("nudged " + _loot.name);
            Show.Once("stomp");
            Gloat(0.6f);
            Go(S.Follow, "nudged");
        }

        private void FixedUpdate()
        {
            if (!LevelState.IsHost) return;
            HoldTick();
            ThrownTick();
            ProtectTick();
            HitTick();
            DragTick();
            FloatTick();
        }

        private void HoldTick()
        {
            if (ReferenceEquals(_held, null)) return;
            if (_held == null) { _held = null; Kit.Info("carried valuable is gone"); return; }
            if (_held.dead || !_held.gameObject.activeInHierarchy) { _held = null; return; }
            if (_held.playerGrabbing.Count > 0) { Release("grabbed by a player", false); Go(S.Follow, "taken from her"); return; }

            Shield(_held, 0.5f);
            _held.OverrideKinematic(0.2f);
            Rigidbody rb = _held.rb;
            if (!rb.isKinematic) rb.isKinematic = true;
            float height = Mathf.Clamp(_held.boundingBox.y * 0.5f, 0f, 0.4f);
            Vector3 target = transform.position + transform.forward * 0.45f + Vector3.up * (0.85f + height * 0.5f) + _holdOffset;
            rb.MovePosition(Vector3.Distance(rb.position, target) > 2f ? target : Vector3.Lerp(rb.position, target, 0.6f));

            // don't let what she carries chip the loot it passes
            if (Time.time < _nextShield) return;
            _nextShield = Time.time + 0.25f;
            int n = Physics.OverlapSphereNonAlloc(target, 0.8f, Near);
            for (int i = 0; i < n; i++)
            {
                PhysGrabObject other = Near[i] != null ? Near[i].GetComponentInParent<PhysGrabObject>() : null;
                if (other != null && other != _held && other.GetComponent<ValuableObject>() != null) other.OverrideIndestructible(0.6f);
            }
        }

        private void ThrownTick()
        {
            if (ReferenceEquals(_thrown, null)) return;
            bool done = _thrown == null || Time.time > _thrownUntil || _thrown.playerGrabbing.Count > 0;
            if (!done && PlayerUtil.Alive(_thrownAt))
            {
                Vector3 feet = PlayerUtil.Pos(_thrownAt);
                Vector3 at = _thrown.rb.position;
                Vector3 closest = new Vector3(feet.x, Mathf.Clamp(at.y, feet.y, feet.y + 1.5f), feet.z);
                if (Vector3.Distance(at, closest) < 0.7f)
                {
                    Vector3 dir = closest - transform.position; dir.y = 0f;
                    Net.Hit(PlayerUtil.ActorOf(_thrownAt), dir.normalized, Net.HitThrow, at);
                    React(Feel.Laugh);
                    done = true;
                }
            }
            if (!done) return;
            if (_thrown != null && _thrown.impactDetector != null) _thrown.impactDetector.playerHurtDisable = _thrownHurtDisable;
            _thrown = null;
        }

        private void ProtectTick()
        {
            if (_protect.Count == 0) return;
            _expired.Clear();
            foreach (var kv in _protect)
            {
                if (kv.Key == null || Time.time > kv.Value) _expired.Add(kv.Key);
                else Shield(kv.Key, 0.3f);
            }
            foreach (PhysGrabObject o in _expired) _protect.Remove(o);
        }
    }
}
