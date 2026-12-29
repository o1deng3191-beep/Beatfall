using System;
using System.Collections.Generic;
using System.Text;

namespace LaneReaderV2
{
    public sealed class HandPlan
    {
        public int[] Lanes = new int[0];
        public int[] Slots = new int[0];
        public readonly List<int> WindowCount = new List<int>();
        public readonly List<double> WindowDegree = new List<double>();
        public readonly List<bool> WindowPreferred = new List<bool>();
        public readonly int[] WindowHistogram = new int[10];
        public int Rolls;
        public int Taps;
        public double BaseBpm;
        public string Summary = "";

        public string Histogram()
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 1; i < WindowHistogram.Length; i++)
            {
                if (WindowHistogram[i] != 0)
                {
                    if (sb.Length > 0) sb.Append(' ');
                    sb.Append("c").Append(i);
                    if (i == WindowHistogram.Length - 1) sb.Append('+');
                    sb.Append('=').Append(WindowHistogram[i]);
                }
            }
            return (sb.Length != 0) ? sb.ToString() : "none";
        }
    }

    /// <summary>
    /// 拆手序算法 v2.1（支持 4K/6K/8K 容量自适应窗口与变速局部 BPM 跟随）：
    /// · 4K (handKeys=2) 维持标准半拍窗口；
    /// · 6K (handKeys=3) 窗口容量按 3/2 扩展，自然将三连/六连音收入单手 3 指与双手 6 指轮指；
    /// · 8K (handKeys=4) 窗口容量按 4/2 扩展，自然将四连/八连音收入单手 4 指与双手 8 指轮指。
    /// </summary>
    public static class HandPlanner
    {
        public static HandPlan Assign(
            IList<double> hitTimes,
            IList<double> localBpms,
            double levelBpm,
            double maxHardResistBpm,
            int handKeys,
            bool downshiftLowKey,
            double twoKeyAltMaxBpm,
            double fourKeyRollMaxBpm,
            double sixKeyRollMaxBpm,
            bool outerRoll,
            bool followTempo,
            int[] holdHead)
        {
            HandPlan plan = new HandPlan();
            if (hitTimes == null || hitTimes.Count == 0)
            {
                return plan;
            }
            if (handKeys < 2) handKeys = 2;
            if (handKeys > 4) handKeys = 4;
            int laneCount = handKeys * 2;

            int count = hitTimes.Count;
            plan.Lanes = new int[count];
            plan.Slots = new int[count];
            double globalBaseBpm = NormaliseBpm(levelBpm, maxHardResistBpm, downshiftLowKey ? 2 : handKeys);
            plan.BaseBpm = globalBaseBpm;

            // index 0 为起始站立砖块，单独置于主手食指，从 index 1 开始正式切分节奏窗口
            plan.Lanes[0] = KeyLayout.SlotToLane(true, 1, laneCount);
            plan.Slots[0] = 1;

            bool mainHand = true;
            int step;
            for (int i = 1; i < count; i += step)
            {
                // 根据局部真实击打密度决定当前窗口生效的单手键数（支持 8K 下在 640 BPM 降维为 2K/4K）
                int winHandKeys = handKeys;
                if (downshiftLowKey && i + 1 < count)
                {
                    double dt = hitTimes[i + 1] - hitTimes[i];
                    double instBpm = (dt > 0.002) ? (60.0 / dt) : 9999.0;
                    if (dt > 0.0005 && instBpm <= twoKeyAltMaxBpm)
                    {
                        winHandKeys = 1; // 2指左右食指交互
                    }
                    else if (dt > 0.0005 && instBpm <= fourKeyRollMaxBpm)
                    {
                        winHandKeys = 2; // 4K 轮指
                    }
                    else if (dt > 0.0005 && instBpm <= sixKeyRollMaxBpm)
                    {
                        winHandKeys = Math.Min(handKeys, 3); // 6K 轮指
                    }
                }

                double winBaseBpm = globalBaseBpm;
                if (followTempo && localBpms != null && i < localBpms.Count && localBpms[i] > 1.0)
                {
                    winBaseBpm = NormaliseBpm(localBpms[i], maxHardResistBpm, Math.Max(2, winHandKeys));
                }

                if (winHandKeys == 1)
                {
                    step = 1;
                    double deg1 = DegreeOf(hitTimes, i, winBaseBpm);
                    plan.WindowCount.Add(1);
                    plan.WindowDegree.Add(deg1);
                    plan.WindowPreferred.Add(mainHand);
                    plan.WindowHistogram[1]++;
                    plan.Taps++;
                    Place(plan, i, mainHand, 1, laneCount);
                    mainHand = NextPreferred(mainHand, Math.Min(deg1, 180.0));
                    continue;
                }

                double deg = DegreeOf(hitTimes, i, winBaseBpm);
                step = 1;
                while (deg < 179.999999999 && i + step < count)
                {
                    double nextBpm = winBaseBpm;
                    if (followTempo && localBpms != null && i + step < localBpms.Count && localBpms[i + step] > 1.0)
                    {
                        nextBpm = NormaliseBpm(localBpms[i + step], maxHardResistBpm, Math.Max(2, winHandKeys));
                    }
                    deg += DegreeOf(hitTimes, i + step, nextBpm);
                    step++;
                }

                plan.WindowCount.Add(step);
                plan.WindowDegree.Add(deg);
                plan.WindowPreferred.Add(mainHand);
                int histIdx = (step < plan.WindowHistogram.Length) ? step : (plan.WindowHistogram.Length - 1);
                plan.WindowHistogram[histIdx]++;

                if (step >= 2)
                {
                    plan.Rolls++;
                }
                else
                {
                    plan.Taps++;
                }

                Emit(plan, i, step, mainHand, winHandKeys, laneCount, outerRoll);
                mainHand = NextPreferred(mainHand, deg);
            }

            int forcedReleases = 0;
            if (holdHead != null)
            {
                for (int j = 1; j < count && j < holdHead.Length; j++)
                {
                    int head = holdHead[j];
                    if (head >= 0 && head < j)
                    {
                        plan.Lanes[j] = plan.Lanes[head];
                        plan.Slots[j] = plan.Slots[head];
                        forcedReleases++;
                    }
                }
            }

            plan.Summary = string.Format("{0}K (handKeys={1}), windows {2}, {3}, base {4:F1}bpm{5}",
                laneCount, handKeys, plan.WindowCount.Count, plan.Histogram(), globalBaseBpm,
                followTempo ? " (tempo-aware)" : "");
            if (forcedReleases > 0)
            {
                plan.Summary += string.Format(", hold releases {0}", forcedReleases);
            }
            return plan;
        }

        private static double NormaliseBpm(double rawBpm, double maxHardResistBpm, int handKeys)
        {
            double num = rawBpm;
            if (double.IsNaN(num) || double.IsInfinity(num) || num <= 0.0)
            {
                num = 100.0;
            }
            while (num <= 550.0)
            {
                num *= 2.0;
            }
            while (num > 1100.0)
            {
                num /= 2.0;
            }
            if (maxHardResistBpm > 0.0 && num > maxHardResistBpm)
            {
                num /= 2.0;
            }
            // 根据单手键数扩展单窗容量：6K 容纳 1.5 倍音符（自然形成 3 指轮），8K 容纳 2 倍音符（自然形成 4 指轮）
            if (handKeys == 3)
            {
                num *= (2.0 / 3.0);
            }
            else if (handKeys >= 4)
            {
                num *= 0.5;
            }
            return num;
        }

        private static double DegreeOf(IList<double> hitTimes, int note, double baseBpm)
        {
            double dt;
            if (note + 1 < hitTimes.Count)
            {
                dt = hitTimes[note + 1] - hitTimes[note];
            }
            else
            {
                if (note <= 1)
                {
                    return 0.0;
                }
                dt = hitTimes[note] - hitTimes[note - 1];
            }
            if (dt < 0.0)
            {
                dt = 0.0;
            }
            return 180.0 * dt * baseBpm / 60.0;
        }

        private static bool NextPreferred(bool preferred, double degree)
        {
            if (degree <= 270.000000001) return !preferred;
            if (degree <= 450.000000001) return preferred;
            if (degree <= 630.000000001) return !preferred;
            if (degree < 719.999999999) return preferred;
            return true;
        }

        private static void Emit(
            HandPlan plan,
            int first,
            int window,
            bool mainHand,
            int handKeys,
            int laneCount,
            bool outerRoll)
        {
            if (window <= 0)
            {
                return;
            }
            if (window <= handKeys)
            {
                for (int i = 0; i < window; i++)
                {
                    int slot = outerRoll ? (window - i) : (i + 1);
                    Place(plan, first + i, mainHand, slot, laneCount);
                }
                return;
            }
            if (window <= handKeys * 2)
            {
                int mainTake = (window + 1) / 2;
                if (mainTake > handKeys) mainTake = handKeys;
                int offTake = window - mainTake;
                Emit(plan, first, mainTake, mainHand, handKeys, laneCount, outerRoll);
                Emit(plan, first + mainTake, offTake, !mainHand, handKeys, laneCount, outerRoll);
                return;
            }
            int offset = 0;
            bool curHand = mainHand;
            int remaining = window;
            while (remaining > 0)
            {
                int take = (remaining > handKeys * 2) ? handKeys : ((remaining > handKeys) ? ((remaining + 1) / 2) : remaining);
                if (take > handKeys) take = handKeys;
                Emit(plan, first + offset, take, curHand, handKeys, laneCount, outerRoll);
                offset += take;
                remaining -= take;
                curHand = !curHand;
            }
        }

        private static void Place(HandPlan plan, int note, bool mainHand, int slot, int laneCount)
        {
            plan.Slots[note] = mainHand ? slot : (-slot);
            plan.Lanes[note] = KeyLayout.SlotToLane(mainHand, slot, laneCount);
        }
    }
}
