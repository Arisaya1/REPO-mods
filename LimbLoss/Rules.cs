using System;

namespace LimbLoss
{
    /// <summary>
    /// Pure rules (no Unity types): state bits, damage chance, part pick, detach/reattach transitions.
    /// State int: bits 0-4 = missing parts, bits 5-6 = arms that left together with the torso.
    /// </summary>
    internal static class Rules
    {
        internal const int ArmL = 1, ArmR = 2, LegL = 4, LegR = 8, Torso = 16;
        internal const int Arms = ArmL | ArmR, Legs = LegL | LegR, AllParts = Arms | Legs | Torso;
        internal const int CarriedShift = 5;

        internal static readonly int[] PartList = { ArmL, ArmR, LegL, LegR, Torso };

        internal static int Missing(int state) => state & AllParts;
        internal static int Carried(int state) => (state >> CarriedShift) & Arms;
        internal static int Pack(int missing, int carried) => (missing & AllParts) | ((carried & Arms) << CarriedShift);

        /// <summary>Make any received value self-consistent: no torso means nothing else is attached.</summary>
        internal static int Sanitize(int state)
        {
            int missing = Missing(state), carried = Carried(state);
            if ((missing & Torso) == 0) carried = 0;
            else missing |= Arms | Legs;
            return Pack(missing, carried);
        }

        /// <summary>Parts that exist as their own object in the world.</summary>
        internal static int SeparateObjects(int state) => Missing(state) & ~Carried(state);

        internal static bool IsMissing(int state, int part) => (Missing(state) & part) != 0;
        internal static bool BothArmsGone(int state) => (Missing(state) & Arms) == Arms;
        internal static bool BothLegsGone(int state) => (Missing(state) & Legs) == Legs;
        internal static bool OneLegGone(int state) => (Missing(state) & Legs) != 0 && !BothLegsGone(state);
        internal static bool TorsoGone(int state) => (Missing(state) & Torso) != 0;

        /// <summary>Base chance by damage taken: (0,0) (10,.10) (30,.40) (60,.80), capped at .80.</summary>
        internal static float Chance(int damage)
        {
            if (damage <= 0) return 0f;
            if (damage <= 10) return 0.10f * damage / 10f;
            if (damage <= 30) return 0.10f + 0.30f * (damage - 10) / 20f;
            if (damage <= 60) return 0.40f + 0.40f * (damage - 30) / 30f;
            return 0.80f;
        }

        internal static int Weight(int part) => part == Torso ? 12 : 22;

        /// <summary>Weighted pick among attached parts. r in [0,1]. Returns 0 if nothing is attached.</summary>
        internal static int Pick(int state, float r)
        {
            int total = 0;
            foreach (int p in PartList) if (!IsMissing(state, p)) total += Weight(p);
            if (total == 0) return 0;
            float x = Math.Max(0f, Math.Min(0.999999f, r)) * total;
            foreach (int p in PartList)
            {
                if (IsMissing(state, p)) continue;
                x -= Weight(p);
                if (x < 0f) return p;
            }
            return 0;
        }

        /// <summary>Remove a part. spawn = the parts that need a new object. No-op if already missing.</summary>
        internal static int Detach(int state, int part, out int spawn)
        {
            spawn = 0;
            if (part == 0 || IsMissing(state, part)) return state;
            int missing = Missing(state), carried = Carried(state);
            if (part == Torso)
            {
                carried = Arms & ~missing;          // attached arms leave with the torso
                int legs = Legs & ~missing;         // attached legs drop on their own
                spawn = Torso | legs;
                missing |= Torso | Arms | Legs;
            }
            else
            {
                spawn = part;
                missing |= part;
            }
            return Pack(missing, carried);
        }

        /// <summary>Self-reattach: needs the torso and one arm, and for a leg also the other leg.</summary>
        internal static bool SelfAllowed(int state, int part) =>
            !BothArmsGone(state) && !TorsoGone(state) && !((part & Legs) != 0 && BothLegsGone(state));

        internal static bool CanReattach(int state, int part, bool self, out string reason)
        {
            reason = null;
            if (!IsMissing(state, part)) { reason = "already attached"; return false; }
            // Carried arms are not separate objects, so they can't be reattached on their own.
            if ((Carried(state) & part) != 0) { reason = "torso first"; return false; }
            if (part != Torso && TorsoGone(state)) { reason = "torso first"; return false; }
            if (self && !SelfAllowed(state, part)) { reason = "needs another player"; return false; }
            return true;
        }

        internal static int Reattach(int state, int part)
        {
            int missing = Missing(state), carried = Carried(state);
            if (part == Torso)
            {
                missing &= ~(Torso | carried);
                carried = 0;
            }
            else missing &= ~part;
            return Pack(missing, carried);
        }

        internal static string Name(int part)
        {
            switch (part)
            {
                case ArmL: return "left arm";
                case ArmR: return "right arm";
                case LegL: return "left leg";
                case LegR: return "right leg";
                case Torso: return "torso";
                default: return "part " + part;
            }
        }

        internal static string Describe(int state)
        {
            int m = Missing(state);
            if (m == 0) return "whole";
            string s = "";
            foreach (int p in PartList)
                if ((m & p) != 0) s += (s.Length > 0 ? ", " : "") + Name(p) + ((Carried(state) & p) != 0 ? " (on torso)" : "");
            return "missing " + s;
        }
    }
}
