using RepoModKit;
using UnityEngine;

namespace LimbLoss
{
    /// <summary>Holding a limb object near its owner: the on-screen prompt and the E press.</summary>
    internal static class Reattach
    {
        private static string _prompt;
        private static bool _valid;
        private static float _nextPress;
        private static GUIStyle _style;

        internal static void Tick()
        {
            _prompt = null;
            _valid = false;
            if (!LevelState.Playable()) return;
            PlayerAvatar me = PlayerAvatar.instance;
            PhysGrabber grabber = PhysGrabber.instance;
            if (me == null || me.isDisabled || grabber == null || !grabber.grabbed) return;
            PhysGrabObject held = grabber.grabbedPhysGrabObject;
            if (held == null) return;
            LimbProp prop = held.GetComponent<LimbProp>();
            if (prop == null || prop.doomed || prop.actor == 0) return;
            Vector3 pos = held.transform.position;
            if (Body.DistanceToBody(me, pos) > 10f) return;     // stale grab

            int state = State.Of(prop.actor);
            if (!Rules.IsMissing(state, prop.part)) return;
            PlayerAvatar owner = State.Find(prop.actor);
            if (owner == null || owner.isDisabled) return;
            bool self = prop.actor == State.LocalId();

            if (Body.DistanceToBody(owner, pos) > Plugin.ReattachDistance.Value)
            {
                _prompt = self ? "bring it closer to your body" : "bring it closer to " + State.NameOf(owner);
                return;
            }
            if (!Rules.CanReattach(state, prop.part, self, out string reason)) { _prompt = reason; return; }

            _prompt = "E - reattach";
            _valid = true;
            if (InputManager.instance == null || Time.time < _nextPress || !InputManager.instance.KeyDown(InputKey.Interact)) return;
            _nextPress = Time.time + 0.6f;
            var pv = prop.GetComponent<Photon.Pun.PhotonView>();
            grabber.ReleaseObject(pv != null ? pv.ViewID : 0, 0.3f);
            State.RequestReattach(prop.actor, prop.part, pos);
        }

        internal static void Draw()
        {
            if (string.IsNullOrEmpty(_prompt)) return;
            if (_style == null)
                _style = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
            _style.fontSize = Mathf.Max(16, Screen.height / 40);
            var rect = new Rect(0f, Screen.height * 0.62f, Screen.width, _style.fontSize * 2f);
            _style.normal.textColor = Color.black;
            GUI.Label(new Rect(rect.x + 2f, rect.y + 2f, rect.width, rect.height), _prompt, _style);
            _style.normal.textColor = _valid ? new Color(0.45f, 1f, 0.45f) : new Color(1f, 0.75f, 0.3f);
            GUI.Label(rect, _prompt, _style);
        }
    }
}
