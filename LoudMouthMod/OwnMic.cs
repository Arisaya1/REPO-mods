using UnityEngine;

namespace LoudMouthMod
{
    /// <summary>
    /// The mod's own capture of the microphone that is selected in the game's audio settings
    /// (SessionManager.micDeviceCurrent, the same value the settings page and voice chat use).
    /// Used when the game has no voice chat running (singleplayer), or when forced with Source = Microphone.
    ///
    /// Unity only allows one recording stream per device, so this never starts while the game's voice recorder or
    /// anything else already records that device (unless forced), and it lets go while the audio settings page's
    /// own mic preview is open.
    /// </summary>
    internal static class OwnMic
    {
        private const int LoopSeconds = 10;
        private const int Rate = 44100;

        private static AudioClip _clip;
        private static string _dev;          // device name given to Microphone.Start (null = system default)
        private static string _wanted;       // name that was selected in the game when we started
        private static float _retryAt;
        private static float[] _buf = new float[4410];
        private static float _lastRms, _lastPeak;
        private static bool _warnedMissing;

        internal static string Status = "not started";
        internal static string DeviceLabel { get { return string.IsNullOrEmpty(_dev) ? "default" : _dev; } }

        /// <summary>The microphone name selected in the game's audio settings (may be empty = default).</summary>
        internal static string SelectedName(PlayerVoiceChat vc)
        {
            string n = null;
            var sm = SessionManager.instance;
            if (sm != null) n = sm.micDeviceCurrent;
            if (string.IsNullOrEmpty(n))
            {
                var dd = DataDirector.instance;
                if (dd != null) n = dd.micDevice;
            }
            if (string.IsNullOrEmpty(n) && vc != null) n = vc.currentDeviceName;
            return n;
        }

        internal static bool Read(PlayerVoiceChat vc, bool peak, bool force, out float amp)
        {
            amp = 0f;

            // the audio settings page records the same device for its level bar: step aside while it is open
            if (MenuSliderMicrophone.microphonePreviewOwner != null)
            {
                Stop();
                Status = "audio settings page is open";
                return false;
            }

            string want = SelectedName(vc);
            if (_clip != null && want != _wanted)
            {
                LoudMouthPlugin.Log.LogInfo("[LoudMouth] selected microphone changed ('" + _wanted + "' -> '" + want + "'), restarting capture");
                Stop();
            }

            if (_clip == null && !Start(want, force)) return false;

            if (!Microphone.IsRecording(_dev))
            {
                Stop();
                Status = "capture stopped by something else, will retry";
                return false;
            }

            int channels = Mathf.Max(1, _clip.channels);
            int frames = Mathf.Max(256, _clip.frequency / 10);                // last 100 ms
            int pos = Microphone.GetPosition(_dev);
            if (pos < 0) { Status = "waiting for the microphone to start"; return false; }

            int start = pos - frames;
            if (start >= 0)
            {
                if (_buf.Length != frames * channels) _buf = new float[frames * channels];
                if (_clip.GetData(_buf, start))
                {
                    float sumSq = 0f, mx = 0f;
                    for (int i = 0; i < _buf.Length; i++)
                    {
                        float a = _buf[i];
                        sumSq += a * a;
                        float abs = a < 0f ? -a : a;
                        if (abs > mx) mx = abs;
                    }
                    _lastRms = Mathf.Sqrt(sumSq / _buf.Length);
                    _lastPeak = mx;
                }
            }
            // else: the 10 s loop just wrapped, keep the previous value for this one frame

            Status = "recording";
            amp = peak ? _lastPeak : _lastRms;
            return true;
        }

        private static bool Start(string want, bool force)
        {
            if (Time.unscaledTime < _retryAt) return false;
            _retryAt = Time.unscaledTime + 3f;

            string[] devices = Microphone.devices;
            if (devices == null || devices.Length == 0)
            {
                Status = "no microphone devices found";
                return false;
            }

            // match the game's selected name against what Unity lists (exact first, then loosely)
            string dev = null;
            if (!string.IsNullOrEmpty(want))
            {
                foreach (string d in devices) if (d == want) { dev = d; break; }
                if (dev == null)
                    foreach (string d in devices)
                        if (d.IndexOf(want, System.StringComparison.OrdinalIgnoreCase) >= 0 || want.IndexOf(d, System.StringComparison.OrdinalIgnoreCase) >= 0) { dev = d; break; }
                if (dev == null && !_warnedMissing)
                {
                    _warnedMissing = true;
                    LoudMouthPlugin.Log.LogWarning("[LoudMouth] selected microphone '" + want + "' is not in Unity's device list (" + string.Join(" | ", devices) + "), using the default one");
                }
            }

            if (!force && Microphone.IsRecording(dev))
            {
                Status = "microphone is already in use by the game";
                return false;
            }

            AudioClip clip = Microphone.Start(dev, true, LoopSeconds, Rate);
            if (clip == null)
            {
                Status = "Microphone.Start failed";
                return false;
            }

            _clip = clip;
            _dev = dev;
            _wanted = want;
            _lastRms = _lastPeak = 0f;
            Status = "starting";
            LoudMouthPlugin.Log.LogInfo("[LoudMouth] capturing microphone '" + DeviceLabel + "' (game setting: '" + (want ?? "") + "', " + clip.frequency + " Hz, " + clip.channels + " ch)");
            return true;
        }

        internal static void Stop()
        {
            if (_clip == null) return;
            try { Microphone.End(_dev); } catch { }
            Object.Destroy(_clip);
            _clip = null;
            _dev = null;
            _wanted = null;
            Status = "stopped";
        }
    }
}
