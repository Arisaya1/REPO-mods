using BepInEx.Configuration;
using UnityEngine;

namespace SemiBotCurves
{
    /// <summary>The F6 slider window. While open: cursor free, movement/aim/grab locked by short timed overrides.</summary>
    internal sealed class SettingsWindow
    {
        private const int WindowId = 0x5EB0C;
        private const float Width = 380f;

        internal bool Open { get; private set; }

        private Rect _rect = new Rect(40f, 60f, Width, 0f);
        private CursorLockMode _previousLock;
        private bool _previousVisible;

        internal void Toggle()
        {
            Open = !Open;
            if (Open)
            {
                _previousLock = Cursor.lockState;
                _previousVisible = Cursor.visible;
            }
            else
            {
                Cursor.lockState = _previousLock;
                Cursor.visible = _previousVisible;
                Plugin.SaveNow();
            }
        }

        /// <summary>Every Update. All locks are timed, so they lapse by themselves once the window closes.</summary>
        internal void Tick()
        {
            if (Input.GetKeyDown(Plugin.Key)) Toggle();
            if (!Open) return;
            if (CursorManager.instance != null) CursorManager.instance.Unlock(0.1f);
            if (InputManager.instance != null)
            {
                InputManager.instance.DisableMovement(0.2f);
                InputManager.instance.DisableAiming(0.2f);
            }
            if (PhysGrabber.instance != null) PhysGrabber.instance.OverrideGrabDisable(0.2f);   // slider clicks don't grab
        }

        internal void LateTick()
        {
            if (!Open) return;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        internal void Draw()
        {
            if (!Open) return;
            Matrix4x4 before = GUI.matrix;
            float scale = Mathf.Max(1f, Screen.height / 900f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            _rect = GUILayout.Window(WindowId, _rect, Contents, "SemiBot Curves", GUILayout.Width(Width));
            GUI.matrix = before;
        }

        private void Contents(int id)
        {
            Slider("Chest size", Plugin.ChestSize, CurveSettings.SizeMax);
            Slider("Butt size", Plugin.ButtSize, CurveSettings.SizeMax);
            Slider("Chest firmness", Plugin.ChestFirmness, CurveSettings.FirmnessMax);
            Slider("Butt firmness", Plugin.ButtFirmness, CurveSettings.FirmnessMax);
            GUILayout.Space(8f);
            GUILayout.Label("Other players only see these if they also have SemiBot Curves.");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Reset")) Plugin.ResetSliders();
            if (GUILayout.Button("Close (" + Plugin.Key + ")")) Toggle();
            GUILayout.EndHorizontal();
            GUI.DragWindow();
        }

        private static void Slider(string label, ConfigEntry<float> entry, float max)
        {
            GUILayout.Label($"{label}: {entry.Value:0}%");
            float value = GUILayout.HorizontalSlider(entry.Value, 0f, max);
            if (Mathf.Abs(value - entry.Value) > 0.001f) entry.Value = Mathf.Round(value);
        }
    }
}
