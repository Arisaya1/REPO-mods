using RepoModKit;
using UnityEngine;

namespace YandereMod
{
    /// <summary>
    /// The victim's own machine: held from behind (slowed until Jump is mashed), dragged (kept tumbled), and noticing
    /// when this player grabs at her. She has no collider, so a grab is a ray test against where she stands.
    /// </summary>
    internal sealed class Grip : MonoBehaviour
    {
        internal static Grip Instance;

        private bool _on;
        private GripKind _kind;
        private float _until, _nextTumble, _nextShake, _nextTouch;
        private int _needed, _count;
        private GUIStyle _style;
        private static readonly RaycastHit[] Hits = new RaycastHit[32];

        private void Awake() => Instance = this;

        internal void Begin(GripKind kind, float seconds, int presses)
        {
            PlayerAvatar av = SemiFunc.PlayerAvatarLocal();
            if (!PlayerUtil.Alive(av)) return;
            _on = true;
            _kind = kind;
            _until = Time.time + seconds;
            _needed = Mathf.Max(1, presses);
            _count = 0;
            Kit.Info($"victim: {(kind == GripKind.Hug ? "held from behind" : "being dragged")} for up to {seconds:0.0} s");
            if (kind != GripKind.Drag || av.tumble == null) return;
            av.tumble.TumbleRequest(true, false);
            av.tumble.TumbleOverrideTime(seconds);
            av.tumble.ImpactHurtSet(seconds + 0.5f, 0);
            _nextTumble = Time.time + 0.5f;
        }

        internal void End()
        {
            if (_on) Kit.Info("victim: let go");
            _on = false;
        }

        private void Update()
        {
            if (!_on) { WatchGrab(); return; }
            PlayerAvatar av = SemiFunc.PlayerAvatarLocal();
            if (!LevelState.Playable() || !PlayerUtil.Alive(av) || Time.time >= _until) { End(); return; }

            if (_kind == GripKind.Drag)
            {
                if (Time.time < _nextTumble || av.tumble == null || av.isTumbling) return;
                _nextTumble = Time.time + 0.5f;
                av.tumble.TumbleRequest(true, false);
                return;
            }

            if (av.isTumbling) { End(); return; }   // something bigger knocked them out of her arms
            PlayerController pc = PlayerController.instance;
            if (pc != null)
            {
                pc.OverrideSpeed(0.15f, 0.2f, 0.15f);
                pc.OverrideJumpCooldown(0.3f);
            }
            if (Time.time >= _nextShake) { _nextShake = Time.time + 0.6f; SemiFunc.CameraShake(1.2f, 0.15f); }
            if (!SemiFunc.InputDown(InputKey.Jump)) return;
            SemiFunc.CameraShake(2f, 0.1f);
            if (++_count < _needed) return;
            Kit.Info("victim: broke free");
            End();
            Net.Act(PlayerUtil.LocalActor(), Act.BrokeFree);
        }

        private void WatchGrab()
        {
            YumiView v = YumiView.Current;
            if (v == null || Time.time < _nextTouch || !LevelState.Playable() || !SemiFunc.InputDown(InputKey.Grab)) return;
            PhysGrabber g = PhysGrabber.instance;
            Camera cam = SemiFunc.MainCamera();
            if (g == null || g.grabbed || cam == null || !ReachesFor(new Ray(cam.transform.position, cam.transform.forward), v.transform.position)) return;
            _nextTouch = Time.time + 2f;
            Kit.Info("you grabbed at her");
            Net.Act(PlayerUtil.LocalActor(), Act.Grabbed);
        }

        /// <summary>The ray passes through her body within arm's reach, with no wall in front and nothing to pick up.</summary>
        private static bool ReachesFor(Ray ray, Vector3 feet)
        {
            float best = float.MaxValue, at = 0f;
            for (float h = 0.25f; h <= 1.45f; h += 0.2f)
            {
                Vector3 p = feet + Vector3.up * h;
                float t = Mathf.Max(0f, Vector3.Dot(p - ray.origin, ray.direction));
                float d = Vector3.Distance(ray.GetPoint(t), p);
                if (d < best) { best = d; at = t; }
            }
            if (best > 0.28f || at > 2.6f) return false;

            int mask = (int)SemiFunc.LayerMaskGetVisionObstruct() | (int)SemiFunc.LayerMaskGetPhysGrabObject();
            int n = Physics.RaycastNonAlloc(ray, Hits, 4f, mask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                Collider c = Hits[i].collider;
                if (c == null || c.GetComponentInParent<PlayerAvatar>() != null || c.GetComponentInParent<PlayerController>() != null ||
                    c.GetComponentInParent<PlayerTumble>() != null) continue;
                if (c.GetComponentInParent<PhysGrabObject>() != null || Hits[i].distance < at) return false;
            }
            return true;
        }

        private void OnGUI()
        {
            if (!_on || _kind != GripKind.Hug) return;
            if (_style == null) _style = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
            _style.fontSize = Mathf.Max(13, Screen.height / 48);
            var rect = new Rect(0f, Screen.height * 0.66f, Screen.width, Screen.height * 0.05f);
            string text = $"JUMP  {_count}/{_needed}";
            _style.normal.textColor = Color.black;
            GUI.Label(new Rect(rect.x + 2f, rect.y + 2f, rect.width, rect.height), text, _style);
            _style.normal.textColor = Color.white;
            GUI.Label(rect, text, _style);
        }
    }
}
