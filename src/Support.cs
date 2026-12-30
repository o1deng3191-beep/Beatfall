using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace LaneReaderV2
{
    /// <summary>
    /// 多语言文本加载器（默认简体中文，读取 lang\*.txt 键值表）。
    /// </summary>
    public static class L10n
    {
        public const string DefaultLanguage = "zh";
        private const string Folder = "lang";

        private static readonly Dictionary<string, string> Table = new Dictionary<string, string>();
        private static readonly List<string> Codes = new List<string>();
        private static string _dir;
        private static string _code = "zh";
        private static Action<string> _log;

        public static string Code => _code;

        public static string Name
        {
            get
            {
                if (_code == "zh") return "中文";
                if (_code == "en") return "English";
                return _code;
            }
        }

        public static IList<string> Available => Codes;

        public static void Init(string modPath, Action<string> log)
        {
            _log = log;
            _dir = Path.Combine(modPath, Folder);
            Rescan();
        }

        public static void Rescan()
        {
            Codes.Clear();
            Codes.Add("zh");
            try
            {
                if (_dir == null || !Directory.Exists(_dir)) return;
                string[] files = Directory.GetFiles(_dir, "*.txt");
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                foreach (string path in files)
                {
                    string name = Path.GetFileNameWithoutExtension(path);
                    if (name.Length > 0 && !Codes.Contains(name))
                    {
                        Codes.Add(name);
                    }
                }
            }
            catch (Exception ex)
            {
                Say("lang: cannot list " + _dir + " (" + ex.Message + ")");
            }
        }

        public static void Use(string code)
        {
            Table.Clear();
            if (string.IsNullOrEmpty(code)) code = "zh";
            _code = code;
            if (code == "zh") return;

            string path = Path.Combine(_dir ?? "", code + ".txt");
            if (!File.Exists(path))
            {
                Say("lang: no " + code + ".txt, keeping the Chinese text");
                return;
            }
            try
            {
                int loaded = 0;
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                foreach (string raw in lines)
                {
                    string trimmedEnd = raw.TrimEnd();
                    string trimmed = trimmedEnd.TrimStart();
                    if (trimmed.Length == 0 || trimmed[0] == '#' || trimmed[0] == ';')
                    {
                        continue;
                    }
                    int tab = trimmedEnd.IndexOf('\t');
                    string key;
                    string val;
                    if (tab > 0)
                    {
                        key = trimmedEnd.Substring(0, tab);
                        val = trimmedEnd.Substring(tab + 1);
                    }
                    else
                    {
                        int eq = trimmedEnd.IndexOf(" = ", StringComparison.Ordinal);
                        if (eq <= 0) continue;
                        key = trimmedEnd.Substring(0, eq);
                        val = trimmedEnd.Substring(eq + 3);
                    }
                    if (key.Length != 0)
                    {
                        Table[key] = val.Replace("\\n", "\n");
                        loaded++;
                    }
                }
                Say("lang: " + code + " loaded (" + loaded + " strings)");
            }
            catch (Exception ex)
            {
                Say("lang: cannot read " + code + ".txt (" + ex.Message + ")");
            }
        }

        public static string Tr(string text)
        {
            if (string.IsNullOrEmpty(text) || Table.Count == 0) return text;
            if (!Table.TryGetValue(text, out var value)) return text;
            return value;
        }

        private static void Say(string message)
        {
            if (_log != null) _log(message);
        }
    }

    /// <summary>
    /// 自定义音符与长按贴图热加载缓存。
    /// </summary>
    internal sealed class NoteImage
    {
        internal const int Note = 0;
        internal const int Hold = 1;

        private static readonly string[] Labels = new string[2] { "note image", "hold image" };
        private readonly Texture2D[] _texture = new Texture2D[2];
        private readonly string[] _loadedFrom = new string[2];
        private readonly long[] _loadedStamp = new long[2];
        private readonly string[] _status = new string[2] { "尚未加载", "尚未加载" };
        private readonly float[] _nextCheck = new float[2];
        private MethodInfo _loadImage;

        internal static readonly NoteImage Instance = new NoteImage();

        internal string Status(int slot) => _status[Clamp(slot)];

        internal void Invalidate(int slot)
        {
            slot = Clamp(slot);
            _nextCheck[slot] = 0f;
            _loadedFrom[slot] = null;
            _loadedStamp[slot] = -1L;
        }

        internal Texture2D Get(int slot, string configuredPath)
        {
            slot = Clamp(slot);
            if (Time.unscaledTime < _nextCheck[slot])
            {
                return _texture[slot];
            }
            _nextCheck[slot] = Time.unscaledTime + 1f;
            string resolved = Resolve(configuredPath);
            if (resolved == null)
            {
                Drop(slot);
                SetStatus(slot, "未设置路径");
                return null;
            }
            try
            {
                if (!File.Exists(resolved))
                {
                    Drop(slot);
                    SetStatus(slot, "找不到文件: " + resolved);
                    return null;
                }
                long ticks = File.GetLastWriteTimeUtc(resolved).Ticks;
                if (_texture[slot] != null && resolved == _loadedFrom[slot] && ticks == _loadedStamp[slot])
                {
                    return _texture[slot];
                }
                byte[] bytes = File.ReadAllBytes(resolved);
                Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false);
                bool ok;
                try
                {
                    ok = Decode(tex, bytes);
                }
                catch
                {
                    UnityEngine.Object.Destroy(tex);
                    throw;
                }
                if (!ok)
                {
                    UnityEngine.Object.Destroy(tex);
                    Drop(slot);
                    SetStatus(slot, "解码失败（不是有效的 png/jpg？）: " + resolved);
                    return null;
                }
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.filterMode = FilterMode.Bilinear;
                tex.hideFlags = HideFlags.HideAndDontSave;
                Drop(slot);
                _texture[slot] = tex;
                _loadedFrom[slot] = resolved;
                _loadedStamp[slot] = ticks;
                SetStatus(slot, "已加载 " + tex.width + "x" + tex.height + ": " + Path.GetFileName(resolved));
                return _texture[slot];
            }
            catch (Exception ex)
            {
                Drop(slot);
                SetStatus(slot, "读取失败: " + ex.Message);
                return null;
            }
        }

        private static int Clamp(int slot)
        {
            if (slot < 0) return 0;
            if (slot < 2) return slot;
            return 1;
        }

        private bool Decode(Texture2D texture, byte[] bytes)
        {
            if (_loadImage == null)
            {
                _loadImage = FindLoadImage();
            }
            if (_loadImage == null)
            {
                throw new MissingMethodException("UnityEngine.ImageConversion.LoadImage(Texture2D, byte[])");
            }
            object obj = _loadImage.Invoke(null, new object[2] { texture, bytes });
            return obj is bool && (bool)obj;
        }

        private static MethodInfo FindLoadImage()
        {
            Type t = typeof(ImageConversion);
            try
            {
                MethodInfo m = t.GetMethod("LoadImage", new Type[2] { typeof(Texture2D), typeof(byte[]) });
                if (m != null) return m;
            }
            catch (Exception) { }
            try
            {
                foreach (MethodInfo m in t.GetMethods(BindingFlags.Static | BindingFlags.Public))
                {
                    if (m.Name != "LoadImage") continue;
                    ParameterInfo[] ps = m.GetParameters();
                    if (ps.Length == 2 && ps[0].ParameterType == typeof(Texture2D) && ps[1].ParameterType == typeof(byte[]))
                    {
                        return m;
                    }
                }
            }
            catch (Exception) { }
            return null;
        }

        private static string Resolve(string path)
        {
            if (path == null) return null;
            path = path.Trim().Trim('"');
            if (path.Length == 0) return null;
            if (Path.IsPathRooted(path)) return path;
            string modPath = Plugin.ModPath;
            return (!string.IsNullOrEmpty(modPath)) ? Path.Combine(modPath, path) : path;
        }

        private void Drop(int slot)
        {
            if (_texture[slot] == null) return;
            try { UnityEngine.Object.Destroy(_texture[slot]); } catch { }
            _texture[slot] = null;
            _loadedFrom[slot] = null;
            _loadedStamp[slot] = -1L;
        }

        private void SetStatus(int slot, string status)
        {
            if (status != _status[slot])
            {
                _status[slot] = status;
                Plugin.Log(Labels[slot] + ": " + status);
            }
        }
    }

    [HarmonyPatch(typeof(AsyncInputManager), "Update")]
    internal static class AsyncInputUpdatePatch
    {
        private static bool _logged;

        [HarmonyPostfix]
        private static void Postfix()
        {
            Plugin.HookTickFrame = Time.frameCount;
            Plugin.HookTickTime = Time.unscaledTime;
            if (!_logged)
            {
                _logged = true;
                Plugin.Log("driver: game hooks alive (AsyncInputManager.Update)");
            }
            Plugin.Tick();
        }
    }

    [HarmonyPatch(typeof(AsyncInputManager), "OnGUI")]
    internal static class AsyncInputOnGuiPatch
    {
        private static bool _logged;

        [HarmonyPostfix]
        private static void Postfix()
        {
            Plugin.HookDrawFrame = Time.frameCount;
            Plugin.HookDrawTime = Time.unscaledTime;
            if (!_logged)
            {
                _logged = true;
                Plugin.Log("driver: game hooks alive (AsyncInputManager.OnGUI)");
            }
            Plugin.Draw();
        }
    }

    internal sealed class OverlayWatchdog : MonoBehaviour
    {
        private const float HookTimeout = 0.5f;
        private const int OverlayDepth = -1000;
        private static OverlayWatchdog _instance;
        private static GameObject _host;
        private static bool _takeoverLogged;

        internal static void Install()
        {
            if (_instance == null)
            {
                _host = new GameObject("LaneReaderV2_OverlayDriver");
                UnityEngine.Object.DontDestroyOnLoad(_host);
                _instance = _host.AddComponent<OverlayWatchdog>();
            }
        }

        internal static void Remove()
        {
            if (_host != null)
            {
                UnityEngine.Object.Destroy(_host);
            }
            _host = null;
            _instance = null;
        }

        private void OnApplicationFocus(bool focused) { if(!focused)Plugin.DemoStop("失去游戏前台"); }
        private void OnApplicationPause(bool paused) { if(paused)Plugin.DemoStop("应用暂停"); }
        private void OnApplicationQuit() { Plugin.DemoStop("游戏退出"); }
        private void LateUpdate()
        {
            if (Plugin.HookTickFrame != Time.frameCount && !(Time.unscaledTime - Plugin.HookTickTime < HookTimeout))
            {
                LogTakeover();
                Plugin.Tick();
            }
        }

        private void OnGUI()
        {
            if (Plugin.HookDrawFrame == Time.frameCount || Time.unscaledTime - Plugin.HookDrawTime < HookTimeout)
            {
                return;
            }
            LogTakeover();
            int depth = GUI.depth;
            GUI.depth = OverlayDepth;
            try
            {
                Plugin.Draw();
            }
            finally
            {
                GUI.depth = depth;
            }
        }

        private static void LogTakeover()
        {
            if (!_takeoverLogged)
            {
                _takeoverLogged = true;
                Plugin.Log("driver: drawing from LaneReaderV2_OverlayDriver GameObject");
            }
        }
    }
}
