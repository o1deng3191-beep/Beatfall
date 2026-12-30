// Beatfall-Lab v3.1. Retain the trained scorer and relative-hand
// candidate generators. The integration and safety checks live in Rank39.
using System;
using System.Collections.Generic;
namespace LaneReaderV2
{
    internal static partial class CandidateRankerPlan
    {
        private struct RelStep
        {
            public bool IsDom;
            public byte Finger;
            public bool MergedWithPrev;

            public RelStep(bool isDom, int finger, bool mergedWithPrev)
            {
                IsDom = isDom;
                Finger = (byte)finger;
                MergedWithPrev = mergedWithPrev;
            }
        }

        private sealed class Candidate
        {
            public string Strategy;
            public RelStep[] Steps;
        }

        /// <summary>
        /// Beatfall-Lab 的 32 维可解释线性排序权重（beatfall_linear_ranker_v3_strict_no_reg_leak）。
        /// 训练数据：9 个非回归曲目家族、1,061 段真实高手手序、28,775 颗音符（绝不含 MEGAMIX 2 / 3 / Inferno）。
        /// </summary>
        private static readonly double[] LinearWeights = new double[32]
        {
            -6.00000, // 0:  same_finger_hard_viol         同指超限硬撞车率
            -2.00000, // 1:  same_finger_soft_viol         同指软紧张率
            -1.19201, // 2:  same_hand_fast_single         中速同手连续单点率
            -6.00000, // 3:  cross_hand_short_pair_16      跨手劈开 <=16ms 双押
            -1.46062, // 4:  cross_hand_short_pair_35      跨手劈开 17-35ms 非均匀短切
            -0.32933, // 5:  cross_hand_short_pair_58      跨手劈开 36-58ms 非均匀短切
            -6.00000, // 6:  false_merge_gt16              超过 MergeRollMs 的伪双押合并
            -2.02625, // 7:  steady_2k_extra_finger        匀速 2K 直道额外指误入率
            -2.00000, // 8:  ring_finger_after_chord       双押后同手无名指接单点
            -1.01957, // 9:  unneeded_finger3_ratio        无需第三指时的误入率
            -1.01852, // 10: unneeded_finger4_ratio        无需第四指时的误入率
             0.21272, // 11: dom_hand_on_downbeat          强拍/停顿首音落惯用手
             0.34316, // 12: dom_hand_on_chord             双押/短切落惯用手
            -0.67692, // 13: chord_extra_hand_flip         双押造成额外耗手翻相
             0.03610, // 14: hand_switch_rate              整体左右手切换率
             0.29444, // 15: hand_balance_abs_diff         左右手占比差
             0.48860, // 16: slow_single_dom_bonus         极慢单音主手稳拍
             1.82421, // 17: short_flick_same_hand_ratio   非均匀短切同手两指顺切率
             0.12466, // 18: mixed_chord_alt_consistency   混合单双押换手相位一致性
             0.55163, // 19: roll_group_size_match         轮指组长与局部速度契合度
             0.50108, // 20: roll_pattern_consistency      相邻轮指单元组长一致性
            -0.80000, // 21: entry_hand_clash              跨乐句入口同手碰撞
            -2.00000, // 22: entry_finger_clash            跨乐句入口同指碰撞
             0.00735, // 23: phrase_phase_stability        动作单元级左右交替稳定性
             0.11938, // 24: mean_same_finger_margin       平均同指回收时间余量
            -1.20556, // 25: mean_finger_depth             平均使用手指深度（鼓励精简用指）
             1.09572, // 26: merge16_same_hand_chord_ratio <=16ms 双押同手覆盖率
             0.08622, // 27: max_consec_same_hand_single   单手连击上限指标
            -0.96854, // 28: slow_unnecessary_switch_rate  非匀速附点长拍无谓换手率
            -0.85979, // 29: time_window_roll_fit          时间窗跨度贴合项
             0.57759, // 30: hand_recovery_min_margin      最短同指安全回收余量
            -0.69838  // 31: fast_unit_size_efficiency     高速单元效率正则项
        };

        private static List<int> SplitNaturalSubphrases(double[] times, int start, int end, double sec1k, double sec2k, int maxLen)
        {
            var cuts = new List<int> { start };
            int n = end - start;
            if (n <= maxLen)
            {
                cuts.Add(end);
                return cuts;
            }
            double pauseThr = Math.Max(0.32, sec1k * 1.75);
            double fastThr = sec2k * 1.05;

            for (int i = start + 1; i < end; i++)
            {
                double dt = times[i] - times[i - 1];
                int curLen = i - cuts[cuts.Count - 1];
                if (dt >= pauseThr && curLen >= 6)
                {
                    cuts.Add(i);
                    continue;
                }
                if (curLen >= 10 && i >= start + 2 && i + 2 < end)
                {
                    double dtPrev = times[i - 1] - times[i - 2];
                    double dtNext = times[i + 1] - times[i];
                    double dtNext2 = times[i + 2] - times[i + 1];
                    if ((dtPrev >= fastThr * 1.25 && dt < fastThr * 0.85 && dtNext < fastThr * 0.85 && dtNext2 < fastThr * 0.85) ||
                        (dtPrev < fastThr * 0.85 && dt >= fastThr * 1.40 && dtNext >= fastThr * 1.20))
                    {
                        cuts.Add(i);
                        continue;
                    }
                }
                if (curLen >= maxLen)
                {
                    // 高速轮指流中绝不腰斩（顺延至高速流自然结束或上限 56 砖），避免劈开完整 3+2/3+3 乐句！
                    if (dt < fastThr * 0.92 && curLen < 56)
                    {
                        continue;
                    }
                    int bestI = i;
                    double bestDt = dt;
                    int lo = Math.Max(cuts[cuts.Count - 1] + 12, i - 6);
                    int hi = Math.Min(end, i + 5);
                    for (int k = lo; k < hi; k++)
                    {
                        double dk = times[k] - times[k - 1];
                        // 仅当宽出 2.0ms 以上才移动切点，彻底免疫 float(+1.25f) 1e-7 浮点截断漂移！
                        if (dk > bestDt + 0.002)
                        {
                            bestDt = dk;
                            bestI = k;
                        }
                    }
                    if (bestI > cuts[cuts.Count - 1] + 6)
                    {
                        cuts.Add(bestI);
                    }
                }
            }
            if (cuts[cuts.Count - 1] < end)
            {
                if (cuts.Count >= 2 && (end - cuts[cuts.Count - 1]) < 6)
                {
                    cuts.RemoveAt(cuts.Count - 1);
                }
                cuts.Add(end);
            }
            return cuts;
        }

        private static List<int[]> GroupAtomicChords(double[] times, double mergeSec, int maxHandKeys)
        {
            int n = times.Length;
            var groups = new List<int[]>(n);
            int i = 0;
            while (i < n)
            {
                int j = i + 1;
                double maxInner = 0.0;
                while (j < n && (j - i) < maxHandKeys)
                {
                    double dt = times[j] - times[j - 1];
                    double span = times[j] - times[i];
                    if (dt <= mergeSec + 1e-4 && (dt <= 0.0035 || span <= mergeSec * 1.35 + 1e-4))
                    {
                        if (dt > maxInner) maxInner = dt;
                        j++;
                    }
                    else break;
                }
                if (j - i >= 2 && maxInner > 0.0035)
                {
                    double gapBefore = i > 0 ? (times[i] - times[i - 1]) : 9.9;
                    double gapAfter = j < n ? (times[j] - times[j - 1]) : 9.9;
                    if (gapAfter < maxInner * 1.85 || gapBefore < maxInner * 1.60)
                    {
                        j = i + 1;
                    }
                }
                int[] arr = new int[j - i];
                for (int k = 0; k < arr.Length; k++) arr[k] = i + k;
                groups.Add(arr);
                i = j;
            }
            return groups;
        }

        private static void GroupWithFlicks(double[] times, double mergeSec, double flickMaxSec, int maxHandKeys, out List<int[]> outGroups, out List<bool> outMerged)
        {
            var baseG = GroupAtomicChords(times, mergeSec, maxHandKeys);
            outGroups = new List<int[]>(baseG.Count);
            outMerged = new List<bool>(baseG.Count);
            int k = 0;
            while (k < baseG.Count)
            {
                int[] g = baseG[k];
                if (g.Length >= 2)
                {
                    outGroups.Add(g);
                    outMerged.Add(true);
                    k++;
                    continue;
                }
                if (k + 1 < baseG.Count && baseG[k + 1].Length == 1)
                {
                    int i0 = g[0];
                    int i1 = baseG[k + 1][0];
                    double dt = times[i1] - times[i0];
                    if (dt > mergeSec && dt <= flickMaxSec)
                    {
                        double prevDt = i0 > 0 ? (times[i0] - times[i0 - 1]) : 9.9;
                        double nextDt = (i1 + 1 < times.Length) ? (times[i1 + 1] - times[i1]) : 9.9;
                        bool isFlick = (prevDt >= dt * 1.38) && (nextDt >= dt * 0.90);
                        bool isUniform = Math.Abs(prevDt - dt) <= 0.14 * dt && Math.Abs(nextDt - dt) <= 0.14 * dt;
                        if (isFlick && !isUniform)
                        {
                            outGroups.Add(new int[] { i0, i1 });
                            outMerged.Add(false);
                            k += 2;
                            continue;
                        }
                    }
                }
                outGroups.Add(g);
                outMerged.Add(false);
                k++;
            }
        }

        private static void PlaceGroup(RelStep[] steps, int[] idxs, bool isDom, bool isMerged, bool outerRoll, int maxHandKeys, int startSlot = 1)
        {
            int sz = idxs.Length;
            for (int p = 0; p < sz; p++)
            {
                int slot = Math.Min(maxHandKeys, startSlot + (outerRoll && sz >= 2 ? (sz - 1 - p) : p));
                steps[idxs[p]] = new RelStep(isDom, slot, isMerged && p > 0);
            }
        }

        private static void PlaceAtomStream(RelStep[] steps, List<int[]> atoms, int aStart, int aEnd, bool isDom, bool outerRoll, int maxHandKeys)
        {
            int totalNotes = 0;
            for (int a = aStart; a < aEnd; a++) totalNotes += atoms[a].Length;
            if (totalNotes <= maxHandKeys)
            {
                int cursor = 0;
                for (int a = aStart; a < aEnd; a++)
                {
                    int[] atom = atoms[a];
                    bool isMergedAtom = atom.Length >= 2;
                    for (int p = 0; p < atom.Length; p++)
                    {
                        int slot = Math.Min(maxHandKeys, 1 + (outerRoll && totalNotes >= 2 ? (totalNotes - 1 - cursor) : cursor));
                        steps[atom[p]] = new RelStep(isDom, slot, isMergedAtom && p > 0);
                        cursor++;
                    }
                }
            }
            else
            {
                int posSlot = 0;
                for (int a = aStart; a < aEnd; a++)
                {
                    int[] atom = atoms[a];
                    if (atom.Length >= 2)
                    {
                        int baseS = (posSlot % 2 == 0) ? 1 : Math.Max(1, maxHandKeys - atom.Length + 1);
                        PlaceGroup(steps, atom, isDom, true, outerRoll, maxHandKeys, baseS);
                        posSlot++;
                    }
                    else
                    {
                        int s = (posSlot % maxHandKeys) + 1;
                        if (outerRoll) s = maxHandKeys - s + 1;
                        steps[atom[0]] = new RelStep(isDom, s, false);
                        posSlot++;
                    }
                }
            }
        }

        private static ulong HashSteps(RelStep[] steps)
        {
            ulong h = 14695981039346656037UL;
            for (int i = 0; i < steps.Length; i++)
            {
                byte code = (byte)((steps[i].IsDom ? 16 : 0) | (steps[i].MergedWithPrev ? 8 : 0) | (steps[i].Finger & 7));
                h ^= code;
                h *= 1099511628211UL;
            }
            return h;
        }

        private static List<Candidate> GenerateCandidates(
            double[] times,
            RelStep[] reference,
            int maxHandKeys,
            double mergeSec,
            double sec1k,
            double sec1hChord,
            double sec2k,
            double sec4k,
            double sec6k,
            bool outerRoll,
            out int referenceIndex)
        {
            var cands = new List<Candidate>(40);
            var seen = new HashSet<ulong>();
            referenceIndex = -1;

            Action<string, RelStep[]> tryAdd = (name, st) =>
            {
                ulong h = HashSteps(st);
                if (seen.Add(h))
                {
                    cands.Add(new Candidate { Strategy = name, Steps = st });
                }
            };

            // 1. 先放入3.8 结构候选及其镜像相位（按统一 32 维特征公平竞争）
            referenceIndex = 0;
            tryAdd("B0_Reference", reference);
            RelStep[] flipped = new RelStep[reference.Length];
            for (int i = 0; i < reference.Length; i++)
            {
                flipped[i] = new RelStep(!reference[i].IsDom, reference[i].Finger, reference[i].MergedWithPrev);
            }
            tryAdd("B1_Reference_Flip", flipped);

            var atomicGroups = GroupAtomicChords(times, mergeSec, maxHandKeys);
            List<int[]> flick36G, flick58G;
            List<bool> flick36M, flick58M;
            GroupWithFlicks(times, mergeSec, 0.036, maxHandKeys, out flick36G, out flick36M);
            GroupWithFlicks(times, mergeSec, 0.058, maxHandKeys, out flick58G, out flick58M);

            // 2. 生成全部 V3 通用策略族 × 双相位 × 轮指组内偏移
            for (int phase = 0; phase < 2; phase++)
            {
                bool sdom = (phase == 0);
                tryAdd("S0_StrictAlt", BuildStrictAlt(atomicGroups, times.Length, sdom, outerRoll, maxHandKeys));
                tryAdd("S1_MixedPulse", BuildMixedPulse(atomicGroups, times, sdom, sec1k, outerRoll, maxHandKeys));
                tryAdd("S2_DomChord", BuildDomChordAnchor(atomicGroups, times, sdom, sec1k, sec1hChord, outerRoll, maxHandKeys));
                tryAdd("S3_Flick36_Dom", BuildFlickDom(flick36G, flick36M, times, sdom, sec1hChord, outerRoll, maxHandKeys));
                tryAdd("S3_Flick58_Dom", BuildFlickDom(flick58G, flick58M, times, sdom, sec1hChord, outerRoll, maxHandKeys));
                tryAdd("S4_Flick36_Alt", BuildFlickAlt(flick36G, flick36M, times.Length, sdom, outerRoll, maxHandKeys));
                tryAdd("S4_Flick58_Alt", BuildFlickAlt(flick58G, flick58M, times.Length, sdom, outerRoll, maxHandKeys));
                tryAdd("S5_LateGrace", BuildLateGrace(atomicGroups, times, sdom, mergeSec, outerRoll, maxHandKeys));
                tryAdd("S6_SlowDomSingle", BuildSlowDomSingle(atomicGroups, times, sdom, sec1k, outerRoll, maxHandKeys));
                tryAdd("S7_LazySingleTap", BuildLazySingleTap(atomicGroups, times, sdom, sec1k, outerRoll, maxHandKeys));

                for (int off = 0; off <= 1; off++)
                {
                    tryAdd("S8_TW_Tight", BuildTimeWindowRoll(atomicGroups, times, sdom, off, 0.60, sec1k, sec2k, outerRoll, maxHandKeys));
                    tryAdd("S8_TW_Med", BuildTimeWindowRoll(atomicGroups, times, sdom, off, 0.78, sec1k, sec2k, outerRoll, maxHandKeys));
                    tryAdd("S8_TW_Wide", BuildTimeWindowRoll(atomicGroups, times, sdom, off, 0.96, sec1k, sec2k, outerRoll, maxHandKeys));
                    tryAdd("S9_Roll_2x2", BuildFixedRoll(atomicGroups, times, sdom, off, 0, sec2k, sec4k, sec6k, outerRoll, maxHandKeys));
                    tryAdd("S10_Roll_3x2", BuildFixedRoll(atomicGroups, times, sdom, off, 1, sec2k, sec4k, sec6k, outerRoll, maxHandKeys));
                    tryAdd("S13_SpeedAdaptive", BuildFixedRoll(atomicGroups, times, sdom, off, 4, sec2k, sec4k, sec6k, outerRoll, maxHandKeys));
                    tryAdd("S14_Roll_3x2_3x3", BuildFixedRoll(atomicGroups, times, sdom, off, 5, sec2k, sec4k, sec6k, outerRoll, maxHandKeys));
                }
                for (int off = 0; off <= 2; off++)
                {
                    tryAdd("S11_Roll_3x3", BuildFixedRoll(atomicGroups, times, sdom, off, 2, sec2k, sec4k, sec6k, outerRoll, maxHandKeys));
                    if (maxHandKeys >= 4)
                    {
                        tryAdd("S12_Roll_4x4", BuildFixedRoll(atomicGroups, times, sdom, off, 3, sec2k, sec4k, sec6k, outerRoll, maxHandKeys));
                    }
                }
            }
            return cands;
        }

        private static RelStep[] BuildStrictAlt(List<int[]> groups, int n, bool startDom, bool outerRoll, int mh)
        {
            var steps = new RelStep[n];
            bool cur = startDom;
            for (int gi = 0; gi < groups.Count; gi++)
            {
                PlaceGroup(steps, groups[gi], cur, groups[gi].Length >= 2, outerRoll, mh);
                cur = !cur;
            }
            return steps;
        }

        private static RelStep[] BuildMixedPulse(List<int[]> groups, double[] times, bool startDom, double sec1k, bool outerRoll, int mh)
        {
            var steps = new RelStep[times.Length];
            bool cur = startDom;
            double resetThr = Math.Max(0.30, sec1k * 1.8);
            for (int gi = 0; gi < groups.Count; gi++)
            {
                if (gi > 0 && (times[groups[gi][0]] - times[groups[gi - 1][0]]) >= resetThr) cur = startDom;
                PlaceGroup(steps, groups[gi], cur, groups[gi].Length >= 2, outerRoll, mh);
                cur = !cur;
            }
            return steps;
        }

        private static RelStep[] BuildDomChordAnchor(List<int[]> groups, double[] times, bool startDom, double sec1k, double sec1hChord, bool outerRoll, int mh)
        {
            var steps = new RelStep[times.Length];
            bool cur = startDom;
            for (int gi = 0; gi < groups.Count; gi++)
            {
                int[] g = groups[gi];
                bool isCh = g.Length >= 2;
                bool prevCh = gi > 0 && groups[gi - 1].Length >= 2;
                double dtPrev = gi > 0 ? (times[g[0]] - times[groups[gi - 1][0]]) : 9.9;
                if (isCh)
                {
                    bool h;
                    if (prevCh && dtPrev < sec1hChord - 1e-4)
                    {
                        h = cur;
                        cur = !cur;
                    }
                    else
                    {
                        h = true;
                        cur = false;
                    }
                    PlaceGroup(steps, g, h, true, outerRoll, mh);
                }
                else
                {
                    bool nextIsDomCh = gi + 1 < groups.Count && groups[gi + 1].Length >= 2 && (times[groups[gi + 1][0]] - times[g[0]]) < sec1k * 1.15;
                    if (nextIsDomCh && cur)
                    {
                        bool prevOff = gi > 0 && !steps[groups[gi - 1][0]].IsDom;
                        int slot = (prevOff && dtPrev < sec1k * 1.1) ? 2 : 1;
                        PlaceGroup(steps, g, false, false, outerRoll, mh, slot);
                        cur = true;
                    }
                    else
                    {
                        PlaceGroup(steps, g, cur, false, outerRoll, mh);
                        cur = !cur;
                    }
                }
            }
            return steps;
        }

        private static RelStep[] BuildFlickDom(List<int[]> glist, List<bool> mlist, double[] times, bool startDom, double sec1hChord, bool outerRoll, int mh)
        {
            var steps = new RelStep[times.Length];
            bool cur = startDom;
            for (int gi = 0; gi < glist.Count; gi++)
            {
                int[] g = glist[gi];
                if (g.Length >= 2)
                {
                    double prevDt = gi > 0 ? (times[g[0]] - times[glist[gi - 1][0]]) : 9.9;
                    bool prevMulti = gi > 0 && glist[gi - 1].Length >= 2;
                    bool h;
                    if (prevMulti && prevDt < sec1hChord - 1e-4)
                    {
                        h = cur;
                        cur = !cur;
                    }
                    else
                    {
                        h = true;
                        cur = false;
                    }
                    PlaceGroup(steps, g, h, mlist[gi], outerRoll, mh);
                }
                else
                {
                    PlaceGroup(steps, g, cur, false, outerRoll, mh);
                    cur = !cur;
                }
            }
            return steps;
        }

        private static RelStep[] BuildFlickAlt(List<int[]> glist, List<bool> mlist, int n, bool startDom, bool outerRoll, int mh)
        {
            var steps = new RelStep[n];
            bool cur = startDom;
            for (int gi = 0; gi < glist.Count; gi++)
            {
                PlaceGroup(steps, glist[gi], cur, mlist[gi], outerRoll, mh);
                cur = !cur;
            }
            return steps;
        }

        private static RelStep[] BuildLateGrace(List<int[]> groups, double[] times, bool startDom, double mergeSec, bool outerRoll, int mh)
        {
            var steps = new RelStep[times.Length];
            bool cur = startDom;
            int gi = 0;
            while (gi < groups.Count)
            {
                int[] g = groups[gi];
                if (g.Length == 1 && gi + 2 < groups.Count && groups[gi + 1].Length == 1)
                {
                    double dt01 = times[groups[gi + 1][0]] - times[g[0]];
                    double dt12 = times[groups[gi + 2][0]] - times[groups[gi + 1][0]];
                    if (dt01 >= 0.038 && dt01 <= 0.078 && dt12 > mergeSec && dt12 <= 0.038 && dt01 >= dt12 * 1.35)
                    {
                        PlaceGroup(steps, new int[] { g[0], groups[gi + 1][0] }, cur, false, outerRoll, mh);
                        cur = !cur;
                        gi += 2;
                        continue;
                    }
                }
                PlaceGroup(steps, g, cur, g.Length >= 2, outerRoll, mh);
                cur = !cur;
                gi++;
            }
            return steps;
        }

        private static RelStep[] BuildSlowDomSingle(List<int[]> groups, double[] times, bool startDom, double sec1k, bool outerRoll, int mh)
        {
            var steps = new RelStep[times.Length];
            double thr = sec1k * 1.18;
            bool cur = startDom;
            for (int gi = 0; gi < groups.Count; gi++)
            {
                int[] g = groups[gi];
                double dtPrev = gi > 0 ? (times[g[0]] - times[groups[gi - 1][groups[gi - 1].Length - 1]]) : 9.9;
                double dtNext = (gi + 1 < groups.Count) ? (times[groups[gi + 1][0]] - times[g[g.Length - 1]]) : 9.9;
                if (g.Length == 1 && dtPrev >= thr && dtNext >= thr)
                {
                    PlaceGroup(steps, g, startDom, false, outerRoll, mh);
                    cur = !startDom;
                }
                else
                {
                    PlaceGroup(steps, g, cur, g.Length >= 2, outerRoll, mh);
                    cur = !cur;
                }
            }
            return steps;
        }

        private static RelStep[] BuildLazySingleTap(List<int[]> groups, double[] times, bool startDom, double sec1k, bool outerRoll, int mh)
        {
            var steps = new RelStep[times.Length];
            double thrSlow = sec1k * 1.18;
            double thrDot = sec1k * 0.88;
            bool cur = startDom;
            for (int gi = 0; gi < groups.Count; gi++)
            {
                int[] g = groups[gi];
                if (gi > 0)
                {
                    double dtPrev = times[g[0]] - times[groups[gi - 1][groups[gi - 1].Length - 1]];
                    double dtPrev2 = gi >= 2 ? (times[groups[gi - 1][0]] - times[groups[gi - 2][groups[gi - 2].Length - 1]]) : 9.9;
                    double dtNext = (gi + 1 < groups.Count) ? (times[groups[gi + 1][0]] - times[g[g.Length - 1]]) : 9.9;
                    bool isDottedLong = dtPrev >= thrDot && (Math.Min(dtPrev2, dtNext) <= dtPrev * 0.62);
                    bool canStay = (dtPrev >= thrSlow || isDottedLong) && g.Length == 1 && groups[gi - 1].Length == 1;
                    if (!canStay)
                    {
                        cur = !cur;
                    }
                    else if (dtPrev >= thrSlow)
                    {
                        // 极慢拍稳回惯用手单指，避免副手连点
                        cur = true;
                    }
                }
                PlaceGroup(steps, g, cur, g.Length >= 2, outerRoll, mh);
            }
            return steps;
        }

        private static RelStep[] BuildTimeWindowRoll(List<int[]> groups, double[] times, bool startDom, int rollOffset, double wMult, double sec1k, double sec2k, bool outerRoll, int mh)
        {
            var steps = new RelStep[times.Length];
            double handWin = sec1k * wMult;
            double fastThr = sec2k * 1.08;
            int m = groups.Count;
            bool cur = startDom;
            int gi = 0;
            if (rollOffset > 0 && m > rollOffset)
            {
                double firstSpan = times[groups[rollOffset - 1][groups[rollOffset - 1].Length - 1]] - times[groups[0][0]];
                if (firstSpan <= handWin)
                {
                    PlaceAtomStream(steps, groups, 0, rollOffset, cur, outerRoll, mh);
                    cur = !cur;
                    gi = rollOffset;
                }
            }
            while (gi < m)
            {
                int[] g = groups[gi];
                double dtNext = (gi + 1 < m) ? (times[groups[gi + 1][0]] - times[g[g.Length - 1]]) : 9.9;
                if (dtNext >= fastThr)
                {
                    PlaceGroup(steps, g, cur, g.Length >= 2, outerRoll, mh);
                    cur = !cur;
                    gi++;
                }
                else
                {
                    int gj = gi + 1;
                    double tStart = times[g[0]];
                    int atomCnt = 1;
                    while (gj < m && atomCnt < mh)
                    {
                        double dtStep = times[groups[gj][0]] - times[groups[gj - 1][groups[gj - 1].Length - 1]];
                        double span = times[groups[gj][groups[gj].Length - 1]] - tStart;
                        if (dtStep < fastThr && span <= handWin + 0.004)
                        {
                            gj++;
                            atomCnt++;
                        }
                        else break;
                    }
                    PlaceAtomStream(steps, groups, gi, gj, cur, outerRoll, mh);
                    cur = !cur;
                    gi = gj;
                }
            }
            return steps;
        }

        private static RelStep[] BuildFixedRoll(List<int[]> groups, double[] times, bool startDom, int rollOffset, int mode, double sec2k, double sec4k, double sec6k, bool outerRoll, int mh)
        {
            // mode: 0=2x2, 1=3x2, 2=3x3, 3=4x4, 4=SpeedAdaptive, 5=3x2_to_3x3
            var steps = new RelStep[times.Length];
            int m = groups.Count;
            double fastThr = sec2k * 1.05;
            bool[] fast = new bool[m];
            for (int i = 0; i < m; i++)
            {
                double dtPrev = i > 0 ? (times[groups[i][0]] - times[groups[i - 1][groups[i - 1].Length - 1]]) : 9.9;
                double dtNext = (i + 1 < m) ? (times[groups[i + 1][0]] - times[groups[i][groups[i].Length - 1]]) : 9.9;
                if (Math.Min(dtPrev, dtNext) < fastThr) fast[i] = true;
            }

            bool cur = startDom;
            int gi = 0;
            while (gi < m)
            {
                if (!fast[gi])
                {
                    PlaceGroup(steps, groups[gi], cur, groups[gi].Length >= 2, outerRoll, mh);
                    cur = !cur;
                    gi++;
                }
                else
                {
                    int gj = gi;
                    while (gj + 1 < m && fast[gj + 1] && (times[groups[gj + 1][0]] - times[groups[gj][groups[gj].Length - 1]]) < fastThr)
                    {
                        gj++;
                    }
                    int runLen = gj - gi + 1;
                    int pos = 0;
                    int stepK = 0;
                    if (rollOffset > 0 && runLen > rollOffset)
                    {
                        PlaceAtomStream(steps, groups, gi, gi + rollOffset, cur, outerRoll, mh);
                        cur = !cur;
                        pos = rollOffset;
                    }
                    double medDt = sec4k;
                    if (mode == 4 && runLen >= 2)
                    {
                        double[] dts = new double[runLen - 1];
                        for (int k = 1; k < runLen; k++)
                        {
                            dts[k - 1] = times[groups[gi + k][0]] - times[groups[gi + k - 1][groups[gi + k - 1].Length - 1]];
                        }
                        Array.Sort(dts);
                        medDt = dts[dts.Length / 2];
                    }
                    while (pos < runLen)
                    {
                        int sz;
                        if (mode == 0) sz = Math.Min(2, mh);
                        else if (mode == 1) sz = Math.Min((stepK % 2 == 0) ? 3 : 2, mh);
                        else if (mode == 2) sz = Math.Min(3, mh);
                        else if (mode == 3) sz = Math.Min(4, mh);
                        else if (mode == 5)
                        {
                            double locDt = (pos + 1 < runLen)
                                ? (times[groups[gi + pos + 1][0]] - times[groups[gi + pos][groups[gi + pos].Length - 1]])
                                : medDt;
                            sz = (stepK % 2 == 0) ? Math.Min(3, mh) : Math.Min(locDt < sec4k * 0.92 ? 3 : 2, mh);
                        }
                        else
                        {
                            sz = (medDt >= sec4k * 0.95) ? Math.Min(2, mh) : (medDt >= sec6k * 0.95 ? Math.Min(3, mh) : Math.Min(4, mh));
                        }
                        int endPos = Math.Min(runLen, pos + sz);
                        PlaceAtomStream(steps, groups, gi + pos, gi + endPos, cur, outerRoll, mh);
                        cur = !cur;
                        pos = endPos;
                        stepK++;
                    }
                    gi = gj + 1;
                }
            }
            return steps;
        }

        /// <summary>
        /// 提取与 Python candidate_engine_v2.py 完全一致的 32 维可解释人体工学特征向量。
        /// </summary>
        private static void ExtractFeatures(
            double[] times,
            double[] beats,
            RelStep[] steps,
            double[] feats,
            double mergeSec,
            double sec1k,
            double sec2k,
            double sec4k,
            double sec6k,
            bool hasPrev,
            bool prevDom,
            int prevFinger,
            double dtEntry)
        {
            Array.Clear(feats, 0, 32);
            int n = steps.Length;
            if (n == 0) return;

            // 上一次击打时间数组（索引 0..4 为副手，5..9 为惯用手）
            double[] lastTimeFinger = new double[10];
            bool[] hasLast = new bool[10];
            if (hasPrev && dtEntry < 2.0 && prevFinger >= 1 && prevFinger <= 4)
            {
                int pk = (prevDom ? 5 : 0) + prevFinger;
                lastTimeFinger[pk] = times[0] - dtEntry;
                hasLast[pk] = true;
            }

            int hardViol = 0, softViol = 0, sameFingerCnt = 0;
            double sameFingerMarginSum = 0.0, minRecoveryMargin = 0.4;
            int sameHandFastSingle = 0, cross16 = 0, cross35 = 0, cross58 = 0;
            int falseMergeGt16 = 0, steady2kExtra = 0, ringAfterChord = 0;
            int unneededF3 = 0, unneededF4 = 0;
            int domDownbeatHit = 0, domDownbeatTot = 0;
            int domChordHit = 0, domChordTot = 0, chordFlip = 0;
            int switches = 0, domCnt = 0;
            int slowSingleDom = 0, slowSingleTot = 0;
            int slowSwitch = 0, slowSwitchTot = 0;
            int flickSame = 0, flickTot = 0;
            int mixedOk = 0, mixedTot = 0;
            double rollMatchSum = 0.0, twFitSum = 0.0, fastEffSum = 0.0;
            int rollMatchTot = 0, twFitTot = 0, fastEffTot = 0;
            int merge16Same = 0, merge16Tot = 0;
            int maxConsecSame = 1, curConsecSame = 1;
            double fingerSum = 0.0;

            bool[] isSteady2k = new bool[n];
            if (n >= 5)
            {
                double maxSteady = Math.Max(0.175, sec1k * 1.1);
                for (int i = 2; i < n - 2; i++)
                {
                    double d0 = times[i - 1] - times[i - 2];
                    double d1 = times[i] - times[i - 1];
                    double d2 = times[i + 1] - times[i];
                    double d3 = times[i + 2] - times[i + 1];
                    double mn = Math.Min(Math.Min(d0, d1), Math.Min(d2, d3));
                    double mx = Math.Max(Math.Max(d0, d1), Math.Max(d2, d3));
                    if (mn >= sec2k - 0.0015 && mx <= maxSteady && (mx - mn) <= 0.012)
                    {
                        isSteady2k[i] = true;
                    }
                }
            }

            // 划分动作单元
            int[] uStart = new int[n];
            int[] uEnd = new int[n];
            bool[] uDom = new bool[n];
            int uCount = 0;
            {
                int i = 0;
                while (i < n)
                {
                    int j = i + 1;
                    while (j < n && steps[j].IsDom == steps[i].IsDom &&
                           (times[j] - times[j - 1]) <= 0.076 &&
                           (steps[j].MergedWithPrev || steps[j].Finger != steps[j - 1].Finger))
                    {
                        j++;
                    }
                    uStart[uCount] = i;
                    uEnd[uCount] = j;
                    uDom[uCount] = steps[i].IsDom;
                    uCount++;
                    i = j;
                }
            }

            for (int i = 0; i < n; i++)
            {
                RelStep s = steps[i];
                int f = s.Finger;
                fingerSum += f;
                if (s.IsDom) domCnt++;

                int key = (s.IsDom ? 5 : 0) + Math.Min(4, f);
                if (hasLast[key])
                {
                    double dtf = times[i] - lastTimeFinger[key];
                    sameFingerMarginSum += Math.Min(0.4, dtf);
                    sameFingerCnt++;
                    if (dtf < minRecoveryMargin) minRecoveryMargin = dtf;
                    if (dtf < sec1k * 0.56) hardViol++;
                    else if (dtf < sec1k * 0.86) softViol++;
                }
                lastTimeFinger[key] = times[i];
                hasLast[key] = true;

                double dtPrev = i > 0 ? (times[i] - times[i - 1]) : dtEntry;
                double dtNext = (i + 1 < n) ? (times[i + 1] - times[i]) : 9.9;
                double locMinDt = Math.Min(dtPrev, dtNext);

                if (s.MergedWithPrev && i > 0 && (times[i] - times[i - 1]) > mergeSec + 0.0008) falseMergeGt16++;
                if (isSteady2k[i] && f >= 2) steady2kExtra++;
                if (f == 3 && locMinDt >= sec4k - 0.001) unneededF3++;
                if (f >= 4 && locMinDt >= sec6k - 0.001) unneededF4++;

                bool isDownbeat = (i == 0 && dtEntry >= 0.25) || (i > 0 && dtPrev >= Math.Max(0.24, sec1k * 1.45));
                if (beats != null && i < beats.Length)
                {
                    double b = beats[i];
                    double rb = Math.Round(b);
                    if (Math.Abs(b - rb) <= 0.05 && (((int)rb % 4) == 0)) isDownbeat = true;
                }
                if (isDownbeat)
                {
                    domDownbeatTot++;
                    if (s.IsDom) domDownbeatHit++;
                }

                if (dtPrev >= sec1k * 0.86 && dtNext >= sec1k * 0.86)
                {
                    slowSingleTot++;
                    if (s.IsDom && f == 1) slowSingleDom++;
                }

                if (i > 0)
                {
                    RelStep ps = steps[i - 1];
                    double dt = times[i] - times[i - 1];
                    if (dt >= sec1k * 0.88 && !isSteady2k[i])
                    {
                        double prev2 = i >= 2 ? (times[i - 1] - times[i - 2]) : dt;
                        double next2 = (i + 1 < n) ? (times[i + 1] - times[i]) : dt;
                        if (Math.Min(prev2, next2) <= dt * 0.62)
                        {
                            slowSwitchTot++;
                            if (s.IsDom != ps.IsDom) slowSwitch++;
                        }
                    }

                    if (s.IsDom != ps.IsDom)
                    {
                        switches++;
                        curConsecSame = 1;
                    }
                    else
                    {
                        curConsecSame++;
                        if (curConsecSame > maxConsecSame) maxConsecSame = curConsecSame;
                        if (dt > 0.076 && dt < sec1k * 0.82) sameHandFastSingle++;
                    }

                    if (dt <= mergeSec + 0.0005)
                    {
                        merge16Tot++;
                        if (s.IsDom == ps.IsDom && f != ps.Finger) merge16Same++;
                        else cross16++;
                    }
                    else if (dt <= 0.0355)
                    {
                        double prev2 = i >= 2 ? (times[i - 1] - times[i - 2]) : 9.9;
                        double next2 = (i + 1 < n) ? (times[i + 1] - times[i]) : 9.9;
                        if (prev2 >= dt * 1.40 || next2 >= dt * 1.40)
                        {
                            flickTot++;
                            if (s.IsDom == ps.IsDom && f != ps.Finger) flickSame++;
                            else cross35++;
                        }
                    }
                    else if (dt <= 0.0585)
                    {
                        double prev2 = i >= 2 ? (times[i - 1] - times[i - 2]) : 9.9;
                        double next2 = (i + 1 < n) ? (times[i + 1] - times[i]) : 9.9;
                        if (prev2 >= dt * 1.40 && next2 >= dt * 0.90)
                        {
                            flickTot++;
                            if (s.IsDom == ps.IsDom && f != ps.Finger) flickSame++;
                            else cross58++;
                        }
                    }

                    if (ps.MergedWithPrev && s.IsDom == ps.IsDom && f == 3 && dt > 0.04) ringAfterChord++;
                }
            }

            double idealWin = 0.72 * sec1k;
            int prevMultiSz = -1, multiPairs = 0, sameSzPairs = 0;
            for (int ui = 0; ui < uCount; ui++)
            {
                int usz = uEnd[ui] - uStart[ui];
                if (usz >= 2)
                {
                    domChordTot++;
                    if (uDom[ui]) domChordHit++;
                    if (ui > 0 && ui + 1 < uCount)
                    {
                        mixedTot++;
                        if (uDom[ui - 1] != uDom[ui] && uDom[ui + 1] != uDom[ui]) mixedOk++;
                        else chordFlip++;
                    }
                    double uSpan = times[uEnd[ui] - 1] - times[uStart[ui]];
                    double uDt = uSpan / Math.Max(1, usz - 1);
                    if (uDt > mergeSec && uDt < sec2k * 1.05)
                    {
                        int targetSz = uDt >= sec4k ? 2 : (uDt >= sec6k ? 3 : 4);
                        rollMatchSum += Math.Max(0.0, 1.0 - 0.5 * Math.Abs(usz - targetSz));
                        rollMatchTot++;
                        twFitSum += Math.Exp(-Math.Abs(uSpan - idealWin) / Math.Max(0.04, idealWin));
                        twFitTot++;
                        fastEffSum += Math.Min(1.0, usz / Math.Max(1.0, (double)targetSz));
                        fastEffTot++;
                    }
                    if (prevMultiSz > 0)
                    {
                        multiPairs++;
                        if (usz == prevMultiSz) sameSzPairs++;
                    }
                    prevMultiSz = usz;
                }
            }

            double patternCons = multiPairs > 0 ? ((double)sameSzPairs / multiPairs) : 1.0;
            double unitAlt = 1.0;
            if (uCount >= 2)
            {
                int altCnt = 0;
                for (int ui = 1; ui < uCount; ui++) if (uDom[ui] != uDom[ui - 1]) altCnt++;
                unitAlt = (double)altCnt / (uCount - 1);
            }

            double invN = 1.0 / n;
            feats[0] = hardViol * invN;
            feats[1] = softViol * invN;
            feats[2] = sameHandFastSingle * invN;
            feats[3] = cross16 * invN;
            feats[4] = cross35 * invN;
            feats[5] = cross58 * invN;
            feats[6] = falseMergeGt16 * invN;
            feats[7] = steady2kExtra * invN;
            feats[8] = ringAfterChord * invN;
            feats[9] = unneededF3 * invN;
            feats[10] = unneededF4 * invN;
            feats[11] = domDownbeatTot > 0 ? ((double)domDownbeatHit / domDownbeatTot) : 0.0;
            feats[12] = domChordTot > 0 ? ((double)domChordHit / domChordTot) : 0.0;
            feats[13] = chordFlip * invN;
            feats[14] = n > 1 ? ((double)switches / (n - 1)) : 0.0;
            feats[15] = Math.Abs(domCnt * invN - 0.5);
            feats[16] = slowSingleTot > 0 ? ((double)slowSingleDom / slowSingleTot) : 0.0;
            feats[17] = flickTot > 0 ? ((double)flickSame / flickTot) : 0.0;
            feats[18] = mixedTot > 0 ? ((double)mixedOk / mixedTot) : 0.0;
            feats[19] = rollMatchTot > 0 ? (rollMatchSum / rollMatchTot) : 0.0;
            feats[20] = patternCons;
            feats[21] = (hasPrev && dtEntry < sec1k * 0.85 && steps[0].IsDom == prevDom) ? 1.0 : 0.0;
            feats[22] = (hasPrev && dtEntry < sec1k * 0.88 && steps[0].IsDom == prevDom && steps[0].Finger == prevFinger) ? 1.0 : 0.0;
            feats[23] = unitAlt;
            feats[24] = sameFingerCnt > 0 ? (sameFingerMarginSum / sameFingerCnt) : 0.4;
            feats[25] = fingerSum * invN;
            feats[26] = merge16Tot > 0 ? ((double)merge16Same / merge16Tot) : 0.0;
            feats[27] = Math.Min(1.0, Math.Max(0, maxConsecSame - 2) / 4.0);
            feats[28] = slowSwitchTot > 0 ? ((double)slowSwitch / slowSwitchTot) : 0.0;
            feats[29] = twFitTot > 0 ? (twFitSum / twFitTot) : 0.0;
            feats[30] = Math.Min(0.4, minRecoveryMargin);
            feats[31] = fastEffTot > 0 ? (fastEffSum / fastEffTot) : 0.0;
        }
    }
}
