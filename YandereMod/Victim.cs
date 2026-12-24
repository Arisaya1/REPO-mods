using System.Collections;
using RepoModKit;
using UnityEngine;

namespace YandereMod
{
    /// <summary>Damage and launch, always applied on the victim's own client.</summary>
    internal static class Victim
    {
        private static PhysicsMaterial _bouncy;

        internal static void Apply(int kind, Vector3 dir)
        {
            PlayerAvatar av = SemiFunc.PlayerAvatarLocal();
            if (!PlayerUtil.Alive(av)) return;
            bool bat = kind == Net.HitBat;

            PlayerHealth hp = av.playerHealth;
            if (hp != null)
            {
                int dmg = bat ? Cfg.BatDamage.Value : Cfg.ThrowDamage.Value;
                if (!Cfg.CanKill.Value) dmg = Mathf.Min(dmg, hp.health - 1);
                if (dmg > 0)
                {
                    int before = hp.health;
                    hp.invincibleTimer = 0f;
                    hp.Hurt(dmg, false, -1, false);
                    Kit.Info($"victim: {dmg} damage, health {before} -> {hp.health}");
                }
            }

            dir.y = 0f;
            dir = dir.sqrMagnitude > 0.01f ? dir.normalized : -av.transform.forward;
            Vector3 push = bat
                ? dir * Cfg.BatForce.Value + Vector3.up * Cfg.BatUpForce.Value
                : dir * Cfg.ThrowKnockback.Value + Vector3.up * (Cfg.ThrowKnockback.Value * 0.4f);
            Vector3 spin = Vector3.Cross(Vector3.up, dir) * (bat ? Cfg.BatSpin.Value : 3f) + Random.onUnitSphere * (bat ? Cfg.BatSpin.Value * 0.4f : 1f);
            Runner.Instance.StartCoroutine(Launch(av, push, spin, bat ? 2.6f : 0.8f, bat, Cfg.ImpactDamage.Value));
            SemiFunc.CameraShake(bat ? 8f : 3f, bat ? 0.5f : 0.2f);
        }

        /// <summary>Trap or shove: small damage that can never kill, then a short tumble.</summary>
        internal static void Prank(Vector3 push, int damage, float seconds, float spin)
        {
            PlayerAvatar av = SemiFunc.PlayerAvatarLocal();
            if (!PlayerUtil.Alive(av)) return;
            PlayerHealth hp = av.playerHealth;
            if (hp != null && damage > 0)
            {
                damage = Mathf.Min(damage, hp.health - 1);
                if (damage > 0)
                {
                    int before = hp.health;
                    hp.invincibleTimer = 0f;
                    hp.Hurt(damage, false, -1, false);
                    Kit.Info($"victim: prank {damage} damage, health {before} -> {hp.health}");
                }
            }
            Vector3 torque = Random.onUnitSphere * spin;
            Runner.Instance.StartCoroutine(Launch(av, push, torque, seconds, false, 0));
            SemiFunc.CameraShake(4f, 0.3f);
        }

        /// <summary>Her apology: heal, or (negative) a fake that hurts but never kills.</summary>
        internal static void Help(int amount)
        {
            PlayerAvatar av = SemiFunc.PlayerAvatarLocal();
            if (!PlayerUtil.Alive(av) || av.playerHealth == null) return;
            PlayerHealth hp = av.playerHealth;
            int before = hp.health;
            if (amount > 0) hp.Heal(amount, true);
            else
            {
                int dmg = Mathf.Min(-amount, hp.health - 1);
                if (dmg <= 0) return;
                hp.invincibleTimer = 0f;
                hp.Hurt(dmg, false, -1, false);
                SemiFunc.CameraShake(5f, 0.35f);
            }
            Kit.Info($"victim: her help, health {before} -> {hp.health}");
        }

        private static IEnumerator Launch(PlayerAvatar av, Vector3 push, Vector3 spin, float seconds, bool bat, int impactDamage)
        {
            PlayerTumble t = av.tumble;
            if (t == null) { Kit.Warn("victim has no PlayerTumble"); yield break; }
            t.TumbleRequest(true, false);
            t.TumbleOverrideTime(seconds);
            // the swing itself is the damage: wall impacts add nothing unless configured
            t.ImpactHurtSet(seconds + 0.5f, impactDamage);
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            if (t == null) yield break;

            t.TumbleForce(push);
            t.TumbleTorque(spin);
            if (bat && t.physGrabObject != null)
            {
                if (_bouncy == null)
                    _bouncy = new PhysicsMaterial("YumiBounce")
                    {
                        bounciness = Mathf.Clamp01(Cfg.Bounciness.Value),
                        dynamicFriction = 0.1f,
                        staticFriction = 0.1f,
                        bounceCombine = PhysicsMaterialCombine.Maximum
                    };
                t.physGrabObject.OverrideMaterial(_bouncy, seconds);
            }
            Kit.Info($"victim: tumble push {push}, spin {spin.magnitude:0.0}, tumbling {t.isTumbling}");

            yield return new WaitForSeconds(0.15f);
            if (t == null || t.rb == null) yield break;
            float speed = t.rb.linearVelocity.magnitude;
            Kit.Info($"victim: speed after launch {speed:0.0} m/s, tumbling {t.isTumbling}");
            // if the game's force did next to nothing (physics is ours as host), push the body directly
            if (bat && LevelState.IsHost && speed < 3f && !t.rb.isKinematic)
            {
                t.rb.AddForce(push * 0.6f, ForceMode.VelocityChange);
                Kit.Info("victim: tumble force was weak, applied a direct velocity change");
            }
        }
    }
}
