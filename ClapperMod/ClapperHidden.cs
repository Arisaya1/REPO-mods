using HarmonyLib;
using Photon.Pun;
using UnityEngine;

namespace Clapper
{
    /// <summary>
    /// Rides along on the game's own EnemyHidden. The game still does the hunting, grabbing and
    /// carrying (so the victim is moved by the game's own code, no teleport hacks). This only:
    ///  - stops the carry after N metres and holds the victim in the air,
    ///  - plays the sound and jerks the victim up/down on every audio spike,
    ///  - lets go when another player looks at it.
    /// Runs on every client; the host owns the decisions.
    /// </summary>
    internal class ClapperHold : MonoBehaviour
    {
        internal EnemyHidden hidden;
        private PhotonView _view;
        private AudioSource _audio;

        private EnemyHidden.State _lastState = EnemyHidden.State.Spawn;
        private Vector3 _pickupPosition;
        private float _holdTime;
        private float _lastAudioTime;
        private int _holdSeed;
        private float _seenCheckTimer;
        private bool _seenReported;
        private float _stallTimer;
        private Vector3 _stallCheckPosition;

        internal bool Holding;
        internal bool AllowRelease;

        private bool IsHost { get { return SemiFunc.IsMasterClientOrSingleplayer(); } }
        private bool IsNetworked { get { return SemiFunc.IsMultiplayer() && _view != null && _view.ViewID != 0; } }

        private void Awake()
        {
            hidden = GetComponent<EnemyHidden>();
            if (hidden == null)
                hidden = GetComponentInParent<EnemyHidden>();
            _view = hidden != null ? hidden.photonView : null;

        }

        private bool _chaosSped;

        private void Update()
        {
            if (hidden == null)
                return;

            if (!_chaosSped && ChaosLink.Active)
            {
                _chaosSped = true;
                EnemyParent parent = GetComponentInParent<EnemyParent>();
                if (parent != null)
                {
                    float m = ChaosLink.Multiplier;
                    parent.DespawnedTimeMin /= m;
                    parent.DespawnedTimeMax /= m;
                }
            }

            EnemyHidden.State state = hidden.currentState;

            if (state != _lastState)
            {
                ClapperPlugin.Log.LogInfo($"Hidden state: {_lastState} -> {state}");
                if (state == EnemyHidden.State.PlayerMove)
                {
                    _pickupPosition = hidden.transform.position;
                    Holding = false;
                    AllowRelease = false;
                    _seenReported = false;
                    _stallTimer = 0f;
                    _stallCheckPosition = hidden.transform.position;
                }
                _lastState = state;
            }

            if (state != EnemyHidden.State.PlayerMove && state != EnemyHidden.State.PlayerPickup)
            {
                if (Holding)
                    EndHold();
                return;
            }

            if (state == EnemyHidden.State.PlayerMove && !Holding && !AllowRelease)
            {
                Vector3 flat = hidden.transform.position - _pickupPosition;
                flat.y = 0f;
                bool far = flat.magnitude >= ClapperPlugin.CarryDistance.Value;

                // If it gets stuck or runs out of road before 100 m, hold anyway.
                _stallTimer += Time.deltaTime;
                if (_stallTimer >= 3f)
                {
                    float moved = (hidden.transform.position - _stallCheckPosition).magnitude;
                    bool stalled = moved < 1.0f;
                    _stallTimer = 0f;
                    _stallCheckPosition = hidden.transform.position;
                    if (stalled)
                        far = true;
                }

                if (far)
                    BeginHold();
            }

            if (!Holding)
                return;

            _holdTime += Time.deltaTime;

            // The sound is one-shot through the game's audio system; keep it going for the whole hold.
            if (_audio == null || !_audio.isPlaying)
                StartHoldSound();

            if (IsHost)
            {
                // Keep it planted while it holds the victim.
                if (hidden.enemy != null && hidden.enemy.HasNavMeshAgent && hidden.enemy.NavMeshAgent != null)
                {
                    hidden.enemy.NavMeshAgent.Stop(0.5f);
                    hidden.enemy.NavMeshAgent.ResetPath();
                }

                if (VictimDead())
                {
                    ClapperPlugin.Log.LogInfo("The victim died; letting go.");
                    HostRelease();
                    return;
                }

                // With claps doing damage, death ends it instead of the solo safety release.
                float solo = ClapperPlugin.SoloReleaseSeconds.Value;
                if (ClapperPlugin.SpikeDamage.Value <= 0 && solo > 0f && _holdTime >= solo && !AnyRescuer())
                {
                    ClapperPlugin.Log.LogInfo("No rescuer exists; releasing the victim.");
                    HostRelease();
                    return;
                }
            }

            TickSeen();
            TickLocalShake();
            TickSpray();
        }

        private int _sprayCount;
        private float _nextSprayAt;

        // Every N seconds of shaking, spray a white splat on the surface near it. Each client
        // runs this from its own hold timer with the same seed, so everyone sees the same splats.
        private void TickSpray()
        {
            float interval = ClapperPlugin.SprayInterval.Value;
            if (interval <= 0f || _holdTime < _nextSprayAt)
                return;

            _nextSprayAt += interval;
            int seed = (_view != null ? _view.ViewID : 0) * 7919 + _holdSeed * 131 + _sprayCount++;
            ClapperSpray.SprayAt(hidden.transform.position, seed, ClapperPlugin.SprayLifetime.Value);
        }

        private void BeginHold()
        {
            Holding = true;
            _holdTime = 0f;
            _lastAudioTime = -0.001f;
            _sprayCount = 0;
            _nextSprayAt = 0f; // first splat as soon as the shaking starts
            _holdSeed++;

            StartHoldSound();

            ClapperPlugin.Log.LogInfo("The Clapper stopped and is holding its victim.");
        }

        private void StartHoldSound()
        {
            ModAudio.Stop(_audio);
            // Comes from the Clapper itself: rescuers follow it, it is muffled through walls.
            _audio = ModAudio.Play(ClapperPlugin.CornerClip, hidden.transform, hidden.transform.position, ClapperPlugin.SoundVolume.Value, 90f);
        }

        private void EndHold()
        {
            Holding = false;
            ModAudio.Stop(_audio);
            _audio = null;
        }

        // ------------------------------------------------------------------
        private bool VictimIsLocal()
        {
            return hidden.playerTarget != null && PlayerAvatar.instance != null
                && ReferenceEquals(hidden.playerTarget, PlayerAvatar.instance);
        }

        private bool AnyRescuer()
        {
            foreach (PlayerAvatar player in SemiFunc.PlayerGetAll())
            {
                if (player == null || ReferenceEquals(player, hidden.playerTarget))
                    continue;
                if (player.playerHealth == null || player.playerHealth.health > 0)
                    return true;
            }
            return false;
        }

        private void TickSeen()
        {
            if (_seenReported || VictimIsLocal() || PlayerAvatar.instance == null)
                return;

            _seenCheckTimer -= Time.deltaTime;
            if (_seenCheckTimer > 0f)
                return;
            _seenCheckTimer = 0.1f;

            PlayerAvatar me = PlayerAvatar.instance;
            if (me.playerHealth != null && me.playerHealth.health <= 0)
                return;

            if (!ClapperVision.IsMonsterVisible(hidden.transform, ClapperPlugin.VisionRange.Value))
                return;

            _seenReported = true;
            ClapperPlugin.Log.LogInfo("A player spotted The Clapper.");

            if (IsHost)
                HostRelease();
            else if (IsNetworked)
                _view.RPC(nameof(ClapperRPCSeen), RpcTarget.MasterClient);
        }

        [PunRPC]
        public void ClapperRPCSeen()
        {
            if (IsHost)
                HostRelease();
        }

        private void HostRelease()
        {
            if (!Holding && AllowRelease)
                return;

            AllowRelease = true;
            EndHold();

            // Let the game's own release state drop the player and send the enemy away.
            hidden.UpdateState(EnemyHidden.State.PlayerRelease);
        }

        private bool VictimDead()
        {
            PlayerAvatar victim = hidden.playerTarget;
            if (victim == null)
                return false;
            return victim.isDisabled || (victim.playerHealth != null && victim.playerHealth.health <= 0);
        }

        // Victim's client: camera jolt and damage on every clap in the sound.
        private void TickLocalShake()
        {
            if (_audio == null || !_audio.isPlaying)
                return;

            float now = _audio.time;
            float level = ClapperPlugin.EnvelopeAt(now);

            // Sound restarted from the top: count from zero again.
            if (now < _lastAudioTime)
                _lastAudioTime = -0.001f;
            int claps = ClapperPlugin.SpikesBetween(_lastAudioTime, now);
            _lastAudioTime = now;

            if (claps <= 0 || !VictimIsLocal())
                return;

            SemiFunc.CameraShake(0.9f * ClapperPlugin.ShakeStrength.Value * Mathf.Max(level, 0.5f), 0.15f);

            PlayerHealth health = PlayerAvatar.instance.playerHealth;
            int perClap = _holdTime >= ClapperPlugin.LateDamageAfter.Value
                ? ClapperPlugin.LateSpikeDamage.Value
                : ClapperPlugin.SpikeDamage.Value;
            if (health == null || perClap <= 0 || health.health <= 0)
                return;

            // Clear the post-hit invincibility so back-to-back claps all land.
            health.invincibleTimer = 0f;
            health.Hurt(perClap * claps, false, -1, false);
        }

        /// <summary>Vertical offset applied to the held player, driven by the audio.</summary>
        internal float ShakeOffset()
        {
            if (!Holding || _audio == null || !_audio.isPlaying)
                return 0f;

            return (ClapperPlugin.EnvelopeAt(_audio.time) - 0.2f) * 0.9f * ClapperPlugin.ShakeStrength.Value;
        }
    }

    // ----------------------------------------------------------------------
    // Harmony patches on the game's own enemy
    // ----------------------------------------------------------------------
    [HarmonyPatch(typeof(EnemyHidden), "Awake")]
    internal static class HiddenAwakePatch
    {
        [HarmonyPostfix]
        private static void Postfix(EnemyHidden __instance)
        {
            if (__instance.GetComponent<ClapperHold>() == null)
            {
                __instance.gameObject.AddComponent<ClapperHold>();
                ClapperPlugin.Log.LogInfo("Clapper behaviour attached to a Hidden.");
            }
        }
    }

    /// <summary>While holding, skip the game's "carry the player away" logic so it stays put.</summary>
    [HarmonyPatch(typeof(EnemyHidden), "StatePlayerMove")]
    internal static class HiddenMovePatch
    {
        [HarmonyPrefix]
        private static bool Prefix(EnemyHidden __instance)
        {
            ClapperHold hold = __instance.GetComponent<ClapperHold>();
            return hold == null || !hold.Holding;
        }
    }

    /// <summary>The host will not let the game end the carry on its own while holding.</summary>
    [HarmonyPatch(typeof(EnemyHidden), "UpdateState")]
    internal static class HiddenUpdateStatePatch
    {
        [HarmonyPrefix]
        private static bool Prefix(EnemyHidden __instance, EnemyHidden.State _state)
        {
            ClapperHold hold = __instance.GetComponent<ClapperHold>();
            if (hold == null || hold.AllowRelease || !SemiFunc.IsMasterClientOrSingleplayer())
                return true;

            // Only guard the carry itself: once it has the player, the game may not end it early.
            bool carrying = hold.Holding || __instance.currentState == EnemyHidden.State.PlayerMove;
            if (!carrying)
                return true;

            switch (_state)
            {
                case EnemyHidden.State.PlayerRelease:
                case EnemyHidden.State.PlayerReleaseWait:
                case EnemyHidden.State.Leave:
                case EnemyHidden.State.Despawn:
                case EnemyHidden.State.Idle:
                case EnemyHidden.State.Roam:
                    return false;
                default:
                    return true;
            }
        }
    }

    /// <summary>After the game positions the held player, add the audio-driven up/down jerk.</summary>
    [HarmonyPatch(typeof(EnemyHidden), "PlayerPickupTransformLogic")]
    internal static class HiddenPickupTransformPatch
    {
        [HarmonyPostfix]
        private static void Postfix(EnemyHidden __instance)
        {
            ClapperHold hold = __instance.GetComponent<ClapperHold>();
            if (hold == null || !hold.Holding || __instance.playerPickupTransform == null)
                return;

            __instance.playerPickupTransform.position += Vector3.up * hold.ShakeOffset();
        }
    }
}

namespace Clapper
{
    /// <summary>Make the Clapper come up more often: swap some enemy picks for it, and shorten its respawn timers.</summary>
    [HarmonyPatch(typeof(EnemyDirector), "GetEnemy")]
    internal static class DirectorGetEnemyPatch
    {
        private static EnemySetup _hiddenSetup;
        private static int _rolledLevelId;
        private static bool _levelHasClapper;

        [HarmonyPostfix]
        private static void Postfix(ref EnemySetup __result)
        {
            if (!SemiFunc.IsMasterClientOrSingleplayer())
                return;

            // One roll per level (a new LevelGenerator instance = a new level).
            int levelId = LevelGenerator.Instance != null ? LevelGenerator.Instance.GetInstanceID() : 0;
            if (levelId != _rolledLevelId)
            {
                _rolledLevelId = levelId;
                _levelHasClapper = Random.value < Mathf.Clamp01(ClapperPlugin.HiddenPickChance.Value * ChaosLink.Multiplier);
            }

            if (!_levelHasClapper)
                return;

            // Only one Clapper at a time: never swap in a second one while one exists.
            if (Object.FindObjectsOfType<EnemyHidden>().Length > 0)
                return;

            if (_hiddenSetup == null)
                _hiddenSetup = ClapperDebug.FindHiddenSetup();

            if (_hiddenSetup != null)
            {
                __result = _hiddenSetup;
                _levelHasClapper = false; // this level's single Clapper has been placed
            }
        }
    }

    [HarmonyPatch(typeof(EnemyParent), "Awake")]
    internal static class HiddenParentAwakePatch
    {
        [HarmonyPostfix]
        private static void Postfix(EnemyParent __instance)
        {
            if (__instance.enemyName == null || __instance.enemyName.IndexOf("Hidden", System.StringComparison.OrdinalIgnoreCase) < 0)
                return;

            float divisor = Mathf.Max(1f, ClapperPlugin.HiddenRespawnDivisor.Value);
            __instance.DespawnedTimeMin /= divisor;
            __instance.DespawnedTimeMax /= divisor;
        }
    }
}
