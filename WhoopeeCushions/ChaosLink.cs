using System;
using System.Reflection;
using UnityEngine;

namespace WhoopeeCushions
{
    /// <summary>Reads the Chaos Level plugin (if installed) by reflection. Multiplier is 1 when no chaos.</summary>
    internal static class ChaosLink
    {
        private static FieldInfo _active, _mult;
        private static float _nextSearch;

        private static bool Find()
        {
            if (_active != null) return true;
            if (Time.unscaledTime < _nextSearch) return false;
            _nextSearch = Time.unscaledTime + 2f;
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type t = null;
                try { t = a.GetType("ChaosMod.ChaosPlugin", false); } catch { }
                if (t == null) continue;
                _active = t.GetField("Active", BindingFlags.Public | BindingFlags.Static);
                _mult = t.GetField("Multiplier", BindingFlags.Public | BindingFlags.Static);
                return _active != null && _mult != null;
            }
            return false;
        }

        internal static bool Active { get { return Find() && (bool)_active.GetValue(null); } }
        internal static float Multiplier { get { return Active ? Mathf.Max(1f, (float)_mult.GetValue(null)) : 1f; } }
    }
}
