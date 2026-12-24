using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using RepoModKit;

namespace YandereMod
{
    /// <summary>The speech-to-text sidecar: launched hidden, sends "&lt;start_unix_ms&gt;\t&lt;text&gt;" per utterance.</summary>
    internal static class Listener
    {
        private static UdpClient _udp;
        private static Process _process;
        private static bool _exitLogged;

        internal static void Start()
        {
            if (!Cfg.VoiceInput.Value) { Kit.Info("voice input disabled"); return; }
            int port = Cfg.ListenerPort.Value;
            try
            {
                _udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, port));
                Kit.Info("listening for speech on 127.0.0.1:" + port);
            }
            catch (Exception e) { Kit.Warn($"cannot open UDP port {port}: {e.Message} (voice input off)"); return; }

            try
            {
                string script = Path.Combine(Cfg.ListenerDir.Value, "listen.py");
                string python = Cfg.PythonExe.Value;
                if (!File.Exists(script) || !File.Exists(python))
                {
                    Kit.Warn($"listener not installed (python: {File.Exists(python)}, listen.py: {File.Exists(script)}), chat still works");
                    return;
                }
                _process = Process.Start(new ProcessStartInfo
                {
                    FileName = python,
                    Arguments = $"\"{script}\" --port {port} --parent-pid {Process.GetCurrentProcess().Id}",
                    WorkingDirectory = Cfg.ListenerDir.Value,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                });
                Kit.Info("listener started, pid " + (_process != null ? _process.Id.ToString() : "?"));
            }
            catch (Exception e) { Kit.Warn("listener failed to start: " + e.Message); }
        }

        internal static void Poll()
        {
            if (_process != null && !_exitLogged && _process.HasExited)
            {
                _exitLogged = true;
                Kit.Warn($"listener exited with code {_process.ExitCode} (see listener.log in {Cfg.ListenerDir.Value})");
            }
            if (_udp == null) return;
            for (int i = 0; i < 8 && _udp.Available > 0; i++)
            {
                try
                {
                    var from = new IPEndPoint(IPAddress.Any, 0);
                    Handle(Encoding.UTF8.GetString(_udp.Receive(ref from)));
                }
                catch (Exception e) { Kit.Warn("datagram: " + e.Message); }
            }
        }

        private static void Handle(string data)
        {
            Kit.Info("listener datagram: " + data.Replace("\t", " | "));
            int tab = data.IndexOf('\t');
            if (tab <= 0 || !long.TryParse(data.Substring(0, tab), out _)) { Kit.Warn("bad datagram, ignored"); return; }
            string text = data.Substring(tab + 1).Trim();
            if (text.Length == 0 || !LevelState.InLevel()) return;
            Net.Speech(PlayerUtil.LocalActor(), "mic", text);
        }

        internal static void Stop()
        {
            try
            {
                if (_process != null && !_process.HasExited) { _process.Kill(); Kit.Info("listener stopped"); }
            }
            catch (Exception e) { Kit.Warn("could not stop listener: " + e.Message); }
            _process = null;
            try { _udp?.Close(); } catch { }
            _udp = null;
        }
    }
}
