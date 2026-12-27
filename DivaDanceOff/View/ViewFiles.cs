using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using RepoModKit;
using UnityEngine;

namespace DivaDanceOff
{
    /// <summary>Finds and reads the user's asset files. Every reader returns null instead of throwing.</summary>
    internal static class ViewFiles
    {
        internal static string Dir;

        private static string Root => !string.IsNullOrEmpty(Dir) ? Dir : Kit.PluginDir;

        /// <summary>All files matching the pattern anywhere under the plugin folder, sorted by file name.</summary>
        internal static List<string> FindAll(string pattern)
        {
            var list = new List<string>();
            try
            {
                if (!string.IsNullOrEmpty(Root) && Directory.Exists(Root))
                    list.AddRange(Directory.GetFiles(Root, pattern, SearchOption.AllDirectories));
            }
            catch (Exception e) { Kit.Warn("asset search '" + pattern + "': " + e.Message); }
            list.Sort((a, b) =>
            {
                int c = StringComparer.OrdinalIgnoreCase.Compare(Path.GetFileName(a), Path.GetFileName(b));
                return c != 0 ? c : StringComparer.OrdinalIgnoreCase.Compare(a, b);
            });
            return list;
        }

        internal static string Find(string fileName)
        {
            List<string> all = FindAll(fileName);
            return all.Count > 0 ? all[0] : null;
        }

        internal static Dictionary<string, object> Json(string path)
        {
            try { return ViewJson.Parse(File.ReadAllText(path)) as Dictionary<string, object>; }
            catch (Exception e) { Kit.Warn("bad json " + Path.GetFileName(path) + ": " + e.Message); return null; }
        }

        internal static Texture2D Png(string path)
        {
            try
            {
                if (path == null || !File.Exists(path)) return null;
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true)
                {
                    name = Path.GetFileNameWithoutExtension(path),
                    hideFlags = HideFlags.HideAndDontSave
                };
                if (tex.LoadImage(File.ReadAllBytes(path))) return tex;
                UnityEngine.Object.Destroy(tex);
            }
            catch (Exception e) { Kit.Warn("bad png " + Path.GetFileName(path) + ": " + e.Message); }
            return null;
        }

        /// <summary>PCM 8/16/24/32 or 32-bit float WAV.</summary>
        internal static AudioClip Wav(string path)
        {
            try
            {
                if (path == null || !File.Exists(path)) return null;
                byte[] d = File.ReadAllBytes(path);
                if (d.Length < 44 || Encoding.ASCII.GetString(d, 0, 4) != "RIFF") throw new Exception("not a RIFF file");
                int format = 0, channels = 0, rate = 0, bits = 0, off = -1, len = 0;
                for (int pos = 12; pos + 8 <= d.Length;)
                {
                    string id = Encoding.ASCII.GetString(d, pos, 4);
                    int size = BitConverter.ToInt32(d, pos + 4);
                    if (size < 0) break;
                    if (id == "fmt ")
                    {
                        format = BitConverter.ToUInt16(d, pos + 8);
                        channels = BitConverter.ToUInt16(d, pos + 10);
                        rate = BitConverter.ToInt32(d, pos + 12);
                        bits = BitConverter.ToUInt16(d, pos + 22);
                        if (format == 0xFFFE && size >= 40) format = BitConverter.ToUInt16(d, pos + 32);
                    }
                    else if (id == "data") { off = pos + 8; len = Math.Min(size, d.Length - off); }
                    pos += 8 + size + (size & 1);
                }
                if (off < 0 || channels < 1 || (format != 1 && format != 3)) throw new Exception("unsupported WAV");
                int bytes = bits / 8;
                if (bytes < 1 || bytes > 4) throw new Exception("unsupported bit depth " + bits);
                int count = len / bytes / channels * channels;
                var f = new float[count];
                for (int i = 0; i < count; i++)
                {
                    int p = off + i * bytes;
                    if (format == 3) f[i] = BitConverter.ToSingle(d, p);
                    else if (bytes == 1) f[i] = (d[p] - 128) / 128f;
                    else if (bytes == 2) f[i] = BitConverter.ToInt16(d, p) / 32768f;
                    else if (bytes == 3) f[i] = ((d[p] << 8 | d[p + 1] << 16 | d[p + 2] << 24) >> 8) / 8388608f;
                    else f[i] = BitConverter.ToInt32(d, p) / 2147483648f;
                }
                AudioClip clip = AudioClip.Create(Path.GetFileNameWithoutExtension(path), count / channels, channels, rate, false);
                clip.SetData(f, 0);
                clip.hideFlags = HideFlags.HideAndDontSave;
                return clip;
            }
            catch (Exception e) { Kit.Warn("bad wav " + Path.GetFileName(path) + ": " + e.Message); return null; }
        }
    }

    /// <summary>
    /// Tiny JSON reader (no extra assembly reference; JsonUtility can't fill plugin types).
    /// Objects become Dictionary, numeric arrays float[], other arrays List&lt;object&gt;.
    /// </summary>
    internal static class ViewJson
    {
        internal static object Parse(string s)
        {
            int i = 0;
            return Value(s, ref i, 0);
        }

        private static void Skip(string s, ref int i)
        {
            while (i < s.Length && (char.IsWhiteSpace(s[i]) || s[i] == ',' || s[i] == ':' || s[i] == '\uFEFF')) i++;
        }

        private static bool Numeric(char c) => c == '-' || (c >= '0' && c <= '9');

        private static float Number(string s, ref int i)
        {
            int start = i;
            while (i < s.Length && (Numeric(s[i]) || s[i] == '+' || s[i] == '.' || s[i] == 'e' || s[i] == 'E')) i++;
            return float.Parse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        private static object Value(string s, ref int i, int depth)
        {
            if (depth > 32) throw new Exception("nested too deep");
            Skip(s, ref i);
            if (i >= s.Length) throw new Exception("unexpected end");
            char c = s[i];
            if (c == '{')
            {
                i++;
                var d = new Dictionary<string, object>();
                for (; ; )
                {
                    Skip(s, ref i);
                    if (i >= s.Length) throw new Exception("unclosed object");
                    if (s[i] == '}') { i++; return d; }
                    string key = Text(s, ref i);
                    d[key] = Value(s, ref i, depth + 1);
                }
            }
            if (c == '[')
            {
                i++;
                Skip(s, ref i);
                if (i < s.Length && Numeric(s[i]))
                {
                    var f = new List<float>();
                    while (i < s.Length && s[i] != ']') { f.Add(Number(s, ref i)); Skip(s, ref i); }
                    i++;
                    return f.ToArray();
                }
                var l = new List<object>();
                for (; ; )
                {
                    Skip(s, ref i);
                    if (i >= s.Length) throw new Exception("unclosed array");
                    if (s[i] == ']') { i++; return l; }
                    l.Add(Value(s, ref i, depth + 1));
                }
            }
            if (c == '"') return Text(s, ref i);
            if (Numeric(c)) return Number(s, ref i);
            if (string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
            if (string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
            if (string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return null; }
            throw new Exception("unexpected '" + c + "' at " + i);
        }

        private static string Text(string s, ref int i)
        {
            if (s[i] != '"') throw new Exception("string expected at " + i);
            var b = new StringBuilder();
            for (i++; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '"') { i++; return b.ToString(); }
                if (c == '\\' && i + 1 < s.Length)
                {
                    c = s[++i];
                    if (c == 'n') c = '\n';
                    else if (c == 't') c = '\t';
                    else if (c == 'u' && i + 4 < s.Length)
                    {
                        c = (char)int.Parse(s.Substring(i + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                        i += 4;
                    }
                }
                b.Append(c);
            }
            throw new Exception("unclosed string");
        }

        internal static float Num(Dictionary<string, object> d, string key, float fallback) =>
            d != null && d.TryGetValue(key, out object o) && o is float f ? f : fallback;

        internal static string Str(Dictionary<string, object> d, string key, string fallback) =>
            d != null && d.TryGetValue(key, out object o) && o is string s ? s : fallback;

        internal static bool Bool(Dictionary<string, object> d, string key, bool fallback) =>
            d != null && d.TryGetValue(key, out object o) && o is bool b ? b : fallback;

        internal static float[] Floats(Dictionary<string, object> d, string key) =>
            d != null && d.TryGetValue(key, out object o) ? o as float[] : null;

        internal static List<object> List(Dictionary<string, object> d, string key) =>
            d != null && d.TryGetValue(key, out object o) ? o as List<object> : null;
    }
}
