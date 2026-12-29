using System;
using System.Collections.Generic;

namespace LaneReaderV2
{
    /// <summary>
    /// 谱面多指需求分析器 v2.2（对齐《冰与火之舞》正统 BPM 阶梯）：
    /// 先将同时/伪押砖块聚合为拍点簇（避免慢速双押梯子被误算成高密轮指），再依据：
    /// 1) 连续单音轮指串的局部峰值 BPM 是否超过 4K 上限 (fourKeyMaxBpm) / 6K 上限 (sixKeyMaxBpm)；
    /// 2) 连续双押海的组间速度是否超过 4K 双手交替上限；
    /// 3) 是否存在高速三连音组（6K 单手 3 指最优）或 5~6 押 / 7~8 押真多押；
    /// 智能给出整首谱面最精简够用的轨数（4K / 6K / 8K）。
    /// </summary>
    public static class ChartAnalyzer
    {
        public struct Analysis
        {
            public int RecommendedLanes;
            public int NoteCount;
            public int MaxChordSize;
            public double PeakStreamBpm;
            public double PeakNps;
            public int Need6KSegments;
            public int Need8KSegments;
            public string ReasonZh;
            public string ReasonEn;
        }

        public static Analysis Analyze(
            IList<Note> notes,
            double twoKeyMaxBpm,
            double fourKeyMaxBpm,
            double sixKeyMaxBpm,
            double mergeMs,
            int minOverloads,
            bool holdSupport)
        {
            Analysis res = default(Analysis);
            res.RecommendedLanes = 4;
            res.ReasonZh = "4K 即可完解";
            res.ReasonEn = "4K sufficient";

            if (notes == null || notes.Count <= 2)
            {
                return res;
            }

            int count = notes.Count;
            res.NoteCount = count;
            int triggerCount = Math.Max(1, minOverloads);

            double bpm2K = Math.Max(400.0, twoKeyMaxBpm);
            double bpm4K = Math.Max(bpm2K + 100.0, fourKeyMaxBpm);
            double bpm6K = Math.Max(bpm4K + 100.0, sixKeyMaxBpm);

            double sec4K = 60.0 / bpm4K; // 例如 1350 BPM -> 44.4ms
            double sec6K = 60.0 / bpm6K; // 例如 1950 BPM -> 30.8ms
            double chordWinSec = Math.Min(0.022, Math.Max(0.002, mergeMs / 1000.0));

            // 1. 统计 1 秒滑动窗口峰值 NPS
            int left = 1;
            int maxWin = 0;
            for (int i = 1; i < count; i++)
            {
                double t = notes[i].HitTime;
                while (left < i && t - notes[left].HitTime > 1.0) left++;
                int w = i - left + 1;
                if (w > maxWin) maxWin = w;
            }
            res.PeakNps = maxWin;

            // 2. 将伪多押聚合为拍点簇，分离出真实的拍点时间序列 clusterTimes 与簇大小 clusterSizes
            List<double> clusterTimes = new List<double>(count);
            List<int> clusterSizes = new List<int>(count);
            int chord5Plus = 0;
            int chord7Plus = 0;

            int idx = 1;
            while (idx < count)
            {
                double headT = notes[idx].HitTime;
                int size = 1;
                while (idx + size < count && size < 12)
                {
                    if (holdSupport && notes[idx + size - 1].HoldSeconds > 0.0) break;
                    double stepDt = notes[idx + size].HitTime - notes[idx + size - 1].HitTime;
                    double span = notes[idx + size].HitTime - headT;
                    if (stepDt >= 0.0 && stepDt <= chordWinSec && span <= chordWinSec * 1.5)
                    {
                        // 等距流保护：若后面紧跟相同小步长，说明是超高速轮指流而非多押簇
                        if (stepDt > 0.012 && idx + size + 1 < count)
                        {
                            double afterDt = notes[idx + size + 1].HitTime - notes[idx + size].HitTime;
                            if (afterDt < stepDt * 1.8) break;
                        }
                        size++;
                    }
                    else
                    {
                        break;
                    }
                }
                clusterTimes.Add(headT);
                clusterSizes.Add(size);
                if (size > res.MaxChordSize) res.MaxChordSize = size;
                if (size >= 5) chord5Plus++;
                if (size >= 7) chord7Plus++;
                idx += size;
            }

            // 3. 在拍点簇序列上检测是否真正需要 6指轮指 或 8指轮指
            int cCount = clusterTimes.Count;
            double peakBpm = 0.0;

            for (int i = 0; i < cCount; i++)
            {
                if (i + 1 < cCount)
                {
                    double dt = clusterTimes[i + 1] - clusterTimes[i];
                    if (dt > 0.004)
                    {
                        double instBpm = 60.0 / dt;
                        if (instBpm > peakBpm && i + 2 < cCount && (clusterTimes[i + 2] - clusterTimes[i + 1]) < dt * 1.6)
                        {
                            peakBpm = instBpm;
                        }
                    }
                }

                // A. 连续 5 颗拍点（4 个间隔）：4 指轮完一圈回同指的时间 span4 = clusterTimes[i] - clusterTimes[i - 4]
                if (i >= 4)
                {
                    double span4 = clusterTimes[i] - clusterTimes[i - 4];
                    // 若 4 指走完一轮的平均步长 < sec4K（即持续超过 4指轮指上限 BPM，如 >1350 BPM），则 4K 超载需 6K！
                    if (span4 < sec4K * 4.0 - 1E-09)
                    {
                        res.Need6KSegments++;
                    }
                }

                // B. 连续 7 颗拍点（6 个间隔）：6 指轮完一圈回同指的时间 span6 = clusterTimes[i] - clusterTimes[i - 6]
                if (i >= 6)
                {
                    double span6 = clusterTimes[i] - clusterTimes[i - 6];
                    // 若 6 指走完一轮的平均步长 < sec6K（即持续超过 6指轮指上限 BPM，如 >1950 BPM），则 6K 超载需 8K！
                    if (span6 < sec6K * 6.0 - 1E-09)
                    {
                        res.Need8KSegments++;
                    }
                }

                // C. 超高速连续双押海检测：若连续 3 排双押的组间间隔 < 68ms（>880 BPM 双押连发，JK/DF 左右交替已超限），需 6K/8K
                if (i >= 2 && clusterSizes[i] >= 2 && clusterSizes[i - 1] >= 2 && clusterSizes[i - 2] >= 2)
                {
                    double chordSpan2 = clusterTimes[i] - clusterTimes[i - 2];
                    if (chordSpan2 < (60.0 / (bpm2K * 1.15)) * 2.0)
                    {
                        res.Need6KSegments++;
                    }
                    if (chordSpan2 < (60.0 / (bpm4K * 1.1)) * 2.0)
                    {
                        res.Need8KSegments++;
                    }
                }
            }
            res.PeakStreamBpm = peakBpm;

            // 4. 给出最终推荐轨数
            if (chord7Plus >= 1 || res.Need8KSegments >= triggerCount)
            {
                res.RecommendedLanes = 8;
                res.ReasonZh = string.Format("自动 -> 8K（峰值轮指 {0:F0} BPM > {1:F0}, 8指段 {2} 处, 最大 {3} 押）",
                    peakBpm, bpm6K, res.Need8KSegments, res.MaxChordSize);
                res.ReasonEn = string.Format("Auto -> 8K (peak {0:F0} BPM > {1:F0}, 8K bursts={2}, max {3}-chord)",
                    peakBpm, bpm6K, res.Need8KSegments, res.MaxChordSize);
            }
            else if (chord5Plus >= 1 || res.Need6KSegments >= triggerCount)
            {
                res.RecommendedLanes = 6;
                res.ReasonZh = string.Format("自动 -> 6K（峰值轮指 {0:F0} BPM > {1:F0}, 6指段 {2} 处, 最大 {3} 押）",
                    peakBpm, bpm4K, res.Need6KSegments, res.MaxChordSize);
                res.ReasonEn = string.Format("Auto -> 6K (peak {0:F0} BPM > {1:F0}, 6K bursts={2}, max {3}-chord)",
                    peakBpm, bpm4K, res.Need6KSegments, res.MaxChordSize);
            }
            else
            {
                res.RecommendedLanes = 4;
                res.ReasonZh = string.Format("自动 -> 4K（峰值 {0:F0} BPM <= {1:F0}, 2/4指即可稳解）",
                    peakBpm, bpm4K);
                res.ReasonEn = string.Format("Auto -> 4K (peak {0:F0} BPM <= {1:F0}, 2K/4K sufficient)",
                    peakBpm, bpm4K);
            }

            return res;
        }
    }
}
