using System;
using System.Collections;
using UnityEngine;
using Random = UnityEngine.Random;

namespace LoudMouthMod
{
    /// <summary>
    /// The "you exploded" effect. The bang itself (fire, smoke, light, sound, camera shake) is the game's own
    /// ParticleScriptExplosion.Spawn, called in visual-only mode with zero damage, so it never hurts or kills anybody by itself.
    /// What happens to the player who exploded is done separately on their own client (the game only lets the owner do it):
    /// a ragdoll launch, and a damage amount that is always cut down so they keep at least 1 HP, plus a short invincibility
    /// while they tumble so landing can't finish them off.
    /// </summary>
    internal static class Explosion
    {
        private static ParticleScriptExplosion _source;
        private static float _nextTry;
        private static bool _warned;

        // Finds a vanilla explosion component to borrow the effect from: any live one in the level first, then a loaded
        // prefab, then the explosive grenade item. Retried every 2 s because items/prefabs load lazily.
        private static ParticleScriptExplosion FindSource()
        {
            if (_source != null) return _source;
            if (Time.time < _nextTry) return null;
            _nextTry = Time.time + 2f;

            ParticleScriptExplosion found = null; string how = "";
            foreach (var p in Resources.FindObjectsOfTypeAll<ParticleScriptExplosion>())
            {
                if (p == null) continue;
                if (p.gameObject.scene.IsValid()) { found = p; how = "live '" + p.name + "'"; break; }
                if (found == null) { found = p; how = "loaded prefab '" + p.name + "'"; }
            }

            if (found == null)
            {
                try
                {
                    var dict = StatsManager.instance != null ? StatsManager.instance.itemDictionary : null;
                    if (dict != null)
                    {
                        foreach (var kv in dict)
                        {
                            var item = kv.Value;
                            if (item == null || item.prefab == null || !item.prefab.IsValid()) continue;
                            var pf = item.prefab.Prefab;
                            if (pf == null) continue;
                            var pse = pf.GetComponentInChildren<ParticleScriptExplosion>(true);
                            if (pse == null) continue;
                            found = pse; how = "item '" + kv.Key + "'";
                            if (kv.Key.IndexOf("explosive", StringComparison.OrdinalIgnoreCase) >= 0) break;
                        }
                    }
                }
                catch (Exception e) { LoudMouthPlugin.Log.LogWarning("[LoudMouth] item search for an explosion failed: " + e.Message); }
            }

            if (found != null)
            {
                _source = found;
                LoudMouthPlugin.Log.LogInfo("[LoudMouth] explosion effect borrowed from " + how);
            }
            return _source;
        }

        /// <summary>Plays the explosion at a position on this client. Visual, sound and camera shake only: no damage.</summary>
        internal static bool Spawn(Vector3 pos)
        {
            var src = FindSource();
            if (src == null)
            {
                if (!_warned) { _warned = true; LoudMouthPlugin.Log.LogWarning("[LoudMouth] no vanilla explosion found yet, the bang will be skipped (the launch still happens)"); }
                return false;
            }
            try
            {
                // position, size, damage, enemyDamage, forceMulti, onlyParticleEffect, disableSound, shakeMultiplier, investigateRadius
                src.Spawn(pos, LoudMouthPlugin.cfgExplodeSize.Value, 0, 0, 1f, true, false, 1f, 0f);
                return true;
            }
            catch (Exception e)
            {
                LoudMouthPlugin.Log.LogError("[LoudMouth] explosion Spawn failed: " + e);
                _source = null;
                return false;
            }
        }

        /// <summary>Damage to the local player that can never kill: it is cut down so at least 1 HP is left.</summary>
        internal static void HurtSafe(PlayerAvatar av)
        {
            var ph = av != null ? av.playerHealth : null;
            if (ph == null) return;

            int want = LoudMouthPlugin.cfgExplodeDamage.Value;
            int dmg = Mathf.Min(want, ph.health - 1);
            if (dmg > 0)
            {
                ph.invincibleTimer = 0f;
                ph.Hurt(dmg, false, -1, false);
            }
            // landing and tumbling must not finish them off either
            ph.InvincibleSet(LoudMouthPlugin.cfgTumbleSeconds.Value + 1f);
            LoudMouthPlugin.Log.LogInfo("[LoudMouth] exploded: wanted " + want + " damage, dealt " + Mathf.Max(0, dmg) + " (health now " + ph.health + ")");
        }

        /// <summary>Throws the local player up and a bit backwards as a ragdoll, then lets them get up again.</summary>
        internal static IEnumerator Launch(PlayerAvatar av, Vector3 back)
        {
            float force = LoudMouthPlugin.cfgLaunchForce.Value;
            if (force <= 0f || av == null) yield break;
            var tumble = av.tumble;
            if (tumble == null) yield break;

            float secs = Mathf.Max(0.5f, LoudMouthPlugin.cfgTumbleSeconds.Value);
            tumble.TumbleRequest(true, false);
            tumble.TumbleOverrideTime(secs);
            yield return new WaitForSeconds(0.1f);               // let the tumble start before pushing

            if (av == null || tumble == null || av.isDisabled) yield break;
            tumble.TumbleForce((Vector3.up + back * 0.35f) * force);
            tumble.TumbleTorque(Random.onUnitSphere * force * 0.5f);

            yield return new WaitForSeconds(secs);
            if (av != null && tumble != null && !av.isDisabled) tumble.TumbleRequest(false, false);
        }
    }
}
