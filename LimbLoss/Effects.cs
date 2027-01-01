using RepoModKit;
using UnityEngine;

namespace LimbLoss
{
    /// <summary>
    /// What the victim's own client feels. Everything is re-applied every frame through timed overrides or
    /// set-and-restore inside one method call, so nothing stays behind when the state clears.
    /// </summary>
    internal static class Effects
    {
        private const float OneLegSpeed = 0.6f, CrawlSpeed = 0.5f, HeadSpeed = 0.4f;
        private const float HeadJump = 0.45f;                       // fraction of the normal jump force
        private const float CrawlCamera = 0.55f, HeadCamera = 0.25f; // eye height above the feet (standing is 1.5)

        private static int _state;
        private static bool _tumbling;
        private static float _nextRelease, _nextLog, _hopCheck, _hopReady, _hopStartY;
        private static float _drop, _jumpForce;
        private static Vector3 _cameraOffset;
        private static bool _cameraMoved, _jumpScaled;

        private static bool Crawling => _state != 0 && Rules.BothLegsGone(_state);
        private static bool Head => _state != 0 && Rules.TorsoGone(_state);
        private static bool AnyLegGone => _state != 0 && (Rules.Missing(_state) & Rules.Legs) != 0;
        internal static bool BlocksGrab => _state != 0 && Rules.BothArmsGone(_state);

        internal static void Tick()
        {
            int old = _state;
            PlayerAvatar av = PlayerAvatar.instance;
            _state = 0;
            if (av != null && !av.isDisabled && LevelState.Playable()) _state = State.Local;
            _tumbling = av != null && av.isTumbling;
            if (_state != old)
                Kit.Info($"local effects: {Rules.Describe(_state)} -> grab {(BlocksGrab ? "blocked" : "ok")}, " +
                         $"move {(Head ? "head" : Crawling ? "crawl" : AnyLegGone ? "one leg" : "normal")}");
            if (_state == 0) { _hopCheck = 0f; return; }

            if (BlocksGrab) DropHeld();

            PlayerController pc = PlayerController.instance;
            if (pc == null) return;
            if (Crawling)
            {
                float mult = Head ? HeadSpeed : CrawlSpeed;
                pc.OverrideSpeed(mult, 0.25f, mult);
                if (!_tumbling) pc.CrouchOverride(0.25f);
            }
            else if (AnyLegGone) pc.OverrideSpeed(OneLegSpeed, 0.25f, OneLegSpeed);
            if (AnyLegGone) pc.sprinting = false;

            if (Head) Hop(pc);

            if (Time.time >= _nextLog)
            {
                _nextLog = Time.time + 10f;
                Kit.Info($"effects: speed move/crouch/sprint {pc.MoveSpeed:0.00}/{pc.CrouchSpeed:0.00}/{pc.SprintSpeed:0.00}, " +
                         $"crouching {pc.Crouching}, crawling {pc.Crawling}, camera drop {_drop:0.00}");
            }
        }

        private static void DropHeld()
        {
            PhysGrabber g = PhysGrabber.instance;
            if (g == null) return;
            g.OverrideGrabDisable(0.2f);
            if (!g.grabbed || Time.time < _nextRelease) return;
            _nextRelease = Time.time + 0.25f;
            PhysGrabObject held = g.grabbedPhysGrabObject;
            g.ReleaseObject(held != null && held.photonView != null ? held.photonView.ViewID : 0, 0.5f);
            Kit.Info("no arms: dropped " + (held != null ? held.name : "what was held"));
        }

        /// <summary>The vanilla jump may not fire while forced to crawl: give the head its little hop anyway.</summary>
        private static void Hop(PlayerController pc)
        {
            if (pc.rb == null) return;
            if (_hopCheck > 0f && Time.time >= _hopCheck)
            {
                _hopCheck = 0f;
                if (pc.rb.position.y - _hopStartY < 0.04f && pc.rb.linearVelocity.y < 0.3f)
                {
                    pc.rb.AddForce(Vector3.up * 2.5f, ForceMode.VelocityChange);
                    Kit.Info("head hop (fallback impulse)");
                }
            }
            if (_tumbling || Time.time < _hopReady || !SemiFunc.InputDown(InputKey.Jump)) return;
            if (pc.CollisionController == null || !pc.CollisionController.Grounded) return;
            _hopReady = Time.time + 0.8f;
            _hopCheck = Time.time + 0.15f;
            _hopStartY = pc.rb.position.y;
        }

        // ------------------------------------------------------------------ patches

        internal static void ControllerBefore(PlayerController __instance)
        {
            if (!Crawling || _tumbling) return;
            if (!_jumpScaled)
            {
                _jumpForce = __instance.JumpForce;
                __instance.JumpForce = _jumpForce * (Head ? HeadJump : 0f);
                _jumpScaled = true;
            }
            if (!Head) BlockJump(__instance);
        }

        internal static void ControllerAfter(PlayerController __instance)
        {
            if (_jumpScaled) { __instance.JumpForce = _jumpForce; _jumpScaled = false; }
            if (!Crawling || _tumbling) return;
            if (!Head) BlockJump(__instance);
            __instance.SetCrawl();
        }

        private static void BlockJump(PlayerController pc)
        {
            pc.JumpInputBuffer = 0f;
            pc.JumpImpulse = false;
            pc.OverrideJumpCooldown(0.2f);
        }

        /// <summary>InputManager.KeyDown/KeyHold postfix: no sprinting on one leg (or none).</summary>
        internal static void KeyPostfix(InputKey key, bool allowWhenDisabled, ref bool __result)
        {
            if (__result && key == InputKey.Sprint && !allowWhenDisabled && AnyLegGone) __result = false;
        }

        internal static void CameraBefore(CameraPosition __instance)
        {
            CameraRestore(__instance);
            float want = 0f;
            if (Crawling && !_tumbling)
            {
                float lowered = 0f;     // what vanilla crouch + crawl already take off
                if (CameraCrouchPosition.instance != null) lowered += CameraCrouchPosition.instance.transform.localPosition.y;
                if (CameraCrawlPosition.instance != null) lowered += CameraCrawlPosition.instance.transform.localPosition.y;
                want = __instance.playerOffset.y + lowered - (Head ? HeadCamera : CrawlCamera);
                want = Mathf.Clamp(want, -0.6f, __instance.playerOffset.y);
            }
            _drop = Mathf.MoveTowards(_drop, want, Time.deltaTime * 4f);
            if (Mathf.Abs(_drop) < 0.001f) return;
            _cameraOffset = __instance.playerOffset;
            __instance.playerOffset = _cameraOffset + Vector3.down * _drop;
            _cameraMoved = true;
        }

        internal static void CameraRestore(CameraPosition __instance)
        {
            if (!_cameraMoved) return;
            __instance.playerOffset = _cameraOffset;
            _cameraMoved = false;
        }

        internal static bool InventoryPrefix() => !BlocksGrab;

        internal static bool GrabStartPrefix(PhysGrabber __instance) => !(__instance.isLocal && BlocksGrab);

        internal static void RayCheckPrefix(PhysGrabber __instance, ref bool _grab)
        {
            if (__instance.isLocal && BlocksGrab) _grab = false;
        }

        internal static void Clear()
        {
            _state = 0;
            _hopCheck = 0f;
            if (CameraPosition.instance != null) CameraRestore(CameraPosition.instance);
            _cameraMoved = false;
        }
    }
}
