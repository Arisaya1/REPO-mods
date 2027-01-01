using System;
using RepoModKit;
using UnityEngine;

namespace DivaDanceOff
{
    /// <summary>
    /// The local picker's 2x2 emote grid, on the right so the dancer in front stays visible. Frees the mouse with
    /// the game's timed overrides, animates the hovered preview, and reports the id (or -1 on timeout) once.
    /// </summary>
    public static class GridUI
    {
        private const int Side = 2, Cells = Side * Side;
        private const float ClickGuard = 0.25f;

        private static int[] _ids;
        private static string _prompt;
        private static Action<int> _done;
        private static float _start, _end, _hoverStart;
        private static int _hover = -1, _drawn = -1;
        private static readonly Texture2D[] Thumbs = new Texture2D[Cells];
        private static CursorLockMode _lockBefore;
        private static bool _visibleBefore;
        private static GUIStyle _title, _label;

        public static bool IsOpen { get; private set; }

        public static void Show(int[] ids25, float seconds, string prompt, Action<int> onDone)
        {
            ViewDriver.Ensure();
            if (!IsOpen)
            {
                _lockBefore = Cursor.lockState;
                _visibleBefore = Cursor.visible;
            }
            _ids = ids25 != null ? (int[])ids25.Clone() : new int[0];
            _prompt = prompt ?? "";
            _done = onDone;
            _start = Time.time;
            _end = Time.time + Mathf.Max(0.5f, seconds);
            _hover = _drawn = -1;
            IsOpen = true;
            for (int i = 0; i < Cells && i < _ids.Length; i++) Thumb(i);
        }

        public static void Hide()
        {
            if (!IsOpen) return;
            IsOpen = false;
            _done = null;
            Cursor.lockState = _lockBefore;
            Cursor.visible = _visibleBefore;
        }

        private static void Thumb(int i)
        {
            if (Thumbs[i] == null) Thumbs[i] = EmotePreview.NewTexture();
            EmotePreview.Draw(_ids[i], EmoteLibrary.Length(_ids[i]) * 0.3f, Thumbs[i]);
        }

        private static void Pick(int id)
        {
            Action<int> done = _done;
            Hide();
            try { done?.Invoke(id); }
            catch (Exception e) { Kit.Error("grid callback: " + e); }
        }

        internal static void Tick()
        {
            if (!IsOpen) return;
            if (Time.time >= _end) { Pick(-1); return; }
            // timed overrides: they lapse on their own if anything breaks
            if (CursorManager.instance != null) CursorManager.instance.Unlock(0.1f);
            if (InputManager.instance != null) InputManager.instance.DisableAiming(0.1f);
            if (PhysGrabber.instance != null) PhysGrabber.instance.OverrideGrabDisable(0.1f);
        }

        internal static void LateTick()
        {
            if (!IsOpen || PauseMenu()) return;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        private static bool PauseMenu()
        {
            MenuManager m = MenuManager.instance;
            return m != null && m.currentMenuPage != null &&
                   (m.currentMenuPageIndex == MenuPageIndex.Escape || m.currentMenuPageIndex == MenuPageIndex.Settings);
        }

        internal static void Draw()
        {
            if (!IsOpen || PauseMenu()) return;
            GUI.depth = -1000;
            if (_title == null)
            {
                _title = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold, wordWrap = true };
                _label = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.LowerCenter, fontStyle = FontStyle.Bold, clipping = TextClipping.Clip };
            }

            float cell = Mathf.Floor(Mathf.Min(Screen.height * 0.25f, Screen.width * 0.16f));
            float size = cell * Side;
            float header = cell * 0.75f;
            float x0 = Screen.width - size - cell * 0.25f;
            float y0 = (Screen.height - size - header) * 0.5f + header;
            _title.fontSize = Mathf.Max(14, (int)(cell * 0.24f));
            _label.fontSize = Mathf.Max(9, (int)(cell * 0.11f));

            Fill(new Rect(x0 - 8f, y0 - header - 8f, size + 16f, size + header + 16f), new Color(0.02f, 0.02f, 0.05f, 0.72f));
            GUI.color = Color.white;
            GUI.Label(new Rect(x0, y0 - header, size, header - 12f), _prompt, _title);
            float left = Mathf.Clamp01((_end - Time.time) / Mathf.Max(0.01f, _end - _start));
            Fill(new Rect(x0, y0 - 11f, size, 7f), new Color(1f, 1f, 1f, 0.15f));
            Fill(new Rect(x0, y0 - 11f, size * left, 7f), Color.Lerp(new Color(1f, 0.2f, 0.2f), new Color(0.3f, 1f, 0.6f), left));

            Event ev = Event.current;
            int hover = -1;
            for (int i = 0; i < Cells && i < _ids.Length; i++)
            {
                var r = new Rect(x0 + (i % Side) * cell, y0 + (i / Side) * cell, cell - 4f, cell - 4f);
                if (r.Contains(ev.mousePosition)) hover = i;
            }
            if (ev.type == EventType.Repaint)
            {
                if (hover != _hover) { _hover = hover; _hoverStart = Time.time; }
                if (_drawn >= 0 && _drawn != _hover) { Thumb(_drawn); _drawn = -1; }
                if (_hover >= 0) { EmotePreview.Draw(_ids[_hover], Time.time - _hoverStart, Thumbs[_hover]); _drawn = _hover; }
            }

            for (int i = 0; i < Cells && i < _ids.Length; i++)
            {
                var r = new Rect(x0 + (i % Side) * cell, y0 + (i / Side) * cell, cell - 4f, cell - 4f);
                bool hot = i == hover;
                Fill(r, hot ? new Color(0.35f, 0.3f, 0.6f, 0.95f) : new Color(0.12f, 0.12f, 0.18f, 0.92f));
                GUI.color = Color.white;
                float pic = r.height * 0.84f;
                var p = new Rect(r.x + (r.width - pic) * 0.5f, r.y + 1f, pic, pic);
                float t = hot ? Time.time - _hoverStart : EmoteLibrary.Length(_ids[i]) * 0.3f;
                Texture2D icon = i == _hover ? null : EmoteLibrary.Icon(_ids[i]);
                if (icon != null) GUI.DrawTexture(p, icon, ScaleMode.ScaleToFit, true);
                else if (EmoteLibrary.Sheet(_ids[i], t, out Texture sheet, out Rect uv)) GUI.DrawTextureWithTexCoords(p, sheet, uv);
                else if (Thumbs[i] != null) GUI.DrawTexture(p, Thumbs[i], ScaleMode.ScaleToFit, true);
                GUI.Label(new Rect(r.x, r.y, r.width, r.height - 1f), EmoteLibrary.Name(_ids[i]), _label);
            }

            if (ev.type == EventType.MouseDown && ev.button == 0 && hover >= 0 && Time.time - _start > ClickGuard)
            {
                ev.Use();
                Pick(_ids[hover]);
            }
        }

        private static void Fill(Rect r, Color c)
        {
            GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
        }
    }
}
