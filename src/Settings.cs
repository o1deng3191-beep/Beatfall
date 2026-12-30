using System;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityModManagerNet;

namespace LaneReaderV2
{
    /// <summary>
    /// LaneReader v2 配置类，向后兼容 v1 Settings.json 并自动将 4 轨配色平滑扩展至 8 槽位。
    /// </summary>
    [Serializable]
    public class Settings
    {
        public bool Enabled = true;
        public int ToggleKey = 289; // F8
        public int ConfigVersion = 19;

        // ---- v2.2 冰与火正统指法与多轨（4K/6K/8K）核心配置 ----
        /// <summary>
        /// 0 = 自动 (Auto 4K/6K/8K), 1 = 固定 4K, 2 = 固定 6K, 3 = 固定 8K
        /// </summary>
        public int KeyMode = 0;

        /// <summary>
        /// 游戏内一键切换轨数模式的快捷键（默认 F9 = 290，0 = 关闭快捷键）。
        /// </summary>
        public int CycleKeyModeHotkey = 290;

        /// <summary>
        /// 核心开关：即使处于 6K 或 8K 模式，当局部 BPM 未达到高指轮指需求时，自动降维使用 1指单点 / 2指左右交互 / 右手单手双押 / 4指轮指。
        /// </summary>
        public bool DownshiftLowKey = true;

        /// <summary>
        /// 1指单点上限（2指左右食指交互起始 BPM，默认 240 BPM）：低于它用右手食指 J 单点踩拍；高于它进入 J/F 左右交互。
        /// </summary>
        public float SingleTapMaxBpm = 240f;

        /// <summary>
        /// 单手双押上限 BPM（默认 380 BPM）：双押梯子组间速度低于它时全程用右手单手 J+K 双押；高于它时用 JK/DF 左右整手交替。
        /// </summary>
        public float SingleHandChordMaxBpm = 380f;

        /// <summary>
        /// 2指左右交互硬抗上限 BPM（默认 760 BPM，涵盖 640 BPM 直道）：单音速度低于它时严格用 J/F 左右食指交互；超过它才启动 4K 轮指。
        /// </summary>
        public float TwoKeyAltMaxBpm = 760f;

        /// <summary>
        /// 4指轮指上限 BPM（默认 1400 BPM）：低于它降维用核心 4 主指 (DFJK) 轮指；超过它才借用无名指。
        /// </summary>
        public float FourKeyRollMaxBpm = 1400f;

        /// <summary>
        /// 6指轮指上限 BPM（默认 2000 BPM）：低于它或短促小弯仅借无名指 (SDFJKL)；仅长串超限大瀑布才全开 8 指。
        /// </summary>
        public float SixKeyRollMaxBpm = 2000f;

        /// <summary>
        /// 自动判轨：触发升为 6K / 8K 的最少高密片段次数（防单点毛刺误判）。
        /// </summary>
        public int AutoMinOverloads = 3;

        /// <summary>
        /// 6K/8K 下自动按比例微缩单轨宽度，防止 8 轨总宽过宽撑满画面。
        /// </summary>
        public bool AutoScaleLaneWidth = true;

        /// <summary>
        /// 左右手交界处（正中央）的额外分隔间距 (px)。
        /// </summary>
        public float CenterGapExtraPx = 6f;

        /// <summary>
        /// 是否在左右手正中央绘制一条淡色中线分隔线（默认关闭，保持 3D 轨道纯净）。
        /// </summary>
        public bool ShowCenterDivider = false;

        /// <summary>
        /// 拆手序（HandSplit）是否跟随谱面变速（局部 BPM 自适应窗口）。
        /// </summary>
        public bool HandSplitFollowTempo = true;

        /// <summary>
        /// 自定义键位显示标签（以空格分隔），留空则使用默认标签。
        /// </summary>
        public string CustomLabels4K = "3 R O -";
        public string CustomLabels6K = "2 3 R O - =";
        public string CustomLabels8K = "1 2 3 R O - = Back";

        // ---- 原有显示与布局配置 ----
        public bool ShowLanes = true;
        public bool ShowJudgeLine = true;
        public bool ShowNotes = true;
        public bool ShowKeyLabels = true;
        public bool ShowJudgeBoxes = true;
        public bool ShowHitEffects = true;
        public bool StageVisuals = true;
        public bool InkWash = true;
        public bool LaneKeyFlash = true;
        public float LaneFlashAmount = .46f;
        public float LaneFlashMs = 106f;
        public float ImpactStrength = .88f;
        public float ScoreZoom = 1f;
        public bool SwapJudgeBackground = true;
        public bool InvertFallingNotes = false;
        public float InvertedNoteOpacity = 1f;
        public bool FlashJudgeOnHit = true;
        public float JudgePulseMs = 72f;
        public float HitPanelX = 0.875f;
        public float HitPanelY = 0.911f;
        public bool ShowHitCombo = true;
        public bool ShowHitAccuracy = true;
        public bool ShowNoteBorder = true;
        public float NoteBorderPx = 2f;

        public bool NoteImageEnabled;
        public string NoteImagePath = "note.png";
        public bool NoteImageKeepAspect = true;
        public bool HoldImageEnabled;
        public string HoldImagePath = "hold.png";
        public float HoldImageRepeatBeats = 1f;

        public float RotationDegrees;
        public bool BackgroundEnabled;
        public Color BackgroundColour = new Color(0f, 0f, 0f, 0.5f);

        public float NoteSpeedPxPerSec = 1200f;
        public float NoteHeightPx = 26f;
        public float LaneWidthPx = 110f;
        public float LaneGapPx = 8f;
        public float JudgeLineY = 0.18f;
        public bool JudgeLineFullWidth = true;
        public float JudgeLineWidthPercent = 100f;
        public float LaneLengthPx = 1620f;
        public float OffsetXPx;
        public float LaneOpacity = 0.06f;
        public float LaneEdgePx = 3f;
        public bool ShowFps;

        public bool ShowBeatLines = true;
        public int BeatsPerBar = 4;
        public float BeatPhaseBeats;
        public float BeatLineAlpha = 0.18f;
        public float BeatLineThicknessPx = 1f;
        public float BarLineThicknessPx = 3f;
        public bool BeatLineFullWidth = true;

        // ---- 8 槽位颜色数组（槽位 0..3 = 左小指..左食指，槽位 4..7 = 右食指..右小指） ----
        public Color LaneColour = new Color(1f, 1f, 1f, 1f);
        public bool LaneSeparate;
        public Color[] LaneColours = DefaultWhite8(1f);

        public Color LaneEdgeColour = new Color(1f, 1f, 1f, 0.28f);
        public bool LaneEdgeSeparate;
        public Color[] LaneEdgeColours = DefaultWhite8(0.28f);

        public Color NoteColour = new Color(0.4f, 0.7f, 1f, 1f);
        public bool NoteSeparate = true;
        public Color[] NoteColours = DefaultClassicNotes8(1f);

        public Color NoteEdgeColour = new Color(1f, 1f, 1f, 1f);
        public bool NoteEdgeSeparate;
        public Color[] NoteEdgeColours = DefaultWhite8(1f);

        public Color JudgeLineColour = new Color(1f, 1f, 1f, 0.85f);
        public Color JudgeBoxColour = new Color(1f, 1f, 1f, 0.22f);
        public Color CenterDividerColour = new Color(1f, 1f, 1f, 0.35f);
        public Color BeatLineColour = new Color(1f, 1f, 1f, 1f);
        public Color BarLineColour = new Color(1f, 1f, 1f, 1f);
        public Color LabelColour = new Color(1f, 1f, 1f, 0.75f);
        public Color FpsColour = new Color(1f, 1f, 1f, 0.7f);

        public Color HoldColour = new Color(1f, 1f, 1f, 0.45f);
        public bool HoldSeparate;
        public Color[] HoldColours = DefaultClassicNotes8(0.45f);
        public float HoldWidthFraction = 0.35f;

        public int Theme;
        public bool ThreeDLanes;
        public float ThreeDStrength = 1f;

        public bool FunFly;
        public float FunFlyAmplitudePx = 260f;
        public float FunFlySpeed = 0.35f;
        public bool FunSpin;
        public float FunSpinSpeed = 30f;
        public bool FunPetals;

        public bool SmoothFalling;
        public int SmoothGhosts = 8;
        public float SmoothTrailMs = 40f;
        public float SmoothStrength = 0.45f;
        public bool FrameBlendEnabled;
        public float FrameBlendAlpha = 0.35f;
        public float FrameBlendOffset = 1f;

        public bool HoldSupport = true;
        public float TimeOffsetSeconds;

        public float RollWindowMs = 180f;
        /// <summary>
        /// 0=AdoFalling流式, 1=拆手序v2, 2=时间重置法v2, 3=冰与火正统指法(v2.5拍子优先)
        /// </summary>
        public int FingeringMode = 3;
        public float MaxHardResistBpm = 760f;
        public float ResetMs = 170f;
        public float MergeRollMs = 18f;
        public int PlannerRevision = 380;
        public int SweepDirection = 0; // 0: follow OuterRoll, 1: left to right, 2: right to left
        public int RhythmPairMode = 1;
        public bool OuterRoll = true;

        // ---- v2.5 拍子优先 · 惯用手 · 经典解法配置 ----
        /// <summary>
        /// 惯用手：true = 右手（默认，正拍/主双押/马蹄主拍/三连拍头优先右手），false = 左手（完全镜像）。
        /// </summary>
        public bool DominantRight = true;

        /// <summary>
        /// 拍子优先（重拍锚定）：以音乐节拍为最高优先级，小节强拍/整拍优先锚定惯用手，轮指分组自动对齐整拍线。
        /// </summary>
        public bool BeatPriority = true;

        /// <summary>
        /// 人性化解法风格预设：0 = 拍子优先·主手锚定(推荐), 1 = Jipper纯净对称, 2 = 强拍极简稳拍。
        /// </summary>
        public int FingeringPreset = 0;

        /// <summary>
        /// 三连音解法：0 = 拍头锚定(JK-F / 极速升3+3，推荐), 1 = 对称轮指(3+3), 2 = 双指交替硬抗。
        /// </summary>
        public int TripletStyle = 0;

        /// <summary>
        /// 马蹄/附点解法：0 = 惯用手稳拍+极短二连单手切(推荐), 1 = 纯左右交替。
        /// </summary>
        public int GallopStyle = 0;

        public string Language = "";
        public bool DebugLog = false;

        public KeyCode Key => (KeyCode)ToggleKey;
        public KeyCode ModeSwitchKey => (KeyCode)CycleKeyModeHotkey;

        public string GetCustomLabels(int laneCount)
        {
            if (laneCount == 6) return CustomLabels6K;
            if (laneCount == 8) return CustomLabels8K;
            return CustomLabels4K;
        }

        /// <summary>
        /// 将当前轨数（4/6/8）下的轨道号映射为 8 槽位颜色数组下标，确保左右手对称居中。
        /// </summary>
        public static int ColorSlotIndex(int lane, int laneCount)
        {
            int n = KeyLayout.NormalizeLaneCount(laneCount);
            int offset = (KeyLayout.MaxLanes - n) / 2;
            int idx = offset + lane;
            if (idx < 0) return 0;
            if (idx >= KeyLayout.MaxLanes) return KeyLayout.MaxLanes - 1;
            return idx;
        }

        private static Color[] DefaultWhite8(float alpha)
        {
            Color[] arr = new Color[8];
            for (int i = 0; i < 8; i++) arr[i] = new Color(1f, 1f, 1f, alpha);
            return arr;
        }

        public static Color[] DefaultClassicNotes8(float alpha)
        {
            // 左手 0..3 从外侧（小指/无名指）到内侧（中指/食指）：带 subtle 明度色相层次的冰蓝系
            // 右手 4..7 从内侧（食指/中指）到外侧（无名指/小指）：带 subtle 明度色相层次的烈焰橙金系
            return new Color[8]
            {
                new Color(0.24f, 0.50f, 0.96f, alpha), // 左小指 (A)
                new Color(0.30f, 0.60f, 0.98f, alpha), // 左无名 (S)
                new Color(0.40f, 0.70f, 1.00f, alpha), // 左中指 (D)
                new Color(0.48f, 0.78f, 1.00f, alpha), // 左食指 (F)
                new Color(1.00f, 0.68f, 0.28f, alpha), // 右食指 (J)
                new Color(1.00f, 0.60f, 0.22f, alpha), // 右中指 (K)
                new Color(0.98f, 0.48f, 0.20f, alpha), // 右无名 (L)
                new Color(0.94f, 0.36f, 0.22f, alpha)  // 右小指 (;)
            };
        }

        private static string PathFor(UnityModManager.ModEntry modEntry)
        {
            return Path.Combine(modEntry.Path, "Settings.json");
        }

        public static Settings Load(UnityModManager.ModEntry modEntry)
        {
            try
            {
                string path = PathFor(modEntry);
                if (!File.Exists(path))
                {
                    return new Settings();
                }
                string text = File.ReadAllText(path);
                bool hasVer = text.IndexOf("\"ConfigVersion\"", StringComparison.Ordinal) >= 0;
                Settings settings = JsonUtility.FromJson<Settings>(text);
                if (settings == null)
                {
                    return new Settings();
                }
                FillMissingKeys(settings, text);
                if (!hasVer || settings.ConfigVersion < 4)
                {
                    // 平滑升级至 v2.3 Jipper 主副指分工与 밖안(外轮) 默认配置（保留玩家视觉与流速偏好）
                    settings.ConfigVersion = 4;
                    settings.FingeringMode = 3;
                    settings.DownshiftLowKey = true;
                    settings.SingleTapMaxBpm = 240f;
                    settings.SingleHandChordMaxBpm = 380f;
                    settings.TwoKeyAltMaxBpm = 760f;
                    settings.FourKeyRollMaxBpm = 1400f;
                    settings.SixKeyRollMaxBpm = 2000f;
                    settings.OuterRoll = true;
                    if (settings.MergeRollMs >= 25f || settings.MergeRollMs < 5f) settings.MergeRollMs = 15f;
                    settings.ShowCenterDivider = false;
                    settings.CenterGapExtraPx = 6f;
                    modEntry.Logger.Log("settings: upgraded to v2.3 Jipper main/sub finger defaults (outer roll)");
                }
                // The running prior version may save its v4 configuration on exit.
                if (settings.ConfigVersion < 6)
                {
                    if (settings.CustomLabels4K == "D F J K" || settings.CustomLabels4K == "3 R I 0") settings.CustomLabels4K = "3 R O -";
                    if (settings.CustomLabels6K == "S D F J K L" || settings.CustomLabels6K == "2 3 R I 0 -") settings.CustomLabels6K = "2 3 R O - =";
                    if (settings.CustomLabels8K == "A S D F J K L ;" || settings.CustomLabels8K == "1 2 3 R I 0 - =") settings.CustomLabels8K = "1 2 3 R O - = Back";
                    settings.ConfigVersion = 6;
                }
                if (settings.ConfigVersion < 7)
                {
                    settings.SwapJudgeBackground = true;
                    settings.ConfigVersion = 7;
                }
                // Upgrade once. Older hosts still running during install may save v7 on exit.
                if(settings.ConfigVersion<10){
                    if(settings.ConfigVersion<9 || settings.PlannerRevision==361)settings.PlannerRevision=370;
                    settings.StageVisuals=true;
                    settings.ConfigVersion=10;
                }
                if(settings.ConfigVersion<11){
                    if(settings.PlannerRevision==370)settings.PlannerRevision=371;
                    settings.ConfigVersion=11;
                }
                if(settings.ConfigVersion<12){
                    if(settings.PlannerRevision==371)settings.PlannerRevision=372;
                    settings.ConfigVersion=12;
                }
                if(settings.ConfigVersion<13){
                    if(settings.PlannerRevision==372)settings.PlannerRevision=373;
                    settings.ConfigVersion=13;
                }
                if(settings.ConfigVersion<14){
                    if(settings.PlannerRevision==373)settings.PlannerRevision=374;
                    settings.ConfigVersion=14;
                }
                if(settings.ConfigVersion<15){
                    if(settings.PlannerRevision==374)settings.PlannerRevision=375;
                    settings.ConfigVersion=15;
                }
                if(settings.ConfigVersion<16){
                    if(settings.PlannerRevision==375)settings.PlannerRevision=378;
                    settings.ConfigVersion=16;
                }
                if(settings.ConfigVersion<19){
                    // Keep the stable 3.8 planner as the default on upgrade.
                    // Keep manual history and gravity selections intact.
                    if(settings.PlannerRevision==378)
                        settings.PlannerRevision=380;
                    settings.ConfigVersion=19;
                }
                if(text.IndexOf("\"InvertedNoteOpacity\"",StringComparison.Ordinal)<0)
                    settings.InvertedNoteOpacity=1f;
                settings.EnsureEightSlotArrays();
                return settings;
            }
            catch (Exception ex)
            {
                modEntry.Logger.Log("settings load failed, using defaults: " + ex.Message);
                return new Settings();
            }
        }

        public void EnsureEightSlotArrays()
        {
            LaneColours = UpgradeArray8(LaneColours, DefaultWhite8(1f));
            LaneEdgeColours = UpgradeArray8(LaneEdgeColours, DefaultWhite8(0.28f));
            NoteColours = UpgradeNoteArray8(NoteColours, DefaultClassicNotes8(1f));
            NoteEdgeColours = UpgradeArray8(NoteEdgeColours, DefaultWhite8(1f));
            HoldColours = UpgradeNoteArray8(HoldColours, DefaultClassicNotes8(0.45f));
        }

        private static Color[] UpgradeArray8(Color[] src, Color[] fallback)
        {
            if (src != null && src.Length == 8) return src;
            if (src != null && src.Length == 4)
            {
                Color[] res = new Color[8];
                res[0] = src[0];
                res[1] = src[0];
                res[2] = src[0];
                res[3] = src[1];
                res[4] = src[2];
                res[5] = src[3];
                res[6] = src[3];
                res[7] = src[3];
                return res;
            }
            return fallback;
        }

        private static Color[] UpgradeNoteArray8(Color[] src, Color[] fallback)
        {
            if (src != null && src.Length == 8) return src;
            if (src != null && src.Length == 4)
            {
                // 从旧版 4 轨升级时，居中保留原本 [2..5]，外侧 2 指自动生成微暗层次色以便 6K/8K 辨认外扩指
                Color[] res = new Color[8];
                res[2] = src[0];
                res[3] = src[1];
                res[4] = src[2];
                res[5] = src[3];
                res[1] = TintOuter(src[0], 0.88f);
                res[0] = TintOuter(src[0], 0.76f);
                res[6] = TintOuter(src[3], 0.88f);
                res[7] = TintOuter(src[3], 0.76f);
                return res;
            }
            return fallback;
        }

        internal static Color TintOuter(Color c, float factor)
        {
            return new Color(
                Mathf.Clamp01(c.r * factor),
                Mathf.Clamp01(c.g * factor),
                Mathf.Clamp01(c.b * Mathf.Lerp(1f, factor, 0.65f)),
                c.a);
        }

        private static void FillMissingKeys(Settings settings, string json)
        {
            try
            {
                Settings defaults = new Settings();
                FieldInfo[] fields = typeof(Settings).GetFields(BindingFlags.Instance | BindingFlags.Public);
                foreach (FieldInfo fieldInfo in fields)
                {
                    if (!fieldInfo.IsNotSerialized && json.IndexOf("\"" + fieldInfo.Name + "\"", StringComparison.Ordinal) < 0)
                    {
                        fieldInfo.SetValue(settings, fieldInfo.GetValue(defaults));
                    }
                }
            }
            catch (Exception)
            {
            }
        }

        public void Save(UnityModManager.ModEntry modEntry)
        {
            try
            {
                EnsureEightSlotArrays();
                File.WriteAllText(PathFor(modEntry), JsonUtility.ToJson(this, prettyPrint: true));
            }
            catch (Exception ex)
            {
                modEntry.Logger.Log("settings save failed: " + ex.Message);
            }
        }
    }
}





