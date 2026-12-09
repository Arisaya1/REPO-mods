using System;
using ExitGames.Client.Photon;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;

namespace MattMod
{
    public static class MattNetwork
    {
        // Custom Photon RaiseEvent codes (safe range 0..199).
        // NOTE: 171-174 are used by PoopMod and 181 by LoudMouthMod -- keep clear of those.
        public const byte EV_MATT_STATE = 191;
        public const byte EV_MATT_NICE_SHOT = 192;
        public const byte EV_MATT_SWING_HIT = 193;
        public const byte EV_PINBALL_ENEMY_HIT = 194;
        public const byte EV_PINBALL_FRIENDLY_FIRE = 195;
        public const byte EV_PINBALL_SFX = 196;

        public const byte SFX_RICOCHET = 1;
        public const byte SFX_SLAM = 2;

        private static bool _hooked;

        public static void EnsureRegistered()
        {
            if (_hooked) return;
            try
            {
                if (PhotonNetwork.NetworkingClient != null)
                {
                    PhotonNetwork.NetworkingClient.EventReceived += OnPhotonEvent;
                    _hooked = true;
                    Plugin.Log.LogInfo("[MattNetwork] Subscribed to PhotonNetworkingClient.EventReceived.");
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[MattNetwork] Could not subscribe yet: {ex.Message}");
            }
        }

        public static void SendMattState(MattBrain matt, MattAnimState state)
        {
            if (matt == null) return;
            matt.ApplySyncedVisualState(state);
            if (!SemiFunc.IsMultiplayer() || !PhotonNetwork.InRoom) return;
            object[] payload = { matt.ViewID, (byte)state };
            RaiseToOthers(EV_MATT_STATE, payload);
        }

        public static void SendNiceShot(MattBrain matt, Vector3 pos)
        {
            Transform follow = matt != null ? matt.BodyTransform : null;
            if (matt != null)
                matt.ApplySyncedVisualState(MattAnimState.Warning);

            ModAudio.PlayPositional(
                ModAudio.NiceShotClip,
                follow != null ? follow.position : pos,
                MattConfig.NiceShotVolume.Value,
                MattConfig.NiceShotRange.Value,
                1.0f,
                follow);

            if (!SemiFunc.IsMultiplayer() || !PhotonNetwork.InRoom) return;
            int viewId = matt != null ? matt.ViewID : 0;
            object[] payload = { viewId, pos };
            RaiseToOthers(EV_MATT_NICE_SHOT, payload);
        }

        public static void SendSwingHit(MattBrain matt, PlayerAvatar targetPlayer, int targetPlayerViewId, Vector3 hitPos, Vector3 launchDir)
        {
            int mattViewId = matt != null ? matt.ViewID : 0;

            // Play crack SFX + camera shake locally
            if (matt != null)
                matt.TriggerSwingVisual();

            ModAudio.PlayPositional(
                ModAudio.BatCrackClip,
                hitPos,
                MattConfig.SfxVolume.Value,
                28f,
                UnityEngine.Random.Range(0.95f, 1.05f));

            try { SemiFunc.CameraShakeImpactDistance(hitPos, 6f, 0.35f, 2f, 16f); } catch { }

            // Launch pinball directly if target is the local player (works in both SP with viewId=0 and MP host!)
            var local = PlayerAvatar.instance;
            if (local != null && (targetPlayer == local || (local.photonView != null && local.photonView.ViewID == targetPlayerViewId && targetPlayerViewId != 0)))
            {
                MattPinballManager.StartPinball(local, launchDir, mattViewId, hitPos);
            }

            if (!SemiFunc.IsMultiplayer() || !PhotonNetwork.InRoom) return;
            object[] payload = { mattViewId, targetPlayerViewId, hitPos, launchDir };
            RaiseToOthers(EV_MATT_SWING_HIT, payload);
        }

        public static void SendPinballEnemyHit(int enemyViewId, int damage, Vector3 hitDir, float speed, Vector3 hitPos)
        {
            object[] payload = { enemyViewId, damage, hitDir, speed, hitPos };
            if (SemiFunc.IsMasterClientOrSingleplayer())
            {
                HandlePinballEnemyHit(payload);
            }
            else if (SemiFunc.IsMultiplayer() && PhotonNetwork.InRoom)
            {
                PhotonNetwork.RaiseEvent(
                    EV_PINBALL_ENEMY_HIT,
                    payload,
                    new RaiseEventOptions { Receivers = ReceiverGroup.MasterClient },
                    SendOptions.SendReliable);
            }
        }

        public static void SendFriendlyFireHit(int attackerViewId, int victimViewId, int damage, Vector3 hitDir, float speed, Vector3 hitPos)
        {
            object[] payload = { attackerViewId, victimViewId, damage, hitDir, speed, hitPos };
            if (!SemiFunc.IsMultiplayer() || !PhotonNetwork.InRoom)
            {
                HandleFriendlyFireHit(payload);
                return;
            }
            PhotonNetwork.RaiseEvent(
                EV_PINBALL_FRIENDLY_FIRE,
                payload,
                new RaiseEventOptions { Receivers = ReceiverGroup.All },
                SendOptions.SendReliable);
        }

        public static void SendPinballSfx(byte kind, Vector3 pos, float pitch)
        {
            object[] payload = { kind, pos, pitch };
            HandlePinballSfx(payload);
            RaiseToOthers(EV_PINBALL_SFX, payload, reliable: false);
        }

        private static void RaiseToOthers(byte code, object[] payload, bool reliable = true)
        {
            if (!SemiFunc.IsMultiplayer() || !PhotonNetwork.InRoom) return;
            try
            {
                PhotonNetwork.RaiseEvent(
                    code,
                    payload,
                    new RaiseEventOptions { Receivers = ReceiverGroup.Others },
                    reliable ? SendOptions.SendReliable : SendOptions.SendUnreliable);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[MattNetwork] RaiseEvent {code} failed: {ex.Message}");
            }
        }

        private static void OnPhotonEvent(EventData ev)
        {
            if (ev == null) return;
            try
            {
                switch (ev.Code)
                {
                    case EV_MATT_STATE:
                        HandleMattState(ev.CustomData as object[]);
                        break;
                    case EV_MATT_NICE_SHOT:
                        HandleNiceShot(ev.CustomData as object[]);
                        break;
                    case EV_MATT_SWING_HIT:
                        HandleSwingHit(ev.CustomData as object[]);
                        break;
                    case EV_PINBALL_ENEMY_HIT:
                        if (SemiFunc.IsMasterClientOrSingleplayer())
                            HandlePinballEnemyHit(ev.CustomData as object[]);
                        break;
                    case EV_PINBALL_FRIENDLY_FIRE:
                        HandleFriendlyFireHit(ev.CustomData as object[]);
                        break;
                    case EV_PINBALL_SFX:
                        HandlePinballSfx(ev.CustomData as object[]);
                        break;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"[MattNetwork] Error handling event {ev.Code}: {ex}");
            }
        }

        private static MattBrain FindMatt(int viewId)
        {
            if (viewId <= 0)
                return MattBrain.ActiveMatts.Count > 0 ? MattBrain.ActiveMatts[0] : null;
            foreach (var b in MattBrain.ActiveMatts)
            {
                if (b != null && b.ViewID == viewId) return b;
            }
            var pv = PhotonView.Find(viewId);
            return pv != null ? pv.GetComponentInParent<EnemyParent>()?.GetComponentInChildren<MattBrain>() : null;
        }

        private static void HandleMattState(object[] data)
        {
            // Defensive: ignore payloads that aren't ours (e.g. another mod reusing the code).
            if (data == null || data.Length < 2 || !(data[1] is byte)) return;
            int viewId = Convert.ToInt32(data[0]);
            var state = (MattAnimState)(byte)data[1];
            var matt = FindMatt(viewId);
            if (matt != null)
                matt.ApplySyncedVisualState(state);
        }

        private static void HandleNiceShot(object[] data)
        {
            if (data == null || data.Length < 2) return;
            int viewId = Convert.ToInt32(data[0]);
            Vector3 pos = (Vector3)data[1];
            var matt = FindMatt(viewId);
            Transform follow = matt != null ? matt.BodyTransform : null;
            if (matt != null)
                matt.ApplySyncedVisualState(MattAnimState.Warning);

            ModAudio.PlayPositional(
                ModAudio.NiceShotClip,
                follow != null ? follow.position : pos,
                MattConfig.NiceShotVolume.Value,
                MattConfig.NiceShotRange.Value,
                1.0f,
                follow);
        }

        private static void HandleSwingHit(object[] data)
        {
            if (data == null || data.Length < 4) return;
            int mattViewId = Convert.ToInt32(data[0]);
            int targetViewId = Convert.ToInt32(data[1]);
            Vector3 hitPos = (Vector3)data[2];
            Vector3 launchDir = (Vector3)data[3];

            var matt = FindMatt(mattViewId);
            if (matt != null)
                matt.TriggerSwingVisual();

            ModAudio.PlayPositional(
                ModAudio.BatCrackClip,
                hitPos,
                MattConfig.SfxVolume.Value,
                28f,
                UnityEngine.Random.Range(0.95f, 1.05f));

            try { SemiFunc.CameraShakeImpactDistance(hitPos, 6f, 0.35f, 2f, 16f); } catch { }

            var local = PlayerAvatar.instance;
            if (local != null && local.photonView != null && local.photonView.ViewID == targetViewId)
            {
                MattPinballManager.StartPinball(local, launchDir, mattViewId, hitPos);
            }
        }

        private static void HandlePinballEnemyHit(object[] data)
        {
            if (data == null || data.Length < 5) return;
            int enemyViewId = Convert.ToInt32(data[0]);
            int damage = Convert.ToInt32(data[1]);
            Vector3 hitDir = (Vector3)data[2];
            float speed = Convert.ToSingle(data[3]);
            Vector3 hitPos = (Vector3)data[4];

            var pv = PhotonView.Find(enemyViewId);
            if (pv == null) return;
            var enemy = pv.GetComponentInParent<EnemyParent>()?.Enemy ?? pv.GetComponent<Enemy>();
            if (enemy == null || enemy.Health == null || enemy.Health.dead) return;

            Plugin.Log.LogInfo($"[MattPinball] Host applying {damage} exponential momentum dmg (speed={speed:F1} m/s) to '{enemy.EnemyParent?.enemyName ?? enemy.name}'");
            enemy.Health.Hurt(damage, hitDir.normalized);

            if (enemy.HasStateStunned && enemy.StateStunned != null && speed >= 10f)
            {
                float stunTime = Mathf.Clamp((speed - 8f) * 0.12f, 0.8f, 3.0f);
                enemy.StateStunned.Set(stunTime);
            }
            if (enemy.HasRigidbody && enemy.Rigidbody != null && enemy.Rigidbody.rb != null)
            {
                float impulse = MattConfig.ImpactKnockbackForce.Value * Mathf.Clamp(speed / 16f, 0.6f, 2.5f);
                enemy.Rigidbody.rb.AddForce((hitDir.normalized + Vector3.up * 0.35f).normalized * impulse, ForceMode.Impulse);
            }

            SendPinballSfx(SFX_SLAM, hitPos, Mathf.Clamp(0.8f + speed * 0.015f, 0.8f, 1.4f));
        }

        private static void HandleFriendlyFireHit(object[] data)
        {
            if (data == null || data.Length < 6) return;
            int attackerViewId = Convert.ToInt32(data[0]);
            int victimViewId = Convert.ToInt32(data[1]);
            int damage = Convert.ToInt32(data[2]);
            Vector3 hitDir = (Vector3)data[3];
            float speed = Convert.ToSingle(data[4]);
            Vector3 hitPos = (Vector3)data[5];

            var local = PlayerAvatar.instance;
            if (local == null || local.photonView == null || local.photonView.ViewID != victimViewId)
                return;
            if (local.isDisabled || local.playerHealth == null)
                return;

            if (MattPinballManager.IsLocalPlayerProtected)
            {
                Plugin.Log.LogInfo($"[MattPinball] Friendly-fire hit ({damage} dmg) blocked because local player is also pinball-protected.");
                return;
            }

            Plugin.Log.LogInfo($"[MattPinball] Local player hit by pinballing teammate (view={attackerViewId})! Taking {damage} friendly-fire dmg at speed={speed:F1} m/s");
            local.playerHealth.invincibleTimer = 0f;
            local.playerHealth.Hurt(damage, false, -1, false);

            if (local.tumble != null)
            {
                local.tumble.TumbleRequest(true, false);
                local.tumble.TumbleOverrideTime(Mathf.Clamp(0.8f + speed * 0.04f, 1.0f, 2.5f));
                Vector3 knock = (hitDir.normalized + Vector3.up * 0.35f).normalized * (MattConfig.ImpactKnockbackForce.Value * Mathf.Clamp(speed / 14f, 0.7f, 2.4f));
                local.tumble.TumbleForce(knock);
                local.tumble.TumbleTorque(UnityEngine.Random.onUnitSphere * 12f);
            }

            try { SemiFunc.CameraShakeImpact(7f, 0.35f); } catch { }
            SendPinballSfx(SFX_SLAM, hitPos, Mathf.Clamp(0.85f + speed * 0.015f, 0.85f, 1.4f));
        }

        private static void HandlePinballSfx(object[] data)
        {
            if (data == null || data.Length < 3) return;
            byte kind = Convert.ToByte(data[0]);
            Vector3 pos = (Vector3)data[1];
            float pitch = Convert.ToSingle(data[2]);

            AudioClip clip = kind == SFX_SLAM ? ModAudio.ImpactSlamClip : ModAudio.RicochetBoingClip;
            ModAudio.PlayPositional(clip, pos, MattConfig.SfxVolume.Value, kind == SFX_SLAM ? 26f : 22f, pitch);
        }
    }
}
