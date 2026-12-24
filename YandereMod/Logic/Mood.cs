using System;

namespace YandereMod.Logic
{
    public enum MoodResult { None, Ignored, Cooldown, Strike, Snap, Compliment, Forgive, NeglectWarn }

    /// <summary>Shared strike counter 0..4. Pure: time is passed in, so it can be tested without Unity.</summary>
    public sealed class Mood
    {
        public const int Snapped = 4;

        public float InsultCooldown = 8f, ComplimentCooldown = 2f, NeglectWarnAfter = 70f, NeglectStrikeAfter = 100f;
        public int ComplimentsPerForgive = 2;

        public int Strikes { get; private set; }
        public int Praise { get; private set; }

        private double _lastInsult = -1e9, _lastPraise = -1e9, _neglectFrom;
        private bool _warned;

        public void Reset(double now)
        {
            Strikes = 0; Praise = 0; _warned = false;
            _lastInsult = -1e9; _lastPraise = -1e9; _neglectFrom = now;
        }

        public double SinceCompliment(double now) => now - _neglectFrom;

        public MoodResult Insult(double now)
        {
            if (Strikes >= Snapped) return MoodResult.Ignored;
            if (now - _lastInsult < InsultCooldown) return MoodResult.Cooldown;
            _lastInsult = now;
            return AddStrike();
        }

        public MoodResult Compliment(double now)
        {
            if (Strikes >= Snapped) return MoodResult.Ignored;
            if (now > _neglectFrom) _neglectFrom = now;   // never cuts a calm period short
            _warned = false;
            if (now - _lastPraise < ComplimentCooldown) return MoodResult.Cooldown;
            _lastPraise = now;
            if (Strikes == 0) return MoodResult.Compliment;
            if (++Praise < ComplimentsPerForgive) return MoodResult.Compliment;
            Praise = 0;
            Strikes--;
            return MoodResult.Forgive;
        }

        /// <summary>Rage over: back to <paramref name="to"/> strikes; neglect only counts again after the grace time.</summary>
        public void Calm(int to, double now, double grace)
        {
            Strikes = Math.Max(0, Math.Min(Snapped - 1, to));
            Praise = 0; _warned = false;
            _neglectFrom = now + grace;
        }

        /// <summary>She is not around to be neglected: freezes the neglect clock.</summary>
        public void Pause(double seconds) => _neglectFrom += seconds;

        public MoodResult Tick(double now)
        {
            if (Strikes >= Snapped) return MoodResult.None;
            double quiet = now - _neglectFrom;
            if (quiet >= NeglectStrikeAfter)
            {
                _neglectFrom = now;
                _warned = false;
                return AddStrike();
            }
            if (!_warned && quiet >= NeglectWarnAfter)
            {
                _warned = true;
                return MoodResult.NeglectWarn;
            }
            return MoodResult.None;
        }

        /// <summary>Something they did (ran off, hit her, took her things): a strike at once. The caller rate-limits it.</summary>
        public MoodResult Offend() => ForceStrike();

        /// <summary>They paid her attention without saying anything: the neglect clock is pushed back.</summary>
        public void Attend(double now, double seconds)
        {
            if (Strikes >= Snapped || now < _neglectFrom) return;   // never cuts a calm period short
            _neglectFrom = Math.Min(now, _neglectFrom + seconds);
            if (now - _neglectFrom < NeglectWarnAfter) _warned = false;
        }

        /// <summary>A game with her went well: the neglect clock restarts and one strike is forgotten. True if one was.</summary>
        public bool Please(double now)
        {
            if (Strikes >= Snapped) return false;
            if (now > _neglectFrom) _neglectFrom = now;
            _warned = false;
            if (Strikes <= 0) return false;
            Strikes--; Praise = 0;
            return true;
        }

        /// <summary>Debug keys.</summary>
        public MoodResult ForceStrike() => Strikes >= Snapped ? MoodResult.Ignored : AddStrike();

        /// <summary>Debug keys: also leaves the snapped state.</summary>
        public bool ForceRemove(double now)
        {
            if (Strikes <= 0) return false;
            Strikes--; Praise = 0; _warned = false; _neglectFrom = now;
            return true;
        }

        private MoodResult AddStrike()
        {
            Strikes++;
            Praise = 0;
            return Strikes >= Snapped ? MoodResult.Snap : MoodResult.Strike;
        }
    }
}
