using System;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Text;
using Newtonsoft.Json;
using RepoModKit;
using UnityEngine;

namespace YandereMod
{
    /// <summary>
    /// Tells the sidecar which microphone is picked in the game's audio settings (DataDirector.micDevice, the local
    /// player's own setting, host or client): when known, on change, and every 10 s. JSON over UDP.
    /// </summary>
    internal static class MicReport
    {
        private static string _last;
        private static float _nextCheck, _nextSend, _nextError;
        private static UdpClient _udp;

        internal static void Tick()
        {
            float now = Time.unscaledTime;
            if (!Cfg.VoiceInput.Value || now < _nextCheck) return;
            _nextCheck = now + 1f;

            DataDirector data = DataDirector.instance;
            if (data == null || (!data.settingsLoaded && now < 20f)) return;
            string device = data.micDevice;
            if (string.IsNullOrEmpty(device) && SessionManager.instance != null) device = SessionManager.instance.micDeviceCurrent;
            device = device ?? "";

            bool changed = device != _last;
            if (!changed && now < _nextSend) return;
            if (changed)
            {
                _last = device;
                bool listed = Array.IndexOf(Microphone.devices, device) >= 0;
                Kit.Info($"mic: game setting is \"{device}\" (a Unity device: {listed}); telling the sidecar" +
                         (listed ? "" : ". Devices: " + string.Join(" | ", Microphone.devices)));
            }
            _nextSend = now + 10f;
            Send(new Dictionary<string, object> { { "event", "mic" }, { "device", device } });
        }

        private static void Send(Dictionary<string, object> message)
        {
            try
            {
                if (_udp == null) _udp = new UdpClient();
                byte[] bytes = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(message));
                _udp.Send(bytes, bytes.Length, "127.0.0.1", Cfg.MicPort.Value);
            }
            catch (Exception e)
            {
                if (Time.unscaledTime < _nextError) return;
                _nextError = Time.unscaledTime + 30f;
                Kit.Warn("cannot send to the sidecar: " + e.Message);
            }
        }
    }
}
