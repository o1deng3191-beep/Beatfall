using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using UnityModManagerNet;

[assembly: CompilationRelaxations(8)]
[assembly: RuntimeCompatibility(WrapNonExceptionThrows = true)]
[assembly: AssemblyVersion("2.0.0.0")]

namespace LaneReaderV2
{
    /// <summary>
    /// LaneReader v2 主入口、多轨（4K / 6K / 8K）动态叠加层渲染与 UMM 设置面板。
    /// </summary>
    public static partial class Plugin
    {
        private sealed class IndentScope : IDisposable
        {
            public void Dispose()
            {
                GUILayout.EndVertical();
                GUILayout.EndHorizontal();
                _indentLevel--;
            }
        }

        private struct View
        {
            public float JudgeY;
            public float LineLen;
            public float Eye;
            public bool Flat;

            public float Horizon => (!Flat) ? (Eye * 9f) : float.MaxValue;

            public static View Make(bool threeD, float judgeY, float laneLen)
            {
                View result = default(View);
                result.JudgeY = judgeY;
                result.LineLen = Mathf.Max(1f, laneLen);
                result.Flat = !threeD || laneLen <= 1f;
                result.Eye = result.LineLen / Mathf.Clamp(Cfg.ThreeDStrength, 0.3f, 3f);
                return result;
            }

            public float Rise(float d)
            {
                if (Flat) return d;
                float cam = CameraDepth(d);
                return LineLen * (cam - Eye) / cam;
            }

            public float Scale(float d)
            {
                if (Flat) return 1f;
                return Eye / CameraDepth(d);
            }

            private float CameraDepth(float d)
            {
                float num = d + Eye;
                float minDepth = Eye * 0.05f;
                return (num < minDepth) ? minDepth : num;
            }
        }

        private struct Field
        {
            public int Lanes;
            public float X0;
            public float Width;
            public float Gap;
            public float CenterExtra;
            public float Cx;
            public float JudgeY;
            public float Top;
            public float NoteH;
            public View View;

            public float SlotCentre(int lane)
            {
                return LaneX(lane, Lanes, X0, Width, Gap, CenterExtra, Cx) + Width * 0.5f;
            }

            public float Centre(int lane, float p)
            {
                return Cx + (SlotCentre(lane) - Cx) * p;
            }
        }

        internal const string HarmonyId = "com.local.lanereader.v2";
        internal const string HomePage = "https://space.bilibili.com/372127245";
        internal const string ReferenceMacro = "https://github.com/TonyLimps/ReADOFAIMacro";

        private const float LabelWidth = 270f;
        private const float SliderWidth = 200f;
        private const float NumberWidth = 66f;
        private const float RowGap = 6f;
        private const float IndentWidth = 16f;
        private const float HeaderWidth = 360f;

        internal static UnityModManager.ModEntry.ModLogger Logger;
        internal static Settings Cfg;
        internal static Harmony Harmony;
        internal static string ModPath;

        private static readonly ChartReader Chart = new ChartReader();
        private static ChartAnalyzer.Analysis _analysis;
        private static int _activeLanes = 4;
        private static bool _sharedVerticalMotion;
        private static string _lastPlanSummary = "";
        private static string _planFingerprint = "";

        private static Texture2D _white;
        private static Font _originalFont;
        private static bool _hidden;
        private static float _nextLogAt;
        private static bool _guiLogged;
        private static bool _suppressed;
        private static string _idleDiag;

        internal static int HookTickFrame = -1;
        internal static int HookDrawFrame = -1;
        internal static float HookTickTime = -999f;
        internal static float HookDrawTime = -999f;

        private static float _spinAngle;
        private static int _chartKey = -1;

        private static string _toastText = "";
        private static float _toastUntil = -1f;

        private static bool _showMultiKey = true;
        private static bool _showFingering = true;
        private static bool _showDisplay = false;
        private static bool _showLayout = false;
        private static bool _showAppearance = false;
        private static bool _showColourLane = true;
        private static bool _showColourNote = true;
        private static bool _showColourJudge = false;
        private static bool _showColourBeat = false;
        private static bool _showColourHold = false;
        private static bool _showBeat = false;
        private static bool _showAlign = false;
        private static bool _showExperimental = false;
        private static bool _showFun = false;
        private static bool _showOther = false;

        private static int _indentLevel;
        private static readonly Dictionary<string, string> _typed = new Dictionary<string, string>();
        private static double[] _chartTimes;
        private static int _chartTimesGeneration = -1;

        private static int _fpsFrames;
        private static float _fpsElapsed;
        private static float _fps = -1f;
        private static float _frameMs = -1f;

        public static bool Load(UnityModManager.ModEntry modEntry)
        {
            Logger = modEntry.Logger;
            ModPath = modEntry.Path;
            Cfg = Settings.Load(modEntry);
            L10n.Init(ModPath, Logger.Log);
            L10n.Use(string.IsNullOrEmpty(Cfg.Language) ? SystemLanguageCode() : Cfg.Language);
            Cfg.Language = L10n.Code;
            modEntry.OnGUI = OnGui;
            modEntry.OnSaveGUI = OnSaveGui;
            modEntry.OnUnload = OnUnload;
            try
            {
                Harmony = new Harmony(HarmonyId);
                Harmony.PatchAll(typeof(Plugin).Assembly);
                Logger.Log("harmony hooks applied (" + HarmonyId + ")");
            }
            catch (Exception ex)
            {
                Logger.Log("harmony patch failed - fallback watchdog will drive overlay: " + ex);
            }
            try { if (Harmony != null) ManagerChinese.Install(Harmony); }
            catch(Exception ex) { Logger.Log("Optional Chinese UI: " + ex.Message); }
            OverlayWatchdog.Install();
            LegacySuppressor.SuppressIfActive();
            Logger.Log("落拍 · Beatfall v3.9.1 (4K/6K/8K) ready");
            return true;
        }

        private static string SystemLanguageCode()
        {
            try
            {
                switch (Application.systemLanguage)
                {
                    case SystemLanguage.Chinese:
                    case SystemLanguage.ChineseSimplified:
                    case SystemLanguage.ChineseTraditional:
                        return "zh";
                    default:
                        return "en";
                }
            }
            catch
            {
                return "zh";
            }
        }

        private static void NextLanguage()
        {
            IList<string> available = L10n.Available;
            int cur = 0;
            for (int i = 0; i < available.Count; i++)
            {
                if (available[i] == L10n.Code) cur = i;
            }
            string next = available[(cur + 1) % available.Count];
            Cfg.Language = next;
            L10n.Use(next);
        }

        private static void OnSaveGui(UnityModManager.ModEntry modEntry)
        {
            if (Cfg != null)
            {
                Cfg.Save(modEntry);
            }
        }

        private static bool OnUnload(UnityModManager.ModEntry modEntry)
        {
            DemoStop("模组卸载");
            Chart.Reset();
            _planFingerprint = "";
            ReleaseLineMaterial();
            ReleaseBrush();
            ReleaseInk();
            ClearVisualHits();
            OverlayWatchdog.Remove();
            if (Harmony != null)
            {
                try { Harmony.UnpatchAll(HarmonyId); } catch { }
            }
            return true;
        }

        private static void ShowToast(string msg, float seconds = 2.4f)
        {
            _toastText = msg;
            _toastUntil = Time.unscaledTime + seconds;
        }

        private static int ResolveActiveLanes()
        {
            switch ((KeyCountMode)Mathf.Clamp(Cfg.KeyMode, 0, 3))
            {
                case KeyCountMode.Fixed4K: return 4;
                case KeyCountMode.Fixed6K: return 6;
                case KeyCountMode.Fixed8K: return 8;
                default:
                    return (_analysis.RecommendedLanes >= 4) ? KeyLayout.NormalizeLaneCount(_analysis.RecommendedLanes) : 4;
            }
        }

        private static string KeyModeName(int mode)
        {
            switch ((KeyCountMode)Mathf.Clamp(mode, 0, 3))
            {
                case KeyCountMode.Fixed4K: return "固定 4K";
                case KeyCountMode.Fixed6K: return "固定 6K";
                case KeyCountMode.Fixed8K: return "固定 8K";
                default: return "自动 (4K / 6K / 8K)";
            }
        }

        private static string FingeringName(int mode)
        {
            switch ((FingeringMethod)Mathf.Clamp(mode, 0, 3))
            {
                case FingeringMethod.AdofaiNative: return "Jipper 正统指法 (推荐)";
                case FingeringMethod.TimeReset: return "时间重置法 v2";
                case FingeringMethod.HandSplit: return "拆手序 v2（支持变速）";
                default: return "AdoFalling 流式 v2";
            }
        }

        private static void CheckOriginalModConflict()
        {
            try
            {
                UnityModManager.ModEntry orig = UnityModManager.FindMod("LaneReader");
                if (orig != null && orig.Active)
                {
                    GUILayout.Space(4f);
                    GUILayout.BeginHorizontal();
                    L("⚠ 检测到原版 LaneReader (4K) 仍在启用，建议停用原版以避免双层画面重叠：", GUILayout.Width(520f));
                    if (Btn("一键停用原版显示", GUILayout.Width(150f)))
                    {
                        orig.Active = false;
                    }
                    GUILayout.EndHorizontal();
                    GUILayout.Space(4f);
                }
            }
            catch
            {
            }
        }

        private static bool showCredits;
        private static void OnGui(UnityModManager.ModEntry modEntry)
        {
            if (Cfg == null) return;
            Cfg.EnsureEightSlotArrays();
            if (!_guiLogged)
            {
                _guiLogged = true;
                Logger.Log("3.9.1 settings panel drawing");
            }

            GUILayout.BeginVertical();
            L("落拍 · Beatfall  ·  3.9.0  /  老家伙易大山");
            L("LaneReader 三改版  ·  支持 4K、6K、8K 自动判轨、手序规划与下落显示");
            GUILayout.BeginHorizontal();
            if (Btn("三改主页", GUILayout.Width(148f))) Application.OpenURL(HomePage);
            if (Btn("版本沿革", GUILayout.Width(148f))) showCredits = !showCredits;
            GUILayout.EndHorizontal();
            if (showCredits)
            {
                L("第一版  ·  下落读谱框架与随机排键");
                L("第二版  ·  指法设计与排键逻辑");
                L("三改  ·  新增 6K 和 8K，扩展指法，修复排键问题，加入实验性显示功能。");
                GUILayout.BeginHorizontal();
                if (Btn("第一版作者", GUILayout.Width(138f))) Application.OpenURL("https://space.bilibili.com/1131023910");
                if (Btn("第二版视频", GUILayout.Width(138f))) Application.OpenURL("https://www.bilibili.com/video/BV1j6pE6MEAd/");
                if (Btn("原项目", GUILayout.Width(138f))) Application.OpenURL("https://github.com/fallingCB/LaneReader");
                GUILayout.EndHorizontal();
            }
            CheckOriginalModConflict();
            GUILayout.BeginHorizontal();
            L("轨道显示", GUILayout.Width(LabelWidth));
            L(!Cfg.Enabled?"未启用":_hidden?"已隐藏":Chart.LevelStanding()?"已显示":"已开启，等待试玩");
            if(Btn("恢复轨道显示",GUILayout.Width(155f)))SetOverlayVisible(true);
            L("显示 / 隐藏  "+Cfg.Key);
            GUILayout.EndHorizontal();

            int previewLanes = ResolveActiveLanes();
            GUILayout.BeginHorizontal();
            L("叠加层状态: ", GUILayout.Width(LabelWidth));
            if (Chart.Ready)
            {
                string reason = (L10n.Code == "zh") ? _analysis.ReasonZh : _analysis.ReasonEn;
                L(string.Format("{0} [{1}K] — {2}",
                    L10n.Tr("已读到谱面"),
                    previewLanes,
                    string.IsNullOrEmpty(reason) ? "" : reason));
            }
            else
            {
                L(Chart.Diagnostic);
            }
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            L("语言 / Language", GUILayout.Width(LabelWidth));
            if (Btn(L10n.Name, GUILayout.Width(160f)))
            {
                NextLanguage();
            }
            L("(lang\\ 里的 .txt 文件都会出现在这里)", GUILayout.Width(360f));
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if(Btn("UP主同款配置",GUILayout.Width(176f)))UseCreatorPreset(false);
            if(beforeCreator!=null && Btn("撤销套用",GUILayout.Width(105f)))UseCreatorPreset(true);
            GUILayout.EndHorizontal();
            Toggle("显示叠加层", ref Cfg.Enabled);
            GUILayout.BeginHorizontal();
            L("视觉风格",GUILayout.Width(LabelWidth));
            if(Btn((Cfg.StageVisuals && Cfg.InkWash?"● ":"")+L10n.Tr("飞白"),GUILayout.Width(101f))){Cfg.StageVisuals=true;Cfg.InkWash=true;}
            if(Btn((Cfg.StageVisuals && !Cfg.InkWash?"● ":"")+L10n.Tr("冰焰"),GUILayout.Width(101f))){Cfg.StageVisuals=true;Cfg.InkWash=false;}
            if(Btn((!Cfg.StageVisuals?"● ":"")+L10n.Tr("经典"),GUILayout.Width(101f)))Cfg.StageVisuals=false;
            GUILayout.EndHorizontal();
            Toggle("按键时轨道背景闪烁",ref Cfg.LaneKeyFlash);
            if(Cfg.LaneKeyFlash){
                Slider("轨道闪烁强度",ref Cfg.LaneFlashAmount,0f,1f,"F2");
                Slider("轨道闪烁时长 (ms)",ref Cfg.LaneFlashMs,40f,240f,"F0");
            }
            if(Cfg.StageVisuals){
                Toggle(Cfg.InkWash?"命中时落墨":"击中轨道光效",ref Cfg.ShowHitEffects);
                if(Cfg.ShowHitEffects)Slider("击打光效强度",ref Cfg.ImpactStrength,0f,1.4f,"F2");
                if(Cfg.ShowHitCombo || Cfg.ShowHitAccuracy)Slider("连击面板缩放",ref Cfg.ScoreZoom,.70f,1.45f,"F2");
            }
            Toggle("判定线实时反色（仅线内）", ref Cfg.SwapJudgeBackground);
            Toggle("砖块实时反色（仅音符内）",ref Cfg.InvertFallingNotes);
            if(Cfg.InvertFallingNotes){
                Slider("反色砖块不透明度",ref Cfg.InvertedNoteOpacity,0f,1f,"F2");
                L("1.00 为完整反色。反色期间保留边框，暂停使用自定义砖块图片和残影。");
            }
            Toggle("击中时判定线闪光", ref Cfg.FlashJudgeOnHit);
            if (Cfg.FlashJudgeOnHit) Slider("闪光时长 (ms)", ref Cfg.JudgePulseMs, 35f, 180f, "F0");
            Toggle("显示连击", ref Cfg.ShowHitCombo);
            Toggle("显示准度", ref Cfg.ShowHitAccuracy);
            if(Cfg.ShowHitCombo || Cfg.ShowHitAccuracy)
            {
                Slider("连击面板横向位置", ref Cfg.HitPanelX, 0f, 1f, "F3");
                Slider("连击面板纵向位置", ref Cfg.HitPanelY, 0f, 1f, "F3");
            }


            // ==== v2 核心新增：轨数与多指配置分区 ====
            if (Section("轨数模式（4K / 6K / 8K）", ref _showMultiKey))
            {
                using (Indent())
                {
                    GUILayout.BeginHorizontal();
                    L("轨数选择", GUILayout.Width(LabelWidth));
                    for (int m = 0; m < 4; m++)
                    {
                        string prefix = (Cfg.KeyMode == m) ? "● " : "○ ";
                        if (GUILayout.Button(prefix + L10n.Tr(KeyModeName(m)), GUILayout.Width(145f)))
                        {
                            Cfg.KeyMode = m;
                            _planFingerprint = "";
                        }
                    }
                    GUILayout.EndHorizontal();
                    GUILayout.Space(4f);

                    GUILayout.BeginHorizontal();
                    L("局内切轨快捷键", GUILayout.Width(LabelWidth));
                    string hkName = (Cfg.CycleKeyModeHotkey <= 0) ? L10n.Tr("关闭") : ((KeyCode)Cfg.CycleKeyModeHotkey).ToString();
                    if (GUILayout.Button(hkName, GUILayout.Width(140f)))
                    {
                        Cfg.CycleKeyModeHotkey = NextModeHotkey(Cfg.CycleKeyModeHotkey);
                    }
                    L("局内一键循环切换：自动 -> 4K -> 6K -> 8K");
                    GUILayout.EndHorizontal();
                    GUILayout.Space(4f);

                    if (Cfg.KeyMode == (int)KeyCountMode.Auto)
                    {
                        IntSlider("升轨最少高密段数", ref Cfg.AutoMinOverloads, 1, 25);
                        L("自动模式直接联动下方「4指轮指上限 BPM」与「6指轮指上限 BPM」判断整谱所需最高轨数。");
                    }

                    Toggle("6K/8K 自动缩放轨道宽度", ref Cfg.AutoScaleLaneWidth);
                    Slider("左右手中线额外间距 (px)", ref Cfg.CenterGapExtraPx, 0f, 60f, "F0");
                    Toggle("显示左右手中线分隔线", ref Cfg.ShowCenterDivider);

                    L(L10n.Tr("当前轨道键位排列: ") + KeyLayout.DefaultOrderDescription(previewLanes, Cfg));
                    GUILayout.BeginHorizontal();
                    L("一键键位标签预设", GUILayout.Width(LabelWidth));
                    if (Btn("标准 (ASDF / JKL;)", GUILayout.Width(145f)))
                    {
                        Cfg.CustomLabels4K = "D F J K";
                        Cfg.CustomLabels6K = "S D F J K L";
                        Cfg.CustomLabels8K = "A S D F J K L ;";
                        _planFingerprint = "";
                    }
                    if (Btn("JKV键位 (123R / O-=BS)", GUILayout.Width(175f)))
                    {
                        Cfg.CustomLabels4K = "3 R O -";
                        Cfg.CustomLabels6K = "2 3 R O - =";
                        Cfg.CustomLabels8K = "1 2 3 R O - = Back";
                        _planFingerprint = "";
                    }
                    if (Btn("高阶8指 (Tab12E / P=BS\\)", GUILayout.Width(185f)))
                    {
                        Cfg.CustomLabels4K = "2 E P =";
                        Cfg.CustomLabels6K = "1 2 E P = BS";
                        Cfg.CustomLabels8K = "Tab 1 2 E P = BS \\";
                        _planFingerprint = "";
                    }
                    GUILayout.EndHorizontal();

                    TextRow("4K 标签 (空格分隔)", ref Cfg.CustomLabels4K);
                    TextRow("6K 标签 (空格分隔)", ref Cfg.CustomLabels6K);
                    TextRow("8K 标签 (空格分隔)", ref Cfg.CustomLabels8K);
                }
            }

            // ==== 排键（手序）分区 ====
            if (Section("排键（手序）", ref _showFingering))
            {
                using (Indent())
                {
                    L(L10n.Tr("当前生效轨数: ") + previewLanes + "K   (" + KeyLayout.DefaultOrderDescription(previewLanes, Cfg) + ")");
                    if (!string.IsNullOrEmpty(_lastPlanSummary))
                    {
                        L(L10n.Tr("排键摘要: ") + _lastPlanSummary);
                    }

                    GUILayout.BeginHorizontal();
                    L("手法", GUILayout.Width(LabelWidth));
                    if (Btn(FingeringName(Cfg.FingeringMode), GUILayout.Width(240f)))
                    {
                        Cfg.FingeringMode = (Cfg.FingeringMode + 1) % 4;
                        _planFingerprint = "";
                    }
                    if (Btn("刷新手序", GUILayout.Width(110f)))
                    {
                        _planFingerprint = "";
                    }
                    GUILayout.EndHorizontal();

                    if (Cfg.FingeringMode == (int)FingeringMethod.AdofaiNative)
                    {
                        DrawRevisions();
                    }
                    else if (Cfg.FingeringMode == (int)FingeringMethod.TimeReset)
                    {
                        L("· 时间重置法 v2：支持高K下按局部 BPM 降维、惯用手正拍重置与单手双押。");
                    }
                    else if (Cfg.FingeringMode == (int)FingeringMethod.HandSplit)
                    {
                        L("· 拆手序 v2（基于 ReADOFAIMacro 升级）：支持按节拍切窗、跟随变速及高K低速降维。");
                    }
                    else
                    {
                        L("· AdoFalling 流式 v2：慢速左右食指交替，高速沿全部轨道顺次楼梯滚指。");
                    }

                    if (Cfg.FingeringMode == (int)FingeringMethod.AdofaiNative || Cfg.FingeringMode == (int)FingeringMethod.TimeReset)
                    {
                        GUILayout.Space(3f);
                        GUILayout.BeginHorizontal();
                        L("惯用手", GUILayout.Width(LabelWidth));
                        if (Btn(Cfg.DominantRight ? "● 右手 (推荐)" : "○ 右手 (推荐)", GUILayout.Width(135f)))
                        {
                            Cfg.DominantRight = true;
                            _planFingerprint = "";
                        }
                        if (Btn(!Cfg.DominantRight ? "● 左手 (镜像)" : "○ 左手 (镜像)", GUILayout.Width(135f)))
                        {
                            Cfg.DominantRight = false;
                            _planFingerprint = "";
                        }
                        GUILayout.EndHorizontal();

                        Toggle("拍子优先（重拍/整拍锚定惯用手）", ref Cfg.BeatPriority);
                    }

                    if (Cfg.FingeringMode == (int)FingeringMethod.AdofaiNative)
                    {
                        GUILayout.BeginHorizontal();
                        L("人性化解法预设", GUILayout.Width(LabelWidth));
                        if (Btn((Cfg.FingeringPreset == 0 ? "● " : "○ ") + L10n.Tr("Sharky/拍子优先(推荐)"), GUILayout.Width(175f)))
                        {
                            Cfg.FingeringPreset = 0;
                            Cfg.BeatPriority = true;
                            Cfg.TripletStyle = 0;
                            Cfg.GallopStyle = 0;
                            _planFingerprint = "";
                        }
                        if (Btn((Cfg.FingeringPreset == 1 ? "● " : "○ ") + L10n.Tr("Jipper 纯净对称"), GUILayout.Width(145f)))
                        {
                            Cfg.FingeringPreset = 1;
                            Cfg.BeatPriority = false;
                            Cfg.TripletStyle = 1;
                            Cfg.GallopStyle = 1;
                            _planFingerprint = "";
                        }
                        if (Btn((Cfg.FingeringPreset == 2 ? "● " : "○ ") + L10n.Tr("强拍极简稳拍"), GUILayout.Width(135f)))
                        {
                            Cfg.FingeringPreset = 2;
                            Cfg.BeatPriority = true;
                            Cfg.TripletStyle = 0;
                            Cfg.GallopStyle = 0;
                            _planFingerprint = "";
                        }
                        GUILayout.EndHorizontal();

                        GUILayout.BeginHorizontal();
                        L("三连音解法", GUILayout.Width(LabelWidth));
                        if (Btn(TripletStyleName(Cfg.TripletStyle, Cfg.DominantRight), GUILayout.Width(280f)))
                        {
                            Cfg.TripletStyle = (Cfg.TripletStyle + 1) % 3;
                            _planFingerprint = "";
                        }
                        GUILayout.EndHorizontal();

                        GUILayout.BeginHorizontal();
                        L("马蹄 / 附点解法", GUILayout.Width(LabelWidth));
                        if (Btn(GallopStyleName(Cfg.GallopStyle, Cfg.DominantRight), GUILayout.Width(280f)))
                        {
                            Cfg.GallopStyle = (Cfg.GallopStyle + 1) % 2;
                            _planFingerprint = "";
                        }
                        GUILayout.EndHorizontal();
                        GUILayout.Space(3f);
                    }

                    Toggle("高K模式下未达速度自动降维用低K手法", ref Cfg.DownshiftLowKey);
                    if (Cfg.DownshiftLowKey)
                    {
                        L("匀速直道优先用左右食指交替。短音超限或接近上限的连续长短拍会改用轮指。");
                    }

                    Slider(Cfg.PlannerRevision>=361 && Cfg.FingeringMode==3 ? "合并窗口 (毫秒，普通段上限 10.5)" : Cfg.PlannerRevision==360 && Cfg.FingeringMode==3 ? "普通合并窗口 (毫秒，上限 10.5)" : "伪双押合并窗口 (毫秒)", ref Cfg.MergeRollMs, 0f, 80f, "F0");
                    if(Cfg.FingeringMode==3 && (Cfg.PlannerRevision==342 || VersionRules.Timed(Cfg.PlannerRevision,previewLanes))){
                        GUILayout.BeginHorizontal();
                        L(Cfg.PlannerRevision==342?"智能伪双押识别（会移动落点）":"短二连换手轮指（保留落点）",GUILayout.Width(LabelWidth));
                        if(Btn(Cfg.RhythmPairMode==1?"保守":Cfg.RhythmPairMode==2?"自适应":"关闭",GUILayout.Width(130f))){
                            Cfg.RhythmPairMode=(Cfg.RhythmPairMode+1)%3;
                            _planFingerprint="";
                        }
                        if(Chart.Ready) GUILayout.Label("本谱组数 "+_addedPairs);
                        GUILayout.EndHorizontal();
                    }
                    Slider("单手双押上限 BPM (超限改左右手交替)", ref Cfg.SingleHandChordMaxBpm, 160f, 650f, "F0");
                    Slider("1指单点上限 BPM (超限改2指交互)", ref Cfg.SingleTapMaxBpm, 100f, 450f, "F0");
                    Slider("2指硬抗上限 BPM (超限升4指轮指)", ref Cfg.TwoKeyAltMaxBpm, 420f, 1150f, "F0");
                    Slider("4指轮指上限 BPM (超限升6指轮指)", ref Cfg.FourKeyRollMaxBpm, 800f, 2200f, "F0");
                    Slider("6指轮指上限 BPM (超限升8指轮指)", ref Cfg.SixKeyRollMaxBpm, 1200f, 3500f, "F0");

                    if (Cfg.FingeringMode != (int)FingeringMethod.AdoFalling)
                    {
                        GUILayout.BeginHorizontal();
                        L(Cfg.FingeringMode==3 && Cfg.PlannerRevision==400 ? "基础轮指方向" : "轮指方向", GUILayout.Width(LabelWidth));
                        if (Btn(RollDirectionLabel(previewLanes, Cfg.OuterRoll), GUILayout.Width(250f)))
                        {
                            Cfg.OuterRoll = !Cfg.OuterRoll;
                            _planFingerprint = "";
                        }
                        GUILayout.EndHorizontal();
                        if(Cfg.FingeringMode==3 && Cfg.PlannerRevision==400){
                            GUILayout.BeginHorizontal();
                            L("连续轮指（6K / 8K）",GUILayout.Width(LabelWidth));
                            string sweep=Cfg.SweepDirection==1?"顺轮（左 → 右）":
                                Cfg.SweepDirection==2?"逆轮（右 → 左）":"跟随基础方向";
                            if(Btn(sweep,GUILayout.Width(250f))){
                                Cfg.SweepDirection=(Cfg.SweepDirection+1)%3;
                                _planFingerprint="";
                            }
                            GUILayout.EndHorizontal();
                            L("顺轮和逆轮只影响连续 3+3、4+4。单点、双押和 4K 保留基础方向。");
                        }
                    }

                    if (Cfg.FingeringMode == (int)FingeringMethod.TimeReset)
                    {
                        Slider("主手重置间隔 (毫秒)", ref Cfg.ResetMs, 60f, 800f, "F0");
                    }
                    else if (Cfg.FingeringMode == (int)FingeringMethod.HandSplit)
                    {
                        Toggle("跟随谱面变速（局部 BPM）", ref Cfg.HandSplitFollowTempo);
                        Slider("最大硬抗 BPM", ref Cfg.MaxHardResistBpm, 400f, 1400f, "F0");
                    }
                    else if (Cfg.FingeringMode == (int)FingeringMethod.AdoFalling)
                    {
                        Slider("轮指窗口 (毫秒)", ref Cfg.RollWindowMs, 40f, 400f, "F0");
                    }
                }
            }

            if (Section("显示", ref _showDisplay))
            {
                using (Indent())
                {
                    Toggle("轨道", ref Cfg.ShowLanes);
                    Toggle("音符", ref Cfg.ShowNotes);
                    Toggle("键位标签", ref Cfg.ShowKeyLabels);
                    Toggle("判定框", ref Cfg.ShowJudgeBoxes);
                    if(!Cfg.StageVisuals)Toggle("打击弹跳", ref Cfg.ShowHitEffects);
                    Toggle("音符边框", ref Cfg.ShowNoteBorder);
                    if (Cfg.ShowNoteBorder)
                    {
                        Slider("边框粗细 (px)", ref Cfg.NoteBorderPx, 1f, 8f, "F0");
                    }
                    Toggle("显示帧数 (判定线下方)", ref Cfg.ShowFps);
                    Toggle("全屏纯色背景（挡住游戏画面）", ref Cfg.BackgroundEnabled);
                    if (Cfg.BackgroundEnabled)
                    {
                        ColourRow("背景色", ref Cfg.BackgroundColour);
                    }
                    Toggle("用自定义音符图片", ref Cfg.NoteImageEnabled);
                    if (Cfg.NoteImageEnabled)
                    {
                        GUILayout.BeginHorizontal();
                        L("图片路径", GUILayout.Width(LabelWidth));
                        Cfg.NoteImagePath = GUILayout.TextField(Cfg.NoteImagePath, GUILayout.Width(320f));
                        if (Btn("重新加载", GUILayout.Width(90f)))
                        {
                            NoteImage.Instance.Invalidate(NoteImage.Note);
                        }
                        GUILayout.EndHorizontal();
                        Toggle("保持宽高比", ref Cfg.NoteImageKeepAspect);
                        NoteImage.Instance.Get(NoteImage.Note, Cfg.NoteImagePath);
                        L(L10n.Tr("状态: ") + NoteImage.Instance.Status(NoteImage.Note));
                    }
                    Toggle("长按线条用自定义图片", ref Cfg.HoldImageEnabled);
                    if (Cfg.HoldImageEnabled)
                    {
                        GUILayout.BeginHorizontal();
                        L("长按图片路径", GUILayout.Width(LabelWidth));
                        Cfg.HoldImagePath = GUILayout.TextField(Cfg.HoldImagePath, GUILayout.Width(320f));
                        if (Btn("重新加载", GUILayout.Width(90f)))
                        {
                            NoteImage.Instance.Invalidate(NoteImage.Hold);
                        }
                        GUILayout.EndHorizontal();
                        NoteImage.Instance.Get(NoteImage.Hold, Cfg.HoldImagePath);
                        L(L10n.Tr("状态: ") + NoteImage.Instance.Status(NoteImage.Hold));
                        Slider("重复间隔 (拍, 0=整条一张)", ref Cfg.HoldImageRepeatBeats, 0f, 4f, "F2");
                    }
                }
            }

            if (Section("布局", ref _showLayout))
            {
                using (Indent())
                {
                    Slider("下落速度 (px/秒 @1080p)", ref Cfg.NoteSpeedPxPerSec, 50f, 3500f, "F0");
                    Slider("音符高度 (px)", ref Cfg.NoteHeightPx, 4f, 120f, "F0");
                    Slider("基准轨道宽度 (px, 4K)", ref Cfg.LaneWidthPx, 36f, 400f, "F0");
                    Slider("轨道间距 (px)", ref Cfg.LaneGapPx, 0f, 80f, "F0");
                    Slider("左右手中线额外间距 (px)", ref Cfg.CenterGapExtraPx, 0f, 60f, "F0");
                    Slider("判定线高度 (0~1)", ref Cfg.JudgeLineY, 0f, 1f, "F3");
                    Toggle("显示判定线", ref Cfg.ShowJudgeLine);
                    if (Cfg.ShowJudgeLine)
                    {
                        Toggle("判定线横跨全屏", ref Cfg.JudgeLineFullWidth);
                        if (!Cfg.JudgeLineFullWidth)
                        {
                            Slider("判定线长度 (% 屏宽)", ref Cfg.JudgeLineWidthPercent, 5f, 100f, "F0");
                        }
                    }
                    Slider("水平偏移 (px)", ref Cfg.OffsetXPx, -1200f, 1200f, "F0");
                    Slider("轨道长度 (px, 0=自动到屏幕顶)", ref Cfg.LaneLengthPx, 0f, 3200f, "F0");
                    Slider("轨道背景透明度", ref Cfg.LaneOpacity, 0f, 1f, "F3");
                    Slider("整体旋转 (度)", ref Cfg.RotationDegrees, 0f, 360f, "F0");
                }
            }

            if (Section("外观 / 颜色", ref _showAppearance))
            {
                using (Indent())
                {
                    L("主题（一键套用，支持 8 指色彩层次）:");
                    for (int i = 0; i < Themes.Names.Length; i += 2)
                    {
                        GUILayout.BeginHorizontal();
                        if (Btn(Themes.Names[i], GUILayout.Width(250f)))
                        {
                            Themes.Apply(Cfg, i);
                        }
                        if (i + 1 < Themes.Names.Length && Btn(Themes.Names[i + 1], GUILayout.Width(250f)))
                        {
                            Themes.Apply(Cfg, i + 1);
                        }
                        GUILayout.EndHorizontal();
                    }

                    if (Section("轨道", ref _showColourLane))
                    {
                        using (Indent())
                        {
                            ColourToggle("轨道底色", ref Cfg.LaneSeparate);
                            if (Cfg.LaneSeparate)
                            {
                                for (int j = 0; j < previewLanes; j++)
                                {
                                    int slot = Settings.ColorSlotIndex(j, previewLanes);
                                    ColourRow(LaneLabelForColor(j, previewLanes, "底色"), ref Cfg.LaneColours[slot]);
                                }
                            }
                            else
                            {
                                ColourRow("轨道底色", ref Cfg.LaneColour);
                            }
                            Slider("轨道底色总透明度", ref Cfg.LaneOpacity, 0f, 1f, "F3");
                            ColourToggle("轨道边框", ref Cfg.LaneEdgeSeparate);
                            if (Cfg.LaneEdgeSeparate)
                            {
                                for (int k = 0; k < previewLanes; k++)
                                {
                                    int slot = Settings.ColorSlotIndex(k, previewLanes);
                                    ColourRow(LaneLabelForColor(k, previewLanes, "边框"), ref Cfg.LaneEdgeColours[slot]);
                                }
                            }
                            else
                            {
                                ColourRow("轨道边框色", ref Cfg.LaneEdgeColour);
                            }
                            Slider("边框粗细 (px)", ref Cfg.LaneEdgePx, 1f, 12f, "F0");
                        }
                    }

                    if (Section("音符", ref _showColourNote))
                    {
                        using (Indent())
                        {
                            ColourToggle("音符", ref Cfg.NoteSeparate);
                            if (Cfg.NoteSeparate)
                            {
                                for (int l = 0; l < previewLanes; l++)
                                {
                                    int slot = Settings.ColorSlotIndex(l, previewLanes);
                                    ColourRow(LaneLabelForColor(l, previewLanes, "音符"), ref Cfg.NoteColours[slot]);
                                }
                            }
                            else
                            {
                                ColourRow("音符", ref Cfg.NoteColour);
                            }
                            ColourToggle("音符边框", ref Cfg.NoteEdgeSeparate);
                            if (Cfg.NoteEdgeSeparate)
                            {
                                for (int m = 0; m < previewLanes; m++)
                                {
                                    int slot = Settings.ColorSlotIndex(m, previewLanes);
                                    ColourRow(LaneLabelForColor(m, previewLanes, "边框"), ref Cfg.NoteEdgeColours[slot]);
                                }
                            }
                            else
                            {
                                ColourRow("音符边框色", ref Cfg.NoteEdgeColour);
                            }
                        }
                    }

                    if (Section("判定线 / 判定框", ref _showColourJudge))
                    {
                        using (Indent())
                        {
                            ColourRow("判定线", ref Cfg.JudgeLineColour);
                            ColourRow("判定框", ref Cfg.JudgeBoxColour);
                            ColourRow("中线分隔线", ref Cfg.CenterDividerColour);
                            ColourRow("键位标签", ref Cfg.LabelColour);
                            ColourRow("帧数文字", ref Cfg.FpsColour);
                        }
                    }

                    if (Section("小节线", ref _showColourBeat))
                    {
                        using (Indent())
                        {
                            ColourRow("细线（每拍）", ref Cfg.BeatLineColour);
                            ColourRow("粗线（每小节）", ref Cfg.BarLineColour);
                            Slider("线总透明度", ref Cfg.BeatLineAlpha, 0f, 1f, "F3");
                        }
                    }

                    if (Section("长按（hold）", ref _showColourHold))
                    {
                        using (Indent())
                        {
                            ColourToggle("长按线条", ref Cfg.HoldSeparate);
                            if (Cfg.HoldSeparate)
                            {
                                for (int n = 0; n < previewLanes; n++)
                                {
                                    int slot = Settings.ColorSlotIndex(n, previewLanes);
                                    ColourRow(LaneLabelForColor(n, previewLanes, "长按"), ref Cfg.HoldColours[slot]);
                                }
                            }
                            else
                            {
                                ColourRow("长按线条色", ref Cfg.HoldColour);
                            }
                            Slider("线条粗细（轨道宽的比例）", ref Cfg.HoldWidthFraction, 0.05f, 1f, "F2");
                        }
                    }
                }
            }

            if (Section("小节线", ref _showBeat))
            {
                using (Indent())
                {
                    Toggle("显示小节线", ref Cfg.ShowBeatLines);
                    if (Cfg.ShowBeatLines)
                    {
                        IntSlider("每小节拍数 (3=3/4, 4=4/4)", ref Cfg.BeatsPerBar, 2, 8);
                        Slider("小节起点偏移 (拍)", ref Cfg.BeatPhaseBeats, -8f, 8f, "F2");
                        Slider("线透明度", ref Cfg.BeatLineAlpha, 0f, 1f, "F3");
                        Slider("细线粗细 (px)", ref Cfg.BeatLineThicknessPx, 1f, 8f, "F0");
                        Slider("粗线粗细 (px)", ref Cfg.BarLineThicknessPx, 1f, 12f, "F0");
                        Toggle("横跨全屏", ref Cfg.BeatLineFullWidth);
                    }
                }
            }

            if (Section("对齐", ref _showAlign))
            {
                using (Indent())
                {
                    Slider("时间偏移 (秒)", ref Cfg.TimeOffsetSeconds, -1f, 1f, "F4");
                    L("只影响叠加层显示，不动游戏判定。");
                }
            }

            if (Section("实验性", ref _showExperimental))
            {
                using (Indent())
                {
                    Toggle("3D 轨道（灭点在轨道顶端）", ref Cfg.ThreeDLanes);
                    if (Cfg.ThreeDLanes)
                    {
                        Slider("透视强度", ref Cfg.ThreeDStrength, 0.3f, 3f, "F2");
                    }
                    Toggle("长按（hold）支持", ref Cfg.HoldSupport);
                    Toggle("平滑下落（重影拖尾）", ref Cfg.SmoothFalling);
                    if (Cfg.SmoothFalling)
                    {
                        IntSlider("拖尾层数", ref Cfg.SmoothGhosts, 1, 24);
                        Slider("拖尾长度 (毫秒)", ref Cfg.SmoothTrailMs, 4f, 200f, "F0");
                        Slider("拖尾浓度", ref Cfg.SmoothStrength, 0f, 1f, "F2");
                    }
                    Toggle("补帧（叠加前后帧）", ref Cfg.FrameBlendEnabled);
                    if (Cfg.FrameBlendEnabled)
                    {
                        Slider("前后帧透明度", ref Cfg.FrameBlendAlpha, 0f, 1f, "F2");
                        Slider("前后帧间隔 (帧)", ref Cfg.FrameBlendOffset, 0.1f, 4f, "F2");
                    }
                    if (Section("娱乐", ref _showFun))
                    {
                        using (Indent())
                        {
                            Toggle("轨道乱飞", ref Cfg.FunFly);
                            if (Cfg.FunFly)
                            {
                                Slider("乱飞幅度 (px)", ref Cfg.FunFlyAmplitudePx, 0f, 900f, "F0");
                                Slider("乱飞速度", ref Cfg.FunFlySpeed, 0.02f, 3f, "F2");
                            }
                            Toggle("轨道持续旋转", ref Cfg.FunSpin);
                            if (Cfg.FunSpin)
                            {
                                Slider("旋转速度 (度/秒)", ref Cfg.FunSpinSpeed, 5f, 180f, "F0");
                            }
                            Toggle("多花瓣（轨道环绕展开）", ref Cfg.FunPetals);
                        }
                    }
                }
            }

            DemoMenu();

            if (Section("其它", ref _showOther))
            {
                using (Indent())
                {
                    if (Btn(L10n.Tr("显示/隐藏切换键: ") + Cfg.Key, GUILayout.Width(220f)))
                    {
                        Cfg.ToggleKey = NextToggleKey(Cfg.ToggleKey);
                    }
                    Toggle("输出诊断日志", ref Cfg.DebugLog);
                    GUILayout.BeginHorizontal();
                    if (Btn("恢复默认", GUILayout.Width(110f)))
                    {
                        Cfg = new Settings();
                        _planFingerprint = "";
                    }
                    if (Btn("保存", GUILayout.Width(110f)))
                    {
                        Cfg.Save(modEntry);
                    }
                    GUILayout.EndHorizontal();
                    L("改动即时生效；「保存」写进 Settings.json，关面板时 UMM 也会自动保存。");
                }
            }

            GUILayout.EndVertical();
        }

        private static string LaneLabelForColor(int lane, int laneCount, string suffix)
        {
            return L10n.Tr("轨道") + " " + (lane + 1) + " (" + KeyLayout.KeyLabel(lane, laneCount, Cfg) + ") " + L10n.Tr(suffix);
        }

        private static string RollDirectionLabel(int laneCount, bool outerRoll)
        {
            int n = KeyLayout.NormalizeLaneCount(laneCount);
            int half = n / 2;
            string sampleRight = "";
            string sampleLeft = "";
            if (outerRoll)
            {
                for (int i = n - 1; i >= half; i--) sampleRight += KeyLayout.KeyLabel(i, n, Cfg);
                for (int i = 0; i < half; i++) sampleLeft += KeyLayout.KeyLabel(i, n, Cfg);
                return L10n.Tr("由外向内") + " (" + sampleRight + " / " + sampleLeft + ")";
            }
            else
            {
                for (int i = half; i < n; i++) sampleRight += KeyLayout.KeyLabel(i, n, Cfg);
                for (int i = half - 1; i >= 0; i--) sampleLeft += KeyLayout.KeyLabel(i, n, Cfg);
                return L10n.Tr("由内向外") + " (" + sampleRight + " / " + sampleLeft + ")";
            }
        }

        private static string TripletStyleName(int style, bool domRight)
        {
            switch (style)
            {
                case 0:
                    return L10n.Tr(domRight ? "拍头锚定 (JK-F / 极速升3+3，推荐)" : "拍头锚定 (FD-J / 极速升3+3，推荐)");
                case 1:
                    return L10n.Tr("对称轮指 (3+3 单手三指轮)");
                default:
                    return L10n.Tr("双指交互硬抗 (J-F-J / F-J-F)");
            }
        }

        private static string GallopStyleName(int style, bool domRight)
        {
            if (style == 0)
            {
                return L10n.Tr(domRight ? "右手稳拍 + 极短二连单手切 (推荐)" : "左手稳拍 + 极短二连单手切 (推荐)");
            }
            return L10n.Tr("纯左右交替 (J <-> F)");
        }

        private static void TextRow(string label, ref string val)
        {
            GUILayout.BeginHorizontal();
            L(label, GUILayout.Width(LabelWidth));
            string edited = GUILayout.TextField(val ?? "", GUILayout.Width(280f));
            if (edited != val)
            {
                val = edited;
                _planFingerprint = "";
            }
            GUILayout.EndHorizontal();
            GUILayout.Space(RowGap);
        }

        private static void L(string text, params GUILayoutOption[] options)
        {
            GUILayout.Label(L10n.Tr(text), options);
        }

        private static bool Btn(string text, params GUILayoutOption[] options)
        {
            return GUILayout.Button(L10n.Tr(text), options);
        }

        private static bool Section(string title, ref bool open)
        {
            GUILayout.Space(6f);
            GUILayout.BeginHorizontal();
            float width = Mathf.Max(120f, HeaderWidth - (float)_indentLevel * IndentWidth);
            if (Btn((open ? "▼ " : "▶ ") + L10n.Tr(title), GUILayout.Width(width)))
            {
                open = !open;
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            return open;
        }

        private static IDisposable Indent()
        {
            GUILayout.BeginHorizontal();
            GUILayout.Space(IndentWidth);
            GUILayout.BeginVertical();
            _indentLevel++;
            return new IndentScope();
        }

        private static void Toggle(string label, ref bool value)
        {
            GUILayout.BeginHorizontal();
            L(label, GUILayout.Width(LabelWidth));
            value = GUILayout.Toggle(value, L10n.Tr(value ? "开" : "关"), GUILayout.Width(80f));
            GUILayout.EndHorizontal();
            GUILayout.Space(RowGap);
        }

        private static void Slider(string label, ref float value, float min, float max, string format)
        {
            GUILayout.BeginHorizontal();
            L(label, GUILayout.Width(LabelWidth));
            float num = GUILayout.HorizontalSlider(value, min, max, GUILayout.Width(SliderWidth));
            if (num != value)
            {
                value = num;
            }
            if (!_typed.TryGetValue(label, out var textVal))
            {
                textVal = value.ToString(format);
            }
            GUI.SetNextControlName(label);
            string text = GUILayout.TextField(textVal, GUILayout.Width(NumberWidth));
            if (GUI.GetNameOfFocusedControl() == label)
            {
                _typed[label] = text;
                if (EnterPressed())
                {
                    value = Commit(label, text, value, min, max);
                    _typed[label] = value.ToString(format);
                }
            }
            else if (_typed.ContainsKey(label))
            {
                value = Commit(label, textVal, value, min, max);
            }
            GUILayout.EndHorizontal();
            GUILayout.Space(RowGap);
        }

        private static void IntSlider(string label, ref int value, int min, int max)
        {
            GUILayout.BeginHorizontal();
            L(label, GUILayout.Width(LabelWidth));
            int num = Mathf.RoundToInt(GUILayout.HorizontalSlider(value, min, max, GUILayout.Width(SliderWidth)));
            if (num != value)
            {
                value = num;
            }
            if (!_typed.TryGetValue(label, out var textVal))
            {
                textVal = value.ToString();
            }
            GUI.SetNextControlName(label);
            string text = GUILayout.TextField(textVal, GUILayout.Width(NumberWidth));
            if (GUI.GetNameOfFocusedControl() == label)
            {
                _typed[label] = text;
                if (EnterPressed())
                {
                    value = Mathf.RoundToInt(Commit(label, text, value, min, max));
                    _typed[label] = value.ToString();
                }
            }
            else if (_typed.ContainsKey(label))
            {
                value = Mathf.RoundToInt(Commit(label, textVal, value, min, max));
            }
            GUILayout.EndHorizontal();
            GUILayout.Space(RowGap);
        }

        private static void ColourRow(string label, ref Color c)
        {
            GUILayout.BeginHorizontal();
            L(label, GUILayout.Width(160f));
            c.r = Channel("R", c.r);
            c.g = Channel("G", c.g);
            c.b = Channel("B", c.b);
            c.a = Channel("A", c.a);
            string ctrl = "hex:" + label;
            if (!_typed.TryGetValue(ctrl, out var value))
            {
                value = Hex(c);
            }
            GUI.SetNextControlName(ctrl);
            string text = GUILayout.TextField(value, GUILayout.Width(74f));
            if (GUI.GetNameOfFocusedControl() == ctrl)
            {
                _typed[ctrl] = text;
                if (EnterPressed())
                {
                    c = ParseHex(text, c);
                    _typed[ctrl] = Hex(c);
                }
            }
            else if (_typed.ContainsKey(ctrl))
            {
                c = ParseHex(value, c);
            }
            GUILayout.EndHorizontal();
            GUILayout.Space(RowGap);
        }

        private static float Channel(string axis, float v)
        {
            L(axis, GUILayout.Width(13f));
            return GUILayout.HorizontalSlider(v, 0f, 1f, GUILayout.Width(52f));
        }

        private static void ColourToggle(string label, ref bool value)
        {
            GUILayout.BeginHorizontal();
            L(label, GUILayout.Width(160f));
            value = GUILayout.Toggle(value, L10n.Tr(value ? "各轨单独" : "全轨统一"), GUILayout.Width(100f));
            GUILayout.EndHorizontal();
            GUILayout.Space(RowGap);
        }

        private static string Hex(Color c)
        {
            return ((int)(Mathf.Clamp01(c.r) * 255f + 0.5f)).ToString("X2")
                + ((int)(Mathf.Clamp01(c.g) * 255f + 0.5f)).ToString("X2")
                + ((int)(Mathf.Clamp01(c.b) * 255f + 0.5f)).ToString("X2")
                + ((int)(Mathf.Clamp01(c.a) * 255f + 0.5f)).ToString("X2");
        }

        private static Color ParseHex(string text, Color current)
        {
            if (text == null) return current;
            text = text.Trim().TrimStart('#');
            if (text.Length != 6 && text.Length != 8) return current;
            int a = 255;
            if (!int.TryParse(text.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r)
                || !int.TryParse(text.Substring(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g)
                || !int.TryParse(text.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
            {
                return current;
            }
            if (text.Length == 8 && !int.TryParse(text.Substring(6, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out a))
            {
                return current;
            }
            return new Color(r / 255f, g / 255f, b / 255f, a / 255f);
        }

        private static bool EnterPressed()
        {
            Event current = Event.current;
            if (current != null && current.type == EventType.KeyDown)
            {
                return current.keyCode == KeyCode.Return || current.keyCode == KeyCode.KeypadEnter || current.keyCode == KeyCode.Tab;
            }
            return false;
        }

        private static float Commit(string key, string text, float current, float min, float max)
        {
            _typed.Remove(key);
            if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var result)
                || float.IsNaN(result) || float.IsInfinity(result))
            {
                return current;
            }
            return Mathf.Clamp(result, min, max);
        }

        private static int NextToggleKey(int current)
        {
            int[] keys = new int[7] { 289, 288, 287, 290, 291, 9, 96 };
            for (int i = 0; i < keys.Length; i++)
            {
                if (keys[i] == current) return keys[(i + 1) % keys.Length];
            }
            return keys[0];
        }

        private static int NextModeHotkey(int current)
        {
            // F9(290) -> F7(288) -> F6(287) -> F10(291) -> 关闭(0)
            int[] keys = new int[5] { 290, 288, 287, 291, 0 };
            for (int i = 0; i < keys.Length; i++)
            {
                if (keys[i] == current) return keys[(i + 1) % keys.Length];
            }
            return keys[0];
        }

        private static int _lastToggleFrame=-1;
        private static void SetOverlayVisible(bool visible){
            _hidden=!visible;
            if(visible){
                Cfg.Enabled=true;
                Chart.ResetRenderClock();
                ShowToast("落拍已显示");
            }
            Logger.Log("overlay " + (_hidden ? "hidden" : "shown"));
        }

        internal static void Tick()
        {
            if (Cfg == null) return;
            DemoControls();
            if (Cfg.Enabled)
            {
                LegacySuppressor.SuppressIfActive();
            }
            MeasureFrameRate();

            if (Cfg.FunSpin)
            {
                _spinAngle = Mathf.Repeat(_spinAngle + Time.unscaledDeltaTime * Cfg.FunSpinSpeed, 360f);
            }
            else
            {
                _spinAngle = 0f;
            }

            if (Cfg.Enabled && Input.GetKeyDown(Cfg.Key) && _lastToggleFrame!=Time.frameCount)
            {
                _lastToggleFrame=Time.frameCount;
                SetOverlayVisible(_hidden);
            }

            if (Cfg.CycleKeyModeHotkey > 0 && Input.GetKeyDown(Cfg.ModeSwitchKey))
            {
                Cfg.KeyMode = (Cfg.KeyMode + 1) % 4;
                _planFingerprint = "";
                int target = ResolveActiveLanes();
                ShowToast(L10n.Tr("轨数模式: ") + L10n.Tr(KeyModeName(Cfg.KeyMode)) + " -> " + target + "K");
            }

            bool suppressed = !Cfg.Enabled || _hidden;
            if (suppressed != _suppressed)
            {
                _suppressed = suppressed;
                Logger.Log(suppressed ? ("overlay suppressed: Enabled=" + Cfg.Enabled + " hidden=" + _hidden) : "overlay resumed");
            }
            if (suppressed) { DemoStop("已关闭落拍显示"); return; }

            bool shouldLog = Cfg.DebugLog && Time.unscaledTime >= _nextLogAt;
            if (shouldLog)
            {
                _nextLogAt = Time.unscaledTime + 2f;
            }

            Chart.Poll(shouldLog);
            bool frozen = Chart.IsFrozen();
            if (!Chart.Ready)
            {
                DemoStop("未加载谱面");
                if (shouldLog && Chart.Diagnostic != _idleDiag)
                {
                    _idleDiag = Chart.Diagnostic;
                    Logger.Log("idle: " + _idleDiag);
                }
                return;
            }
            _idleDiag = null;

            bool newChartLoaded = false;
            if (Chart.Generation != _chartKey)
            {
                _chartKey = Chart.Generation;
                Chart.ResetRenderClock();
                newChartLoaded = true;
            }

            Chart.AdvanceRenderClock(frozen);
            Chart.SampleBeatTempo(Chart.RenderTime());

            if (Chart.RunRestarted())
            {
                Chart.RestoreNotes();
                Chart.ResetRenderClock();
                _planFingerprint = "";
            }
            if (Chart.RunEnded())
            {
                Chart.ClearNotes();
            }

            if (shouldLog)
            {
                float scale = RefScale();
                bool frame = Chart.LevelStanding();
                Logger.Log("frame: " + FrameRateText() + " | " + Chart.FrameDiag(Cfg.NoteSpeedPxPerSec * scale, Screen.height, frozen, frame, NotesVisible(frame)));
            }

            string fp = string.Format(CultureInfo.InvariantCulture,
                "{0}|{1}|{2}|{3}|{4}|{5:F0}|{6:F0}|{7:F0}|{8:F0}|{9:F0}|{10:F1}|{11:F1}|{12:F1}|{13:F1}|{14}|{15}|{16}|{17}|{18}|{19}|{20}|{21}|{22}|{23}|{24}|{25}|{26}",
                Chart.Generation,
                Cfg.KeyMode,
                Cfg.AutoMinOverloads,
                Cfg.FingeringMode,
                Cfg.DownshiftLowKey ? 1 : 0,
                Cfg.SingleTapMaxBpm,
                Cfg.SingleHandChordMaxBpm,
                Cfg.TwoKeyAltMaxBpm,
                Cfg.FourKeyRollMaxBpm,
                Cfg.SixKeyRollMaxBpm,
                Cfg.RollWindowMs,
                Cfg.MaxHardResistBpm,
                Cfg.ResetMs,
                Cfg.MergeRollMs,
                Cfg.OuterRoll ? 1 : 0,
                Cfg.HandSplitFollowTempo ? 1 : 0,
                Cfg.HoldSupport ? 1 : 0,
                Cfg.DominantRight ? 1 : 0,
                Cfg.BeatPriority ? 1 : 0,
                Cfg.FingeringPreset,
                Cfg.TripletStyle,
                Cfg.GallopStyle,
                Cfg.BeatsPerBar, Cfg.RhythmPairMode,
                Cfg.PlannerRevision, Cfg.PlannerRevision>=342 && Cfg.RhythmPairMode!=0 && NormalPairSpeed(), Cfg.SweepDirection);

            if (fp != _planFingerprint)
            {
                _planFingerprint = fp;
                ReplanChart(newChartLoaded);
            }
            DemoTick();
        }

        private static void ReplanChart(bool toastOnAutoUpgrade)
        {
            ResetFlash();
            RestoreChartTimes();
            ClearVisualHits();

            _analysis = ChartAnalyzer.Analyze(
                Chart.Notes,
                Cfg.TwoKeyAltMaxBpm,
                Cfg.FourKeyRollMaxBpm,
                Cfg.SixKeyRollMaxBpm,
                Cfg.MergeRollMs,
                Cfg.AutoMinOverloads,
                Cfg.HoldSupport);

            _activeLanes = ResolveActiveLanes();

            int merged, deconflicted, holdTailsFixed;
            _addedPairs=0;
            _sharedVerticalMotion=false;
            if(Cfg.FingeringMode==(int)FingeringMethod.AdofaiNative){
                var notes=Chart.Notes;
                int v=Cfg.PlannerRevision;
                _lastPlanSummary=History.Plan(v,notes,_activeLanes,Cfg,_chartTimes,PairWindow,v>=342 && NormalPairSpeed(),
                    out merged,out deconflicted,out holdTailsFixed,out _addedPairs);
                // Keep simultaneities level even when the floating-lane effect is on.
                _sharedVerticalMotion=v>=361 && merged>0;
                if(_lastPlanSummary==null)_lastPlanSummary="";
                _lastPlanSummary=RevisionName(v)+"  "+_lastPlanSummary.Substring(_lastPlanSummary.IndexOf(' ')+1);
            }else{
            merged=DoublePressMerge.Apply(Chart.Notes,Cfg.MergeRollMs,Cfg.HoldSupport,_activeLanes,false,Cfg.BeatPriority);
            FingeringMethod method = (FingeringMethod)Mathf.Clamp(Cfg.FingeringMode, 0, 3);
            switch(method)
            {
                case FingeringMethod.TimeReset:
                {
                    TimeResetPlanner.Result tr = TimeResetPlanner.Assign(
                        Chart.Notes,
                        Cfg.ResetMs,
                        _activeLanes,
                        Cfg.DownshiftLowKey,
                        Cfg.SingleHandChordMaxBpm,
                        Cfg.TwoKeyAltMaxBpm,
                        Cfg.FourKeyRollMaxBpm,
                        Cfg.SixKeyRollMaxBpm,
                        Cfg.OuterRoll,
                        Cfg.HoldSupport,
                        Cfg);
                    _lastPlanSummary = tr.Summary;
                    break;
                }
                case FingeringMethod.HandSplit:
                {
                    ApplyHandSplit(_activeLanes);
                    break;
                }
                default:
                {
                    AdoFallingPlanner.Result ar = AdoFallingPlanner.Assign(Chart.Notes, Cfg.RollWindowMs, _activeLanes);
                    _lastPlanSummary = string.Format("AdoFalling {0}K: rolls={1}, taps={2}, window={3:F0}ms",
                        _activeLanes, ar.Rolls, ar.Taps, ar.WindowMs);
                    break;
                }
            }

            deconflicted = DoublePressMerge.EnforceConstraints(Chart.Notes, _activeLanes, Cfg.HoldSupport, out holdTailsFixed);
            }
            if(_addedPairs>0) _lastPlanSummary += " | timedPairs="+_addedPairs;
            if (Cfg.DebugLog) AuditIndexStreams();

            Logger.Log(string.Format("v2 plan [{0}K]: {1} | {2} | merged={3}, deconflicted={4}, holdTails={5}",
                _activeLanes,
                _analysis.ReasonEn,
                _lastPlanSummary,
                merged,
                deconflicted,
                holdTailsFixed));

            if (toastOnAutoUpgrade && Cfg.KeyMode == (int)KeyCountMode.Auto && _activeLanes > 4)
            {
                ShowToast((L10n.Code == "zh") ? _analysis.ReasonZh : _analysis.ReasonEn, 3.0f);
            }
        }

        private static void ApplyHandSplit(int laneCount)
        {
            IList<Note> notes = Chart.Notes;
            int handKeys = KeyLayout.HandKeysOf(laneCount);
            List<double> times = new List<double>(notes.Count);
            List<double> localBpms = new List<double>(notes.Count);
            List<int> holdHead = new List<int>(notes.Count);
            List<int> noteMap = new List<int>(notes.Count);

            for (int i = 0; i < notes.Count; i++)
            {
                times.Add(notes[i].HitTime);
                localBpms.Add(notes[i].LocalBpm);
                holdHead.Add(-1);
                noteMap.Add(i);

                if (Cfg.HoldSupport && notes[i].HoldSeconds > 0.0)
                {
                    int headIdx = times.Count - 1;
                    times.Add(notes[i].HitTime + notes[i].HoldSeconds);
                    localBpms.Add(notes[i].LocalBpm);
                    holdHead.Add(headIdx);
                    noteMap.Add(i);
                }
            }

            double levelBpm = Chart.LevelBpm();
            HandPlan plan = HandPlanner.Assign(
                times,
                localBpms,
                levelBpm,
                Cfg.MaxHardResistBpm,
                handKeys,
                Cfg.DownshiftLowKey,
                Cfg.TwoKeyAltMaxBpm,
                Cfg.FourKeyRollMaxBpm,
                Cfg.SixKeyRollMaxBpm,
                Cfg.OuterRoll,
                Cfg.HandSplitFollowTempo,
                Cfg.HoldSupport ? holdHead.ToArray() : null);

            for (int j = 0; j < noteMap.Count && j < plan.Lanes.Length; j++)
            {
                if (holdHead[j] < 0)
                {
                    int noteIdx = noteMap[j];
                    if (noteIdx < notes.Count)
                    {
                        Note value = notes[noteIdx];
                        value.Lane = plan.Lanes[j];
                        notes[noteIdx] = value;
                    }
                }
            }
            _lastPlanSummary = plan.Summary;
        }

        private static void RestoreChartTimes()
        {
            IList<Note> notes = Chart.Notes;
            if (Chart.Generation != _chartTimesGeneration || _chartTimes == null || _chartTimes.Length != notes.Count)
            {
                _chartTimesGeneration = Chart.Generation;
                _chartTimes = new double[notes.Count];
                for (int i = 0; i < notes.Count; i++)
                {
                    _chartTimes[i] = notes[i].HitTime;
                }
                return;
            }
            for (int j = 0; j < notes.Count; j++)
            {
                if (notes[j].HitTime != _chartTimes[j] || notes[j].RollSpacingSec!=0 || notes[j].PulseAccent || notes[j].LateAccent)
                {
                    Note value = notes[j];
                    value.HitTime = _chartTimes[j];
                    value.RollSpacingSec=0;
                    value.PulseAccent=false;
                    value.LateAccent=false;
                    notes[j] = value;
                }
            }
        }

        private static void MeasureFrameRate()
        {
            _fpsFrames++;
            _fpsElapsed += Time.unscaledDeltaTime;
            if (!(_fpsElapsed < 0.5f) && _fpsFrames > 0)
            {
                _fps = (float)_fpsFrames / _fpsElapsed;
                _frameMs = _fpsElapsed * 1000f / (float)_fpsFrames;
                _fpsFrames = 0;
                _fpsElapsed = 0f;
            }
        }

        private static string FrameRateText()
        {
            if (_fps < 0f) return "-";
            return string.Format("{0:F0} fps  {1:F1} ms", _fps, _frameMs);
        }

        private static Texture2D White()
        {
            if (_white == null)
            {
                _white = new Texture2D(1, 1, TextureFormat.RGBA32, mipChain: false);
                _white.SetPixel(0, 0, Color.white);
                _white.Apply();
                _white.hideFlags = HideFlags.HideAndDontSave;
            }
            return _white;
        }

        private static void Fill(Rect r, Color c)
        {
            if (!(c.a <= 0.002f) && !(r.width <= 0f) && !(r.height <= 0f))
            {
                Color prev = GUI.color;
                GUI.color = c;
                GUI.DrawTexture(r, White());
                GUI.color = prev;
            }
        }

        private static bool NotesVisible(bool frame)
        {
            return frame && Chart.TimelineLive() && (Chart.EditorPlaying() || Chart.SongRunning());
        }

        internal static void Draw()
        {
            if (Cfg == null || !Cfg.Enabled || _hidden) return;
            bool standing = Chart.LevelStanding();
            bool drawNotes = NotesVisible(standing);
            Chart.NotePlayState(drawNotes);
            if (!Chart.Ready || !standing || (Event.current != null && Event.current.type != EventType.Repaint))
            {
                return;
            }

            // The game hook and fallback OnGUI may run in one frame.
            // A second invert would restore the original scene.
            if(Cfg.InvertFallingNotes || Cfg.StageVisuals || Cfg.LaneKeyFlash){
                if(noteRepaint==Time.frameCount)return;
                noteRepaint=Time.frameCount;
            }
            stageActive=Cfg.StageVisuals && PrepareInk();
            if(Wash)PrepareBrush();
            PollLaneKeys(KeyLayout.NormalizeLaneCount(_activeLanes));
            _originalFont = GUI.skin.font;
            Matrix4x4 matrix = GUI.matrix;
            try
            {
                if (Cfg.BackgroundEnabled)
                {
                    Fill(new Rect(0f, 0f, Screen.width, Screen.height), Cfg.BackgroundColour);
                }
                float rot = Cfg.RotationDegrees + (Cfg.FunSpin ? _spinAngle : 0f);
                if (rot != 0f)
                {
                    GUIUtility.RotateAroundPivot(rot, Pivot());
                }
                double now = Chart.RenderTime() + (double)Cfg.TimeOffsetSeconds;
                if (drawNotes && Cfg.FrameBlendEnabled && !Cfg.InvertFallingNotes && !Chart.ClockFrozen)
                {
                    float offsetSec = FrameSeconds() * Mathf.Clamp(Cfg.FrameBlendOffset, 0.05f, 4f);
                    float mix = Mathf.Clamp01(Cfg.FrameBlendAlpha);
                    DrawOverlay(drawNotes, now - (double)offsetSec, mix, timeOnly: true);
                    DrawOverlay(drawNotes, now + (double)offsetSec, mix, timeOnly: true);
                }
                DrawOverlay(drawNotes, now, 1f, timeOnly: false);
                GUI.matrix = matrix;
                DrawHitPanel();
            }
            catch (Exception ex)
            {
                if (Time.unscaledTime >= _nextLogAt)
                {
                    _nextLogAt = Time.unscaledTime + 5f;
                    Logger.Log("draw failed: " + ex.Message);
                }
            }
            finally
            {
                GUI.matrix = matrix;
                GUI.skin.font = _originalFont;
            }
        }

        private static Vector2 Pivot()
        {
            float scale = RefScale();
            float y = (float)Screen.height * (1f - Mathf.Clamp01(Cfg.JudgeLineY));
            return new Vector2((float)Screen.width * 0.5f + Cfg.OffsetXPx * scale, y);
        }

        private static float RefScale()
        {
            return Mathf.Max(0.5f, (float)Screen.height / 1080f);
        }

        private static float FrameSeconds()
        {
            if (_frameMs > 0.05f)
            {
                return Mathf.Clamp(_frameMs * 0.001f, 0.001f, 0.1f);
            }
            return Mathf.Clamp(Time.unscaledDeltaTime, 0.001f, 0.1f);
        }

        private static float EffectiveLaneWidthPx(int lanes)
        {
            if (!Cfg.AutoScaleLaneWidth)
            {
                return Cfg.LaneWidthPx;
            }
            if (lanes == 6) return Cfg.LaneWidthPx * 0.82f;
            if (lanes >= 8) return Cfg.LaneWidthPx * 0.68f;
            return Cfg.LaneWidthPx;
        }

        private static void DrawOverlay(bool drawNotes, double now, float mix, bool timeOnly)
        {
            int lanes = KeyLayout.NormalizeLaneCount(_activeLanes);
            float refScale = RefScale();
            float screenW = Screen.width;
            float screenH = Screen.height;
            float laneW = EffectiveLaneWidthPx(lanes) * refScale;
            float laneGap = Cfg.LaneGapPx * refScale;
            float centerExtra = Mathf.Max(0f, Cfg.CenterGapExtraPx * refScale);
            float totalW = (float)lanes * laneW + (float)(lanes - 1) * laneGap + centerExtra;
            float cx = screenW * 0.5f + Cfg.OffsetXPx * refScale;
            float x0 = cx - totalW * 0.5f;
            float judgeY = screenH * (1f - Mathf.Clamp01(Cfg.JudgeLineY));
            float speed = Mathf.Max(1f, Cfg.NoteSpeedPxPerSec * refScale);
            float noteH = Mathf.Max(2f, Cfg.NoteHeightPx * refScale);
            float laneLen = ((Cfg.LaneLengthPx > 0f) ? (Cfg.LaneLengthPx * refScale) : judgeY);
            float laneTop = judgeY - laneLen;

            Field field = default(Field);
            field.Lanes = lanes;
            field.View = View.Make(Cfg.ThreeDLanes, judgeY, laneLen);
            field.X0 = x0;
            field.Width = laneW;
            field.Gap = laneGap;
            field.CenterExtra = centerExtra;
            field.Cx = cx;
            field.JudgeY = judgeY;
            field.Top = laneTop;
            field.NoteH = noteH;

            float edgePx = Mathf.Max(1f, Cfg.LaneEdgePx * refScale);
            float petalAngleStep = 360f / (float)lanes;

            if (!timeOnly && Cfg.ShowLanes)
            {
                if(stageActive && !Cfg.FunPetals)
                    StageTracks(field,edgePx,refScale);
                else if (Cfg.ThreeDLanes)
                {
                    DrawLanes3D(field, edgePx);
                }
                else
                {
                    for (int i = 0; i < lanes; i++)
                    {
                        Matrix4x4 matrix = GUI.matrix;
                        if (Cfg.FunPetals)
                        {
                            GUIUtility.RotateAroundPivot((float)i * petalAngleStep, PetalRoot(cx, judgeY));
                        }
                        float lx = LaneX(i, lanes, x0, laneW, laneGap, centerExtra, cx) + LaneWanderX(i);
                        float ly = laneTop + LaneWanderY(i);
                        Fill(new Rect(lx, ly, laneW, laneLen), Fade(LaneBodyColour(i, lanes), Cfg.LaneOpacity));
                        Color edgeCol = LaneEdgeColour(i, lanes);
                        Fill(new Rect(lx, ly, edgePx, laneLen), edgeCol);
                        Fill(new Rect(lx + laneW - edgePx, ly, edgePx, laneLen), edgeCol);
                        GUI.matrix = matrix;
                    }
                }

                // 绘制左右手正中央中线分隔线（非花瓣模式下生效；3D 模式使用透视细边线，不画粗柱）
                if (Cfg.ShowCenterDivider && !Cfg.FunPetals)
                {
                    int half = lanes / 2;
                    float midWx = 0.5f * (LaneWanderX(half - 1) + LaneWanderX(half));
                    float midWy = 0.5f * (LaneWanderY(half - 1) + LaneWanderY(half));
                    float divW = Mathf.Max(1f, 1.5f * refScale);
                    if (Cfg.ThreeDLanes)
                    {
                        DrawEdgeLine(cx + midWx, judgeY + midWy, cx + midWx, laneTop + midWy, divW, Cfg.CenterDividerColour);
                    }
                    else
                    {
                        Fill(new Rect(cx + midWx - divW * 0.5f, laneTop + midWy, divW, laneLen), Cfg.CenterDividerColour);
                    }
                }
            }

            if(!timeOnly)DrawKeyFlashes(field);
            if (drawNotes && Cfg.ShowBeatLines && Chart.Ready)
            {
                DrawBeatLines(field, refScale, screenW, x0, totalW, judgeY, laneTop, speed, noteH, now, mix);
            }

            if (!timeOnly && Cfg.ShowJudgeLine)
            {
                float lineW = screenW;
                float lineX = 0f;
                if (!Cfg.JudgeLineFullWidth)
                {
                    lineW = screenW * Mathf.Clamp(Cfg.JudgeLineWidthPercent, 1f, 100f) * 0.01f;
                    lineX = cx - lineW * 0.5f;
                }
                DrawPulseLine(lineX, judgeY, lineW, refScale);
            }

            if (!timeOnly && stageActive && !Cfg.FunPetals &&
                (Cfg.ShowJudgeBoxes || Cfg.ShowKeyLabels || Cfg.ShowHitEffects))
                StagePads(field,refScale);

            if (!timeOnly && (!stageActive || Cfg.FunPetals) && Cfg.ShowKeyLabels)
            {
                GUIStyle labelStyle = new GUIStyle(GUI.skin.label);
                float fontFactor = (lanes >= 8) ? 15f : ((lanes == 6) ? 16.5f : 18f);
                labelStyle.fontSize = Mathf.RoundToInt(fontFactor * refScale);
                labelStyle.alignment = TextAnchor.LowerCenter;
                labelStyle.normal.textColor = Cfg.LabelColour;

                for (int j = 0; j < lanes; j++)
                {
                    Matrix4x4 matrix2 = GUI.matrix;
                    if (Cfg.FunPetals)
                    {
                        GUIUtility.RotateAroundPivot((float)j * petalAngleStep, PetalRoot(cx, judgeY));
                    }
                    float lx = LaneX(j, lanes, x0, laneW, laneGap, centerExtra, cx) + LaneWanderX(j);
                    float ly = judgeY + 6f * refScale + LaneWanderY(j);
                    GUI.Label(new Rect(lx, ly, laneW, 26f * refScale), KeyLayout.KeyLabel(j, lanes, Cfg), labelStyle);
                    GUI.matrix = matrix2;
                }
            }

            if (!timeOnly && (!stageActive || Cfg.FunPetals) && Cfg.ShowJudgeBoxes)
            {
                float boxPx = Mathf.Max(2f, 2f * refScale);
                Color boxCol = Cfg.JudgeBoxColour;
                for (int k = 0; k < lanes; k++)
                {
                    Matrix4x4 matrix3 = GUI.matrix;
                    if (Cfg.FunPetals)
                    {
                        GUIUtility.RotateAroundPivot((float)k * petalAngleStep, PetalRoot(cx, judgeY));
                    }
                    float bx = LaneX(k, lanes, x0, laneW, laneGap, centerExtra, cx) + LaneWanderX(k);
                    float by = judgeY - noteH * 0.5f + LaneWanderY(k);
                    Fill(new Rect(bx, by, laneW, boxPx), boxCol);
                    Fill(new Rect(bx, by + noteH - boxPx, laneW, boxPx), boxCol);
                    Fill(new Rect(bx, by, boxPx, noteH), boxCol);
                    Fill(new Rect(bx + laneW - boxPx, by, boxPx, noteH), boxCol);
                    GUI.matrix = matrix3;
                }
            }

            if (!timeOnly && Cfg.ShowFps)
            {
                GUIStyle fpsStyle = new GUIStyle(GUI.skin.label);
                fpsStyle.fontSize = Mathf.RoundToInt(16f * refScale);
                fpsStyle.alignment = TextAnchor.UpperCenter;
                fpsStyle.normal.textColor = Cfg.FpsColour;
                float fy = judgeY + (Cfg.ShowKeyLabels ? (stageActive?44f:34f) : 6f) * refScale;
                GUI.Label(new Rect(0f, fy, screenW, 22f * refScale), FrameRateText() + "  [" + lanes + "K]", fpsStyle);
            }

            if (!timeOnly && Time.unscaledTime < _toastUntil && !string.IsNullOrEmpty(_toastText))
            {
                float fade = Mathf.Clamp01((_toastUntil - Time.unscaledTime) / 0.6f);
                GUIStyle toastStyle = new GUIStyle(GUI.skin.label);
                toastStyle.fontSize = Mathf.RoundToInt(18f * refScale);
                toastStyle.alignment = TextAnchor.UpperCenter;
                toastStyle.normal.textColor = new Color(1f, 0.92f, 0.45f, fade);
                float ty = judgeY + (Cfg.ShowKeyLabels ? (stageActive?66f:56f) : 28f) * refScale;
                GUI.Label(new Rect(0f, ty, screenW, 28f * refScale), _toastText, toastStyle);
            }

            if (!drawNotes || !Chart.Ready || Chart.Count == 0)
            {
                return;
            }

            int count = Chart.Count;
            IList<Note> notes = Chart.Notes;
            int passes = Cfg.FunPetals ? lanes : 1;

            for (int p = 0; p < passes; p++)
            {
                Matrix4x4 matrix4 = GUI.matrix;
                if (Cfg.FunPetals)
                {
                    GUIUtility.RotateAroundPivot((float)p * petalAngleStep, PetalRoot(cx, judgeY));
                }
                for (int m = 0; m < count; m++)
                {
                    Note note = notes[m];
                    int noteLane = Mathf.Clamp(note.Lane, 0, lanes - 1);
                    if ((Cfg.FunPetals && noteLane != p) || !Chart.ShouldDraw(m))
                    {
                        continue;
                    }
                    float bottomLine = judgeY + noteH * 0.5f;
                    float fallDist = (float)((note.HitTime - now) * (double)speed);
                    float pScale = field.View.Scale(fallDist);
                    float rise = field.View.Rise(fallDist);
                    float screenY = judgeY - rise;
                    float topY = screenY - noteH * 0.5f;
                    double elapsed = now - note.HitTime;
                    bool isHold = Cfg.HoldSupport && note.HoldSeconds > 0.0;
                    double holdSec = isHold ? note.HoldSeconds : 0.0;

                    if (elapsed < 0.0)
                    {
                        if (Cfg.ThreeDLanes)
                        {
                            if (noteH * pScale < 1.5f) continue;
                        }
                        else if (topY < laneTop || topY > bottomLine + noteH * 2f)
                        {
                            continue;
                        }
                    }

                    float lx = LaneX(noteLane, lanes, x0, laneW, laneGap, centerExtra, cx);
                    Color bodyCol = Fade(NoteBodyColour(noteLane, lanes), mix);
                    Color edgeCol = Fade(NoteEdgeColour(noteLane, lanes), mix);
                    if(Wash){bodyCol=Paper(bodyCol.a);edgeCol=Soot(edgeCol.a);}

                    if (Cfg.ShowNotes)
                    {
                        if (isHold)
                        {
                            DrawHoldBar(field, noteLane, fallDist + noteH * 0.5f, fallDist + noteH * 0.5f + (float)(holdSec * (double)speed), note.Beats + note.HoldBeats, mix);
                        }
                        if (Cfg.SmoothFalling && !Cfg.InvertFallingNotes && !Chart.ClockFrozen)
                        {
                            DrawTrail(field, bodyCol, fallDist, speed, noteLane);
                        }
                    }

                    if (elapsed < 0.0)
                    {
                        if (Cfg.ShowNotes)
                        {
                            float plateH = note.RollSpacingSec>0 ? Mathf.Min(noteH, Mathf.Max(4f*refScale, .82f*speed*note.RollSpacingSec)) : noteH;
                            FillNotePlate(field, noteLane, fallDist - plateH * 0.5f, fallDist + plateH * 0.5f, laneW - 4f, float.NegativeInfinity, bodyCol, edgeCol, refScale, bordered: true, PlateBands(field, fallDist - plateH * 0.5f, fallDist + plateH * 0.5f));
                        }
                        continue;
                    }

                    // The new skin is driven by AddHit, not by crossing a timestamp.
                    if(stageActive && !Cfg.FunPetals && !isHold)continue;
                    double postRelease = elapsed - holdSec;
                    if (!Cfg.ShowHitEffects || postRelease > ChartReader.StrikePopSeconds)
                    {
                        continue;
                    }

                    double duration=ChartReader.StrikePopSeconds;
                    if(!isHold && Cfg.FingeringMode==3 && Cfg.PlannerRevision>=361){
                        duration=PrecisePlan.PopDuration(notes,m,duration);
                        if(postRelease>=duration)continue;
                    }
                    float popScale;
                    float popAlpha;
                    if (postRelease < 0.0)
                    {
                        float t = (float)(elapsed / 0.075);
                        popScale = 1f + 0.1f * Mathf.Clamp01(t);
                        popAlpha = 1f;
                    }
                    else if (isHold)
                    {
                        float t = (float)(postRelease / duration);
                        popScale = 1.1f - 0.28f * t;
                        popAlpha = 1f - t * t;
                    }
                    else
                    {
                        float t = (float)(postRelease / duration);
                        if (t < 0.25f)
                        {
                            popScale = 1f + 0.1f * (t / 0.25f);
                        }
                        else
                        {
                            float u = (t - 0.25f) / 0.75f;
                            popScale = 1.1f - 0.28f * u;
                        }
                        popAlpha = 1f - t * t;
                    }

                    float popW = laneW * popScale;
                    float popH = noteH * popScale;
                    if(duration<.055)popH=Mathf.Min(popH,Mathf.Max(3f*refScale,(float)duration*speed*.5f));
                    FillNote(new Rect(lx + (laneW - popW) * 0.5f, bottomLine - popH, popW, popH), Fade(bodyCol, popAlpha), Fade(edgeCol, popAlpha), refScale);
                }
                if (Cfg.FunPetals)
                {
                    GUI.matrix = matrix4;
                }
            }
        }

        private static void DrawTrail(Field field, Color c, float fall, float speed, int lane)
        {
            int layers = Mathf.Clamp(Cfg.SmoothGhosts, 1, 24);
            float strength = Mathf.Clamp01(Cfg.SmoothStrength);
            float flatWidth = field.Width - 4f;
            if (strength <= 0.004f) return;

            float len = Mathf.Max(2f, Cfg.SmoothTrailMs) * 0.001f * speed;
            float step = len / (float)layers;
            for (int i = layers; i >= 1; i--)
            {
                float alpha = strength * (1f - ((float)i - 0.5f) / (float)layers);
                if (alpha <= 0.004f) continue;
                float center = fall + step * (float)i;
                float dNear = center - field.NoteH * 0.5f;
                float dFar = center + field.NoteH * 0.5f;
                if ((Cfg.ThreeDLanes || !(dFar > field.JudgeY - field.Top))
                    && (!Cfg.ThreeDLanes || !(field.NoteH * field.View.Scale(dNear) < 1.5f)))
                {
                    FillNotePlate(field, lane, dNear, dFar, flatWidth, 0f, Fade(c, alpha), c, 1f, bordered: false, 3);
                }
            }
        }

        private static void FillNote(Rect r, Color c, Color edge, float refScale)
        {
            Texture2D tex = Cfg.NoteImageEnabled ? NoteImage.Instance.Get(NoteImage.Note, Cfg.NoteImagePath) : null;
            if (tex != null)
            {
                if (Cfg.NoteImageKeepAspect)
                {
                    float aspect = (tex.height > 0) ? ((float)tex.width / (float)tex.height) : 1f;
                    float w = r.height * aspect;
                    float h = r.height;
                    if (w > r.width)
                    {
                        w = r.width;
                        h = (aspect > 0f) ? (r.width / aspect) : r.height;
                    }
                    r = new Rect(r.x + (r.width - w) * 0.5f, r.y + (r.height - h) * 0.5f, w, h);
                }
                DrawSprite(r, tex, c.a);
                return;
            }

            float border = Mathf.Max(1f, Cfg.NoteBorderPx * refScale);
            if (!Cfg.ShowNoteBorder || !(r.width > border * 2f) || !(r.height > border * 2f))
            {
                Fill(r, c);
                return;
            }
            Fill(r, edge);
            Fill(new Rect(r.x + border, r.y + border, r.width - 2f * border, r.height - 2f * border), c);
        }

        private static void DrawSprite(Rect r, Texture2D image, float alpha)
        {
            if (image != null && r.width > 0f && r.height > 0f && alpha > 0.002f)
            {
                Color prev = GUI.color;
                GUI.color = new Color(1f, 1f, 1f, Mathf.Clamp01(alpha));
                GUI.DrawTexture(r, image, ScaleMode.StretchToFill, alphaBlend: true);
                GUI.color = prev;
            }
        }

        private static void DrawSpriteSlice(Rect r, Texture2D image, Rect uv, float alpha)
        {
            if (image != null && r.width > 0f && r.height > 0f && alpha > 0.002f && uv.width > 0f && uv.height > 0f)
            {
                Rect texCoords = new Rect(uv.x, 1f - (uv.y + uv.height), uv.width, uv.height);
                Color prev = GUI.color;
                GUI.color = new Color(1f, 1f, 1f, Mathf.Clamp01(alpha));
                GUI.DrawTextureWithTexCoords(r, image, texCoords, alphaBlend: true);
                GUI.color = prev;
            }
        }

        private static float LaneX(int lane, int laneCount, float x0, float laneW, float laneGap, float centerExtra, float cx)
        {
            if (Cfg.FunPetals)
            {
                return cx - laneW * 0.5f;
            }
            int half = laneCount / 2;
            return x0 + (float)lane * (laneW + laneGap) + ((lane >= half) ? centerExtra : 0f);
        }

        private static Vector2 PetalRoot(float cx, float judgeY)
        {
            return new Vector2(cx, judgeY);
        }

        private static float LaneWanderX(int lane)
        {
            if (!Cfg.FunFly) return 0f;
            float y = Time.unscaledTime * Mathf.Max(0.01f, Cfg.FunFlySpeed);
            float x = (float)lane * 13.37f + 5.1f;
            return (Mathf.PerlinNoise(x, y) * 2f - 1f) * Cfg.FunFlyAmplitudePx * RefScale();
        }

        private static float LaneWanderY(int lane)
        {
            if (!Cfg.FunFly) return 0f;
            float y = Time.unscaledTime * Mathf.Max(0.01f, Cfg.FunFlySpeed);
            float x = (_sharedVerticalMotion ? 0f : (float)lane) * 27.11f + 91.7f;
            return (Mathf.PerlinNoise(x, y) * 2f - 1f) * Cfg.FunFlyAmplitudePx * 0.6f * RefScale();
        }

        private static int PlateBands(Field field, float dNear, float dFar)
        {
            float rise = field.View.Rise(dFar) - field.View.Rise(dNear);
            return Mathf.Clamp(Mathf.CeilToInt(rise / 2f), 2, 24);
        }

        private static void FillNotePlate(
            Field field,
            int lane,
            float dNear,
            float dFar,
            float flatWidth,
            float cut,
            Color c,
            Color edge,
            float refScale,
            bool bordered,
            int bands)
        {
            if (dFar <= dNear) return;
            bool inverse=bordered && Cfg.InvertFallingNotes;
            Texture2D tex = !inverse && Cfg.NoteImageEnabled ? NoteImage.Instance.Get(NoteImage.Note, Cfg.NoteImagePath) : null;
            float uPad = 0f;
            float uFrac = 1f;
            if (tex != null && Cfg.NoteImageKeepAspect)
            {
                float aspect = (tex.height > 0) ? ((float)tex.width / (float)tex.height) : 1f;
                float span = dFar - dNear;
                float w = span * aspect;
                float h = span;
                if (w > flatWidth)
                {
                    w = flatWidth;
                    h = (aspect > 0f) ? (flatWidth / aspect) : span;
                }
                uFrac = (flatWidth > 0f) ? (w / flatWidth) : 1f;
                uPad = (1f - uFrac) * 0.5f;
                float trim = (span - h) * 0.5f;
                dFar -= trim;
                dNear += trim;
                if (dFar <= dNear) return;
            }

            float origNear = dNear;
            float origSpan = dFar - dNear;
            if (cut > dNear) dNear = cut;
            if (dFar <= dNear) return;

            bands = field.View.Flat ? 1 : Mathf.Clamp(bands, 2, 24);
            float border = Mathf.Max(1f, Cfg.NoteBorderPx * refScale);
            float wx = LaneWanderX(lane);
            float wy = LaneWanderY(lane);
            float curSpan = dFar - dNear;
            float topY = field.View.JudgeY - field.View.Rise(dFar) + wy;
            float botY = field.View.JudgeY - field.View.Rise(dNear) + wy;
            bool drawBorder = bordered && Cfg.ShowNoteBorder && flatWidth > border * 2f && botY - topY > border * 2f;
            // Preserve the inverse centre and custom alpha. A narrow hand-
            // coloured rim remains legible against a neutral or busy background.
            if(stageActive && drawBorder && tex==null){
                Color rim=Wash?(inverse?Paper(1):Soot(1)):HandTint(lane,field.Lanes);
                rim.a=edge.a;
                edge=Color.Lerp(edge,rim,inverse?.78f:.24f);
            }
            if(inverse){
                float opacity=Mathf.Clamp01(Cfg.InvertedNoteOpacity)*Mathf.Clamp01(c.a);
                if(opacity<=0f)return;
                inverse=InvertPlate(field,lane,dNear,dFar,flatWidth,opacity);
                if(inverse && !drawBorder)return;
                if(inverse)edge.a*=opacity;
            }

            for (int i = 0; i < bands; i++)
            {
                float b0 = dNear + curSpan * (float)i / (float)bands;
                float b1 = dNear + curSpan * (float)(i + 1) / (float)bands;
                float y0 = field.View.JudgeY - field.View.Rise(b1) + wy;
                float y1 = field.View.JudgeY - field.View.Rise(b0) + wy;
                float bh = y1 - y0;
                if (bh <= 0f) continue;

                float pScale = field.View.Scale((b0 + b1) * 0.5f);
                float bw = Mathf.Max(1f, flatWidth * pScale);
                float bcx = field.Centre(lane, pScale) + wx;
                Rect r = new Rect(bcx - bw * 0.5f, y0, bw, bh);

                if (tex != null)
                {
                    float uv0 = 1f - (b1 - origNear) / origSpan;
                    float uv1 = 1f - (b0 - origNear) / origSpan;
                    Rect sr = new Rect(bcx - bw * 0.5f + bw * uPad, r.y, bw * uFrac, r.height);
                    DrawSpriteSlice(sr, tex, new Rect(0f, uv0, 1f, uv1 - uv0), c.a);
                    continue;
                }

                if (!drawBorder)
                {
                    Fill(r, c);
                    continue;
                }
                if(!inverse)Fill(r, edge);
                float iy0 = Mathf.Max(r.y, topY + border);
                float iy1 = Mathf.Min(r.y + r.height, botY - border);
                float ih = iy1 - iy0;
                float iw = r.width - 2f * border;
                if(inverse){
                    // Paint only the frame. A filled edge rectangle would
                    // cover the scene sampled by the inverse blend.
                    if(ih<=0f || iw<=0f){Fill(r,edge);continue;}
                    if(iy0>r.y)Fill(new Rect(r.x,r.y,r.width,iy0-r.y),edge);
                    if(iy1<r.yMax)Fill(new Rect(r.x,iy1,r.width,r.yMax-iy1),edge);
                    Fill(new Rect(r.x,iy0,border,ih),edge);
                    Fill(new Rect(r.xMax-border,iy0,border,ih),edge);
                }
                else if (ih > 0f && iw > 0f)
                {
                    Fill(new Rect(r.x + border, iy0, iw, ih), c);
                }
            }
        }

        private static void DrawEdgeLine(float x0, float y0, float x1, float y1, float thickness, Color colour)
        {
            float dx = x1 - x0;
            float dy = y1 - y0;
            float len = Mathf.Sqrt(dx * dx + dy * dy);
            if (len > 0.01f && thickness > 0f)
            {
                Matrix4x4 prev = GUI.matrix;
                GUIUtility.RotateAroundPivot(Mathf.Atan2(dy, dx) * 57.29578f, new Vector2(x0, y0));
                Fill(new Rect(x0, y0 - thickness * 0.5f, len, thickness), colour);
                GUI.matrix = prev;
            }
        }

        private static void DrawLanes3D(Field field, float edgePx)
        {
            float totalH = field.JudgeY - field.Top;
            float bandH = totalH / 96f;
            if (bandH <= 0f) return;

            int lanes = field.Lanes;
            float petalAngleStep = 360f / (float)lanes;

            for (int i = 0; i < lanes; i++)
            {
                Matrix4x4 matrix = GUI.matrix;
                if (Cfg.FunPetals)
                {
                    GUIUtility.RotateAroundPivot((float)i * petalAngleStep, PetalRoot(field.Cx, field.JudgeY));
                }
                float wx = LaneWanderX(i);
                float wy = LaneWanderY(i);
                Color edgeCol = LaneEdgeColour(i, lanes);
                Color bodyCol = Fade(LaneBodyColour(i, lanes), Cfg.LaneOpacity);
                float vx = field.Cx + wx;
                float jy = field.JudgeY + wy;

                for (int j = 0; j < 96; j++)
                {
                    float r0 = bandH * (float)j;
                    float r1 = bandH * (float)(j + 1);
                    float p = 1f - r1 / totalH;
                    float bw = field.Width * p;
                    if (bw >= 0.4f)
                    {
                        float bcx = field.Centre(i, p) + wx;
                        Fill(new Rect(bcx - bw * 0.5f, jy - r1, bw, r1 - r0), bodyCol);
                    }
                }
                float halfW = field.Width * 0.5f;
                float baseCx = field.Centre(i, 1f) + wx;
                float vy = field.Top + wy;
                DrawEdgeLine(baseCx - halfW, jy, vx, vy, edgePx, edgeCol);
                DrawEdgeLine(baseCx + halfW, jy, vx, vy, edgePx, edgeCol);
                GUI.matrix = matrix;
            }
        }

        private static void DrawHoldBar(Field field, int lane, float headTop, float tailTop, double holdBeats, float mix)
        {
            float span = tailTop - headTop;
            float clipNear = (headTop < 0f) ? 0f : headTop;
            if (span <= 0f || clipNear >= tailTop) return;

            Texture2D tex = Cfg.HoldImageEnabled ? NoteImage.Instance.Get(NoteImage.Hold, Cfg.HoldImagePath) : null;
            Color bodyCol = Fade(HoldBodyColour(lane, field.Lanes), mix);
            if(Wash)bodyCol=Paper(bodyCol.a);
            if (tex == null && bodyCol.a <= 0.002f) return;

            float widthFrac = Mathf.Clamp(Cfg.HoldWidthFraction, 0.05f, 1f);
            float wx = LaneWanderX(lane);
            float wy = LaneWanderY(lane);
            int tiles = 1;
            if (tex != null && Cfg.HoldImageRepeatBeats > 0.01f && holdBeats > 0.0)
            {
                tiles = Mathf.Clamp(Mathf.RoundToInt((float)(holdBeats / (double)Cfg.HoldImageRepeatBeats)), 1, 64);
            }
            float tileSpan = span / (float)tiles;

            for (int t = tiles - 1; t >= 0; t--)
            {
                float t0 = headTop + tileSpan * (float)t;
                float t1 = t0 + tileSpan;
                float c0 = (t0 < clipNear) ? clipNear : t0;
                float c1 = (t1 > tailTop) ? tailTop : t1;
                if (c1 <= c0) continue;

                int subBands = 1;
                if (!field.View.Flat)
                {
                    float riseSpan = field.View.Rise(c1) - field.View.Rise(c0);
                    subBands = Mathf.Clamp(Mathf.CeilToInt(riseSpan / 6f), 2, 48);
                }
                for (int s = subBands - 1; s >= 0; s--)
                {
                    float b0 = c0 + (c1 - c0) * (float)s / (float)subBands;
                    float b1 = c0 + (c1 - c0) * (float)(s + 1) / (float)subBands;
                    float r0 = field.View.Rise(b0);
                    float r1 = field.View.Rise(b1);
                    float bh = r1 - r0;
                    if (bh <= 0f) continue;

                    float pScale = field.View.Scale((b0 + b1) * 0.5f);
                    float bw = Mathf.Max(1f, (field.Width - 4f) * widthFrac * pScale);
                    float bcx = field.Centre(lane, pScale) + wx;
                    Rect rect = new Rect(bcx - bw * 0.5f, field.View.JudgeY - r1 + wy, bw, bh);
                    if (tex != null)
                    {
                        float uv0 = 1f - (b1 - t0) / tileSpan;
                        float uv1 = 1f - (b0 - t0) / tileSpan;
                        DrawSpriteSlice(rect, tex, new Rect(0f, uv0, 1f, uv1 - uv0), mix);
                    }
                    else
                    {
                        Fill(rect, bodyCol);
                    }
                }
            }
        }

        private static Color LaneBodyColour(int lane, int laneCount)
        {
            if (!Cfg.LaneSeparate) return Cfg.LaneColour;
            return AtSlot(Cfg.LaneColours, lane, laneCount);
        }

        private static Color LaneEdgeColour(int lane, int laneCount)
        {
            if (!Cfg.LaneEdgeSeparate) return Cfg.LaneEdgeColour;
            return AtSlot(Cfg.LaneEdgeColours, lane, laneCount);
        }

        private static Color NoteBodyColour(int lane, int laneCount)
        {
            if (!Cfg.NoteSeparate) return Cfg.NoteColour;
            return AtSlot(Cfg.NoteColours, lane, laneCount);
        }

        private static Color NoteEdgeColour(int lane, int laneCount)
        {
            if (!Cfg.NoteEdgeSeparate) return Cfg.NoteEdgeColour;
            return AtSlot(Cfg.NoteEdgeColours, lane, laneCount);
        }

        private static Color HoldBodyColour(int lane, int laneCount)
        {
            if (!Cfg.HoldSeparate) return Cfg.HoldColour;
            return AtSlot(Cfg.HoldColours, lane, laneCount);
        }

        private static Color AtSlot(Color[] colours, int lane, int laneCount)
        {
            if (colours == null || colours.Length == 0) return Color.white;
            int idx = Settings.ColorSlotIndex(lane, laneCount);
            return colours[(idx % colours.Length + colours.Length) % colours.Length];
        }

        private static Color Fade(Color c, float factor)
        {
            return new Color(c.r, c.g, c.b, c.a * factor);
        }

        private static void DrawBeatLines(
            Field field,
            float refScale,
            float screenW,
            float x0,
            float total,
            float judgeY,
            float laneTop,
            float speed,
            float noteH,
            double now,
            float mix)
        {
            IList<BeatLine> beatLines = Chart.BeatLines;
            if (beatLines.Count == 0 || mix <= 0.002f) return;

            int beatsPerBar = Mathf.Clamp(Cfg.BeatsPerBar, 2, 16);
            int phase = Mathf.RoundToInt(Cfg.BeatPhaseBeats);
            float bottom = judgeY + noteH * 0.5f;
            double maxTime = Cfg.ThreeDLanes
                ? (now + (double)(field.View.Horizon / speed))
                : (now + (double)((bottom - laneTop) / speed));
            float baseX = Cfg.BeatLineFullWidth ? 0f : x0;
            float baseW = Cfg.BeatLineFullWidth ? screenW : total;
            float cx = screenW * 0.5f + Cfg.OffsetXPx * refScale;
            float prevY = float.NaN;

            for (int i = FirstLineAtOrAfter(beatLines, now); i < beatLines.Count; i++)
            {
                BeatLine bl = beatLines[i];
                if (bl.Time > maxTime) break;

                int shifted = bl.Beat + phase;
                bool isBar = (shifted % beatsPerBar + beatsPerBar) % beatsPerBar == 0;
                float h = Mathf.Max(1f, (isBar ? Cfg.BarLineThicknessPx : Cfg.BeatLineThicknessPx) * refScale);
                Color col = isBar ? Cfg.BarLineColour : Cfg.BeatLineColour;
                if(Wash)col=Paper(col.a);
                float a = Mathf.Clamp01(col.a * Cfg.BeatLineAlpha * (isBar ? 1.8f : 1f)) * mix;
                float d = (float)((bl.Time - now) * (double)speed);
                float y = judgeY - field.View.Rise(d);
                if (y < laneTop) break;

                float x = baseX;
                float w = baseW;
                float pScale = field.View.Scale(d);
                if (!Cfg.BeatLineFullWidth && pScale != 1f)
                {
                    x = cx + (x0 - cx) * pScale;
                    w = total * pScale;
                }
                if (Cfg.ThreeDLanes)
                {
                    if (!float.IsNaN(prevY) && prevY - y < 2f) break;
                    prevY = y;
                }
                if(stageActive){
                    float near=Mathf.Clamp01(y/Mathf.Max(1,judgeY));
                    a*=Mathf.Lerp(.28f,.9f,near);
                    if(y< -h)break;
                }
                Fill(new Rect(x, y, w, h), new Color(col.r, col.g, col.b, a));
            }
        }

        private static int FirstLineAtOrAfter(IList<BeatLine> lines, double time)
        {
            int low = 0;
            int high = lines.Count;
            while (low < high)
            {
                int mid = (low + high) / 2;
                if (lines[mid].Time < time) low = mid + 1;
                else high = mid;
            }
            return low;
        }

        internal static void Log(string message)
        {
            if (Logger != null)
            {
                Logger.Log(message);
            }
        }
    }
}


