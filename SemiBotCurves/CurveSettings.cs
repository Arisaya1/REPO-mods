using System;
using UnityEngine;

namespace SemiBotCurves
{
    /// <summary>One player's four sliders (percentages) and their network payload.</summary>
    internal struct CurveSettings : IEquatable<CurveSettings>
    {
        internal const string Magic = "SemiBotCurves";
        internal const int Version = 1;
        internal const int PayloadLength = 7;

        internal const float SizeMax = 200f, FirmnessMax = 100f;
        internal const float ChestSizeDefault = 100f, ButtSizeDefault = 100f;
        internal const float ChestFirmnessDefault = 40f, ButtFirmnessDefault = 50f;

        internal float ChestSize, ButtSize, ChestFirmness, ButtFirmness;

        internal static CurveSettings Create(float chestSize, float buttSize, float chestFirmness, float buttFirmness) =>
            new CurveSettings
            {
                ChestSize = Clean(chestSize, ChestSizeDefault, SizeMax),
                ButtSize = Clean(buttSize, ButtSizeDefault, SizeMax),
                ChestFirmness = Clean(chestFirmness, ChestFirmnessDefault, FirmnessMax),
                ButtFirmness = Clean(buttFirmness, ButtFirmnessDefault, FirmnessMax)
            };

        private static float Clean(float v, float fallback, float max) =>
            MathUtil.Finite(v) ? Mathf.Clamp(v, 0f, max) : fallback;

        internal object[] ToPayload(int actor) =>
            new object[] { Magic, Version, actor, ChestSize, ButtSize, ChestFirmness, ButtFirmness };

        /// <summary>Validate magic, version, length, actor and numbers. Out-of-range values are clamped;
        /// NaN, Infinity or a wrong type rejects the whole payload.</summary>
        internal static bool TryParse(object[] d, out int actor, out CurveSettings settings, out string why)
        {
            actor = 0;
            settings = default(CurveSettings);
            why = null;
            if (d == null || d.Length != PayloadLength) { why = "wrong payload length"; return false; }
            if (!(d[0] is string magic) || magic != Magic) { why = "wrong magic"; return false; }
            if (!(d[1] is int version) || version != Version) { why = "unsupported version (update the mod on every PC)"; return false; }
            if (!(d[2] is int who) || who <= 0) { why = "bad actor number"; return false; }

            var values = new float[4];
            for (int i = 0; i < 4; i++)
            {
                object o = d[3 + i];
                if (o is float f) values[i] = f;
                else if (o is int n) values[i] = n;
                else if (o is double x) values[i] = (float)x;
                else { why = "value " + i + " is not a number"; return false; }
                if (!MathUtil.Finite(values[i])) { why = "value " + i + " is not finite"; return false; }
            }

            actor = who;
            settings = Create(values[0], values[1], values[2], values[3]);
            return true;
        }

        public bool Equals(CurveSettings o) =>
            ChestSize == o.ChestSize && ButtSize == o.ButtSize && ChestFirmness == o.ChestFirmness && ButtFirmness == o.ButtFirmness;

        public override bool Equals(object obj) => obj is CurveSettings o && Equals(o);

        public override int GetHashCode() =>
            ChestSize.GetHashCode() ^ (ButtSize.GetHashCode() << 1) ^ (ChestFirmness.GetHashCode() << 2) ^ (ButtFirmness.GetHashCode() << 3);

        public override string ToString() =>
            $"chest {ChestSize:0}% / firm {ChestFirmness:0}%, butt {ButtSize:0}% / firm {ButtFirmness:0}%";
    }
}
