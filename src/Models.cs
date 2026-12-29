using System;

namespace LaneReaderV2
{
    /// <summary>
    /// 单颗音符的数据结构，记录命中时间、分配轨道、长按时长及局部节拍信息。
    /// </summary>
    public struct Note
    {
        public double HitTime;
        internal float RollSpacingSec;
        internal bool PulseAccent;
        internal bool LateAccent;
        public int Lane;
        public int SeqId;
        public int Direction;
        public object Floor;
        public bool MidSpin;
        public double Beats;
        public double HoldSeconds;
        public double HoldBeats;
        public double GridAngle;
        /// <summary>
        /// 该音符在曲目中的累计音乐拍位（0.0, 1.0, 1.5, 2.0...），优先取自游戏原生 scrFloor.entryBeat，用于拍子优先与重拍锚定。
        /// </summary>
        public double BeatPos;
        /// <summary>
        /// 该音符到下一音符的精确几何拍长（如 1.0=四分拍, 0.5=八分拍, 0.333=三连音, 0.25=十六分拍）。
        /// </summary>
        public double BeatStep;
        /// <summary>
        /// 由相邻砖块旋转角与时间差反推的局部等效单拍 BPM（180° = 1 拍），用于变速谱面拆手序。
        /// </summary>
        public double LocalBpm;
    }

    /// <summary>
    /// 小节线/节拍线数据结构。
    /// </summary>
    public struct BeatLine
    {
        public double Time;
        public int Beat;
    }

    /// <summary>
    /// 游戏原版砖块判定等级。
    /// </summary>
    public enum Grade
    {
        None = -1,
        TooEarly,
        VeryEarly,
        EarlyPerfect,
        Perfect,
        LatePerfect,
        VeryLate,
        TooLate,
        Multipress,
        FailMiss,
        FailOverload,
        Auto,
        OverPress
    }

    /// <summary>
    /// 轨数模式：自动（根据谱面密度智能选择 4K/6K/8K）或手动固定轨数。
    /// </summary>
    public enum KeyCountMode
    {
        Auto = 0,
        Fixed4K = 1,
        Fixed6K = 2,
        Fixed8K = 3
    }

    /// <summary>
    /// 排键（手序）算法模式。
    /// </summary>
    public enum FingeringMethod
    {
        AdoFalling = 0,
        HandSplit = 1,
        TimeReset = 2,
        AdofaiNative = 3
    }

    /// <summary>
    /// 时间重置法在 6K/8K 下的多指展开策略。
    /// </summary>
    public enum RollExpandStyle
    {
        /// <summary>
        /// 按需扩指：4 指够冷却时优先用食指+中指，只有高密段冷却不足时才顺势动用无名指与小指。
        /// </summary>
        OnDemand = 0,
        /// <summary>
        /// 单手满轮：一旦进入轮指区间，直接滚完单手全部可用手指（6K 滚 3 指，8K 滚 4 指）。
        /// </summary>
        FullHand = 1
    }

    /// <summary>
    /// 左右手枚举。
    /// </summary>
    public enum Hand
    {
        Left,
        Right
    }

    /// <summary>
    /// 多轨布局与键位工具方法。
    /// </summary>
    public static class KeyLayout
    {
        public const int MaxLanes = 8;

        public static int NormalizeLaneCount(int lanes)
        {
            if (lanes >= 8) return 8;
            if (lanes >= 6) return 6;
            return 4;
        }

        public static int HandKeysOf(int laneCount)
        {
            return NormalizeLaneCount(laneCount) / 2;
        }

        public static Hand HandOf(int lane, int laneCount)
        {
            int half = NormalizeLaneCount(laneCount) / 2;
            return (lane >= half) ? Hand.Right : Hand.Left;
        }

        /// <summary>
        /// 将单手槽位（1=食指, 2=中指, 3=无名指, 4=小指）映射为从左到右的轨道编号（0..laneCount-1）。
        /// </summary>
        public static int SlotToLane(bool rightHand, int slot, int laneCount)
        {
            int handKeys = HandKeysOf(laneCount);
            if (slot < 1) slot = 1;
            if (slot > handKeys) slot = handKeys;
            if (rightHand)
            {
                return handKeys + (slot - 1);
            }
            return handKeys - slot;
        }

        /// <summary>
        /// 获取指定轨数与预设下的单轨键位名称。
        /// </summary>
        public static string KeyLabel(int lane, int laneCount, Settings cfg)
        {
            laneCount = NormalizeLaneCount(laneCount);
            if (cfg != null)
            {
                string custom = cfg.GetCustomLabels(laneCount);
                if (!string.IsNullOrEmpty(custom))
                {
                    string[] parts = custom.Split(new char[] { ' ', ',', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (lane >= 0 && lane < parts.Length)
                    {
                        return parts[lane];
                    }
                }
            }
            return DefaultLabel(lane, laneCount);
        }

        public static string DefaultLabel(int lane, int laneCount)
        {
            laneCount = NormalizeLaneCount(laneCount);
            if (laneCount == 4)
            {
                switch (lane)
                {
                    case 0: return "D";
                    case 1: return "F";
                    case 2: return "J";
                    case 3: return "K";
                }
            }
            else if (laneCount == 6)
            {
                switch (lane)
                {
                    case 0: return "S";
                    case 1: return "D";
                    case 2: return "F";
                    case 3: return "J";
                    case 4: return "K";
                    case 5: return "L";
                }
            }
            else
            {
                switch (lane)
                {
                    case 0: return "A";
                    case 1: return "S";
                    case 2: return "D";
                    case 3: return "F";
                    case 4: return "J";
                    case 5: return "K";
                    case 6: return "L";
                    case 7: return ";";
                }
            }
            return "?";
        }

        public static string DefaultOrderDescription(int laneCount, Settings cfg)
        {
            laneCount = NormalizeLaneCount(laneCount);
            string[] arr = new string[laneCount];
            for (int i = 0; i < laneCount; i++)
            {
                arr[i] = KeyLabel(i, laneCount, cfg);
            }
            int half = laneCount / 2;
            string left = string.Join(" ", arr, 0, half);
            string right = string.Join(" ", arr, half, half);
            return left + "  |  " + right;
        }
    }
}


