using UnityEngine;

namespace CowMod
{
    /// <summary>
    /// Runs on every client for its own player: look at the cow, press Grab and (with enough
    /// grab-strength upgrades) lift it. The cow is host-driven, so this only sends requests and a
    /// target point (a spot in front of the camera); the host moves the cow and applies slam damage.
    /// </summary>
    internal static class CowGrab
    {
        private static CowMonster _held;
        private static float _requestTime;
        private static float _sendTimer;
        private static float _messageCooldown;
        private static bool _loggedStrength;

        internal static void Update()
        {
            PlayerAvatar me = PlayerAvatar.instance;
            if (me == null || LevelGenerator.Instance == null)
            {
                _held = null;
                return;
            }

            bool dead = me.isDisabled || (me.playerHealth != null && me.playerHealth.health <= 0);

            if (_held != null)
            {
                UpdateHolding(me, dead);
                return;
            }

            if (dead || !SemiFunc.InputDown(InputKey.Grab))
                return;

            // Vanilla grabbing something else takes priority.
            if (me.physGrabber != null && (me.physGrabber.grabbedPhysGrabObject != null || me.physGrabber.grabbedStaticGrabObject != null))
                return;

            Camera camera = SemiFunc.MainCamera();
            if (camera == null)
                return;

            CowMonster cow = RaycastCow(camera);
            if (cow == null || cow.Invulnerable)
                return;

            if (!HasStrength(me, out int have, out int need))
            {
                if (Time.time >= _messageCooldown)
                {
                    _messageCooldown = Time.time + 3f;
                    SemiFunc.UIFocusText($"The cow is too strong to lift. Needs {need} strength upgrades (you have {have}).", Color.white, new Color(1f, 0.3f, 0.3f), 2.5f);
                }

                cow.Spook();
                return;
            }

            _held = cow;
            _requestTime = Time.time;
            _sendTimer = 0f;
            cow.RequestGrab(me);
        }

        private static void UpdateHolding(PlayerAvatar me, bool dead)
        {
            CowMonster cow = _held;

            if (cow == null || dead || !SemiFunc.InputHold(InputKey.Grab))
            {
                if (cow != null)
                    cow.ReleaseGrab(me);
                _held = null;
                return;
            }

            bool accepted = cow.HeldBy(me);

            // Host refused or the hold ended (wriggled free, slammed to death, rampage began...).
            if (!accepted && Time.time - _requestTime > 1f)
            {
                _held = null;
                return;
            }

            Camera camera = SemiFunc.MainCamera();
            if (camera == null)
                return;

            _sendTimer -= Time.deltaTime;
            if (_sendTimer > 0f)
                return;

            _sendTimer = 0.04f;

            Vector3 target = camera.transform.position + camera.transform.forward * CowPlugin.HoldDistance.Value;
            cow.SendHoldTarget(target, camera.transform.eulerAngles.y);
        }

        private static CowMonster RaycastCow(Camera camera)
        {
            RaycastHit[] hits = Physics.RaycastAll(camera.transform.position, camera.transform.forward, CowPlugin.GrabRange.Value, ~0, QueryTriggerInteraction.Ignore);
            System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

            foreach (RaycastHit hit in hits)
            {
                if (hit.collider == null)
                    continue;

                // The local player's own body does not block the ray.
                if (hit.collider.GetComponentInParent<PlayerAvatar>() != null)
                    continue;

                return hit.collider.GetComponentInParent<CowMonster>();
            }

            return null;
        }

        internal static bool HasStrength(PlayerAvatar player, out int have, out int need)
        {
            need = CowPlugin.GrabUpgradesRequired.Value;
            have = 0;

            if (StatsManager.instance != null && StatsManager.instance.playerUpgradeStrength != null)
            {
                string id = SemiFunc.PlayerGetSteamID(player);
                if (id != null)
                    StatsManager.instance.playerUpgradeStrength.TryGetValue(id, out have);
            }

            if (!_loggedStrength)
            {
                _loggedStrength = true;
                float raw = player.physGrabber != null ? player.physGrabber.grabStrength : -1f;
                CowPlugin.Log.LogInfo($"Grab strength check: {have} upgrades (need {need}), physGrabber.grabStrength={raw}.");
            }

            return need <= 0 || have >= need;
        }

        internal static string StrengthText()
        {
            PlayerAvatar me = PlayerAvatar.instance;
            if (me == null)
                return string.Empty;

            HasStrength(me, out int have, out int need);
            return $"Strength upgrades {have}/{need} to lift the cow";
        }
    }
}
