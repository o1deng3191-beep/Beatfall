using System;
using System.Collections.Generic;
using System.Text;

namespace LaneReaderV2
{
    /// <summary>
    /// 时间重置法 v2.4（支持高 K 模式下按 BPM 自动降维用低 K 指法 + 抗不规则节奏与单双混合预换手）：
    /// · 当开启 downshiftLowKey 时：
    ///   - 慢速单点 (dt >= resetSec 且非摇摆交互上下文)：固定右手食指 J；
    ///   - 摇摆拍抗抽风：前后步处于交互区且当前间隔未超过 1.45*resetSec 时保持 J <-> F 交替；
    ///   - 马蹄附点抗误轮指：同指两步周期 >= 2*rollThreshold 时稳留 2K 左右交互，绝不误出中指；
    ///   - 4/6/8指轮指区：仅在真实高速轮指串中逐级解锁 D F | J K -> S..L -> A..;；
    /// · 双押/多押：严格锁定核心 4 主指（孤立双押与单双混合双押优先右手 J+K，单音预换手给左手 F；
    ///   仅当连续高速双押海时才在 J+K 与 D+F 间交替，严禁把双押交给副指）。
    /// </summary>
    public static class TimeResetPlanner
    {
        public struct Result
        {
            public int Presses;
            public int Tails;
            public int Flips;
            public int Switches;
            public int[] Counts;
            public string Pattern;
            public string Summary;
        }

        private const int PatternChars = 36;
        private const double RoundOff = 1E-09;
        private const double SameRowEpsilon = 0.0004;

        public static Result Assign(
            IList<Note> notes,
            double resetMs,
            int laneCount,
            bool downshiftLowKey,
            double singleHandChordMaxBpm,
            double twoKeyAltMaxBpm,
            double fourKeyRollMaxBpm,
            double sixKeyRollMaxBpm,
            bool outerRoll,
            bool holdChains,
            Settings cfgForLabels)
        {
            int lanes = KeyLayout.NormalizeLaneCount(laneCount);
            int maxHandKeys = lanes / 2;
            bool domRight = (cfgForLabels == null) || cfgForLabels.DominantRight;
            bool beatPriority = (cfgForLabels == null) || cfgForLabels.BeatPriority;

            Result result = default(Result);
            result.Counts = new int[lanes];
            result.Pattern = "";
            if (notes == null || notes.Count == 0)
            {
                result.Summary = "no notes";
                return result;
            }

            int count = notes.Count;
            double resetSec = Math.Max(0.06, resetMs / 1000.0);
            double sec1HChord = 60.0 / Math.Max(120.0, singleHandChordMaxBpm);
            // 轮指触发间隔上限：既受 resetMs/2 约束，在开启降维时也绝不高于 60/twoKeyAltMaxBpm（确保 640 BPM 必走 2K 左右交互！）
            double sec2K = 60.0 / Math.Max(300.0, twoKeyAltMaxBpm);
            double rollThreshold = downshiftLowKey ? Math.Min(resetSec * 0.5, sec2K) : (resetSec * 0.5);
            double sec4K = 60.0 / Math.Max(twoKeyAltMaxBpm + 80.0, fourKeyRollMaxBpm);
            double sec6K = 60.0 / Math.Max(fourKeyRollMaxBpm + 100.0, sixKeyRollMaxBpm);

            bool[] isHoldTail = new bool[count];
            if (holdChains)
            {
                for (int i = 1; i + 1 < count; i++)
                {
                    if (notes[i].HoldSeconds > 0.0) isHoldTail[i + 1] = true;
                }
            }

            Note n0 = notes[0];
            n0.Lane = KeyLayout.SlotToLane(domRight, 1, lanes);
            notes[0] = n0;

            double[] holdUntil = new double[lanes];
            for (int l = 0; l < lanes; l++) holdUntil[l] = -100.0;

            bool[] singleMask = new bool[count];
            bool[] rightHandArr = new bool[count];
            int[] slotArr = new int[count];

            double lastRowTime = -100.0;
            double prevDt = 999.0;
            bool prevWasChord = false;
            bool curDom = true;
            int curRollSlot = 0;
            bool altChordDom = true;

            int idx = 1;
            while (idx < count)
            {
                double rowTime = notes[idx].HitTime;
                int end = idx + 1;
                while (end < count && Math.Abs(notes[end].HitTime - rowTime) <= SameRowEpsilon)
                {
                    end++;
                }
                int rowSize = end - idx;
                double dt = rowTime - lastRowTime;
                double nextDt = (end < count) ? (notes[end].HitTime - rowTime) : 999.0;

                int nextRowSize = 0;
                if (end < count)
                {
                    double nextTime = notes[end].HitTime;
                    int nextEnd = end + 1;
                    while (nextEnd < count && Math.Abs(notes[nextEnd].HitTime - nextTime) <= SameRowEpsilon)
                    {
                        nextEnd++;
                    }
                    nextRowSize = nextEnd - end;
                }

                if (rowSize == 1)
                {
                    if (isHoldTail[idx] && idx > 1)
                    {
                        int headLane = notes[idx - 1].Lane;
                        Note tn = notes[idx];
                        tn.Lane = headLane;
                        notes[idx] = tn;
                        prevDt = dt;
                        prevWasChord = false;
                        lastRowTime = rowTime;
                        idx = end;
                        continue;
                    }

                    bool nextDom;
                    int nextSlot;

                    // 拍子优先：判断当前音符是否落在正拍整拍点上
                    double bp = notes[idx].BeatPos;
                    bool isWholeDownbeat = beatPriority && !double.IsNaN(bp) && Math.Abs(bp - Math.Round(bp)) <= 0.045;

                    // 摇摆拍上下文检测：前后步处于交互节奏内，且当前间隔未彻底停顿
                    bool inSwingAltContext = (curRollSlot > 0) &&
                        dt <= resetSec * 1.45 + RoundOff &&
                        (prevDt <= resetSec + RoundOff || nextDt <= resetSec + RoundOff);

                    // 真实轮指判据：必须单步极短(<40ms)或两步同指周期真的低于 2*rollThreshold，防止马蹄附点误进轮指
                    bool prevCycleFast = (prevDt + dt) < (rollThreshold * 2.0 - 0.002);
                    bool nextCycleFast = (dt + nextDt) < (rollThreshold * 2.0 - 0.002);
                    bool isTrueRollStep = (dt <= rollThreshold + RoundOff) &&
                        (dt < 0.040 || prevCycleFast || nextCycleFast);

                    // 单双混合预换手：若下一行是即将由惯用手承接的双押，且与本单音距离较近，则本单音优先放副手食指
                    bool nextIsDomDoublePrep = (nextRowSize == 2) &&
                        (nextDt <= resetSec * 1.35 + RoundOff) &&
                        (!prevWasChord || dt >= sec1HChord * 0.55);

                    if (curRollSlot == 0 && !prevWasChord)
                    {
                        nextDom = !nextIsDomDoublePrep;
                        nextSlot = 1;
                    }
                    else if (prevWasChord)
                    {
                        if (dt > resetSec * 1.45 + RoundOff && !nextIsDomDoublePrep)
                        {
                            nextDom = true;
                        }
                        else if (nextIsDomDoublePrep && curDom)
                        {
                            nextDom = false;
                        }
                        else
                        {
                            nextDom = !curDom;
                        }
                        nextSlot = 1;
                    }
                    else if ((dt > resetSec + RoundOff && !inSwingAltContext)
                             || (isWholeDownbeat && dt >= resetSec * 0.94 && !nextIsDomDoublePrep && !inSwingAltContext))
                    {
                        // 彻底停顿或安全正拍回正：若下一步紧跟主手双押则副手起手预换手，否则回正到惯用手食指
                        nextDom = !nextIsDomDoublePrep;
                        nextSlot = 1;
                    }
                    else if (!isTrueRollStep)
                    {
                        if (nextIsDomDoublePrep && curDom && dt > sec1HChord * 0.60)
                        {
                            // 下一拍是主手双押，本拍给副手食指 F 预换手
                            nextDom = false;
                            nextSlot = 1;
                        }
                        else if (nextIsDomDoublePrep && !curDom && curRollSlot == 1 && maxHandKeys >= 2)
                        {
                            // Sharky 定拍单双垫拍：刚按过左手食指 F，下一拍又是右手双押 -> 顺手用左手中指 D 垫拍，保住右手双押！
                            nextDom = false;
                            nextSlot = 2;
                        }
                        else
                        {
                            nextDom = !curDom;
                            nextSlot = 1;
                        }
                    }
                    else
                    {
                        double minLocalDt = Math.Min(dt, (nextDt > 0.0005) ? nextDt : dt);
                        int depth = maxHandKeys;
                        if (downshiftLowKey)
                        {
                            if (minLocalDt >= sec4K - RoundOff) depth = 2;
                            else if (minLocalDt >= sec6K - RoundOff) depth = Math.Min(maxHandKeys, 3);
                            else depth = maxHandKeys;
                        }

                        if (curRollSlot < depth)
                        {
                            nextDom = curDom;
                            nextSlot = curRollSlot + 1;
                        }
                        else
                        {
                            nextDom = !curDom;
                            nextSlot = 1;
                        }
                    }

                    curDom = nextDom;
                    curRollSlot = nextSlot;
                    prevWasChord = false;
                    bool actualRight = nextDom ? domRight : !domRight;
                    singleMask[idx] = true;
                    rightHandArr[idx] = actualRight;
                    slotArr[idx] = nextSlot;

                    int lane = KeyLayout.SlotToLane(actualRight, nextSlot, lanes);
                    Note n = notes[idx];
                    n.Lane = lane;
                    notes[idx] = n;
                    if (holdChains && n.HoldSeconds > 0.0)
                    {
                        holdUntil[lane] = Math.Max(holdUntil[lane], rowTime + n.HoldSeconds);
                    }
                }
                else
                {
                    bool inFastChordChain = prevWasChord && (dt < sec1HChord - RoundOff);
                    if (!inFastChordChain)
                    {
                        // 起手式双压与定拍单点夹双压：只要不是极端 <60ms 同手撞车，一律锁死惯用手右手双压！
                        if (!curDom || dt >= sec1HChord * 0.60 || rowSize != 2)
                        {
                            altChordDom = true;
                        }
                        else
                        {
                            altChordDom = false;
                        }
                    }
                    bool usedDomChord = altChordDom;
                    AssignOrthodoxChord(
                        notes, idx, end, dt, nextDt, inFastChordChain,
                        lanes, maxHandKeys, domRight, downshiftLowKey, sec1HChord,
                        isHoldTail, ref altChordDom);

                    curDom = usedDomChord;
                    curRollSlot = 1;
                    prevWasChord = true;
                }

                prevDt = dt;
                lastRowTime = rowTime;
                idx = end;
            }

            if (outerRoll)
            {
                ApplyMultiFingerOuterPass(notes, singleMask, rightHandArr, slotArr, lanes, holdChains, ref result);
            }

            int prevHand = -1;
            for (int j = 1; j < count; j++)
            {
                int lane = notes[j].Lane;
                result.Counts[lane]++;
                if (isHoldTail[j])
                {
                    result.Tails++;
                    continue;
                }
                result.Presses++;
                int hand = (lane >= maxHandKeys) ? 1 : 0;
                if (prevHand >= 0 && hand != prevHand) result.Switches++;
                prevHand = hand;
                if (result.Pattern.Length < PatternChars)
                {
                    if (result.Pattern.Length > 0) result.Pattern += " ";
                    result.Pattern += KeyLayout.KeyLabel(lane, lanes, cfgForLabels);
                }
            }

            StringBuilder dist = new StringBuilder();
            for (int l = 0; l < lanes; l++)
            {
                if (l > 0) dist.Append(' ');
                dist.Append(KeyLayout.KeyLabel(l, lanes, cfgForLabels)).Append('=').Append(result.Counts[l]);
            }
            result.Summary = string.Format("{0}K {1:F0}ms reset ({2}{3}), [{4}]",
                lanes, resetSec * 1000.0, outerRoll ? "outer" : "inner",
                downshiftLowKey ? ", low-K downshift" : "", dist.ToString());
            return result;
        }

        private static void AssignOrthodoxChord(
            IList<Note> notes,
            int start,
            int end,
            double dtPrev,
            double dtNext,
            bool inFastChordChain,
            int lanes,
            int maxHandKeys,
            bool domRight,
            bool downshiftLowKey,
            double sec1HChord,
            bool[] isHoldTail,
            ref bool altChordDom)
        {
            List<int> pending = new List<int>(end - start);
            bool[] used = new bool[lanes];
            for (int k = start; k < end; k++)
            {
                if (isHoldTail[k] && k > 1)
                {
                    int tl = notes[k - 1].Lane;
                    Note tn = notes[k];
                    tn.Lane = tl;
                    notes[k] = tn;
                    used[tl] = true;
                }
                else
                {
                    pending.Add(k);
                }
            }

            int need = pending.Count;
            if (need == 0) return;

            List<int> chosen = new List<int>(need);
            bool clean = true;
            for (int l = 0; l < lanes; l++) if (used[l]) clean = false;

            int domIdx = KeyLayout.SlotToLane(domRight, 1, lanes);
            int domMid = KeyLayout.SlotToLane(domRight, 2, lanes);
            int offIdx = KeyLayout.SlotToLane(!domRight, 1, lanes);
            int offMid = KeyLayout.SlotToLane(!domRight, 2, lanes);

            if (need == 2 && clean)
            {
                if (downshiftLowKey && !inFastChordChain && altChordDom)
                {
                    chosen.Add(domIdx);
                    chosen.Add(domMid);
                    altChordDom = (dtNext >= sec1HChord - RoundOff);
                }
                else
                {
                    if (altChordDom)
                    {
                        chosen.Add(domIdx);
                        chosen.Add(domMid);
                    }
                    else
                    {
                        chosen.Add(offMid);
                        chosen.Add(offIdx);
                    }
                    altChordDom = !altChordDom;
                }
            }
            else if (need == 3 && clean)
            {
                if (altChordDom) { chosen.Add(offIdx); chosen.Add(domIdx); chosen.Add(domMid); }
                else { chosen.Add(offMid); chosen.Add(offIdx); chosen.Add(domIdx); }
                altChordDom = !altChordDom;
            }
            else if (need == 4 && clean)
            {
                chosen.Add(offMid); chosen.Add(offIdx); chosen.Add(domIdx); chosen.Add(domMid);
                altChordDom = !altChordDom;
            }
            else
            {
                for (int s = 1; s <= maxHandKeys && chosen.Count < need; s++)
                {
                    int dl = KeyLayout.SlotToLane(domRight, s, lanes);
                    if (!used[dl]) { used[dl] = true; chosen.Add(dl); }
                    if (chosen.Count >= need) break;
                    int ol = KeyLayout.SlotToLane(!domRight, s, lanes);
                    if (!used[ol]) { used[ol] = true; chosen.Add(ol); }
                }
            }

            chosen.Sort();
            for (int p = 0; p < need; p++)
            {
                int nIdx = pending[p];
                Note n = notes[nIdx];
                n.Lane = chosen[p];
                notes[nIdx] = n;
            }
        }

        private static void ApplyMultiFingerOuterPass(
            IList<Note> notes,
            bool[] singleMask,
            bool[] rightHand,
            int[] slot,
            int lanes,
            bool holdChains,
            ref Result result)
        {
            int n = slot.Length;
            List<int> runIndices = new List<int>(8);

            for (int i = 1; i < n; i++)
            {
                if (!singleMask[i])
                {
                    ReverseRunAndWrite(notes, rightHand, slot, runIndices, lanes, holdChains, ref result);
                    runIndices.Clear();
                    continue;
                }
                if (runIndices.Count == 0)
                {
                    runIndices.Add(i);
                    continue;
                }
                int prev = runIndices[runIndices.Count - 1];
                if (rightHand[i] == rightHand[prev] && slot[i] == slot[prev] + 1)
                {
                    runIndices.Add(i);
                }
                else
                {
                    ReverseRunAndWrite(notes, rightHand, slot, runIndices, lanes, holdChains, ref result);
                    runIndices.Clear();
                    runIndices.Add(i);
                }
            }
            ReverseRunAndWrite(notes, rightHand, slot, runIndices, lanes, holdChains, ref result);
        }

        private static void ReverseRunAndWrite(
            IList<Note> notes,
            bool[] rightHand,
            int[] slot,
            List<int> runIndices,
            int lanes,
            bool holdChains,
            ref Result result)
        {
            int m = runIndices.Count;
            if (m < 2) return;
            if (holdChains)
            {
                for (int k = 0; k < m; k++)
                {
                    if (notes[runIndices[k]].HoldSeconds > 0.0) return;
                }
            }
            for (int a = 0, b = m - 1; a < b; a++, b--)
            {
                int idxA = runIndices[a];
                int idxB = runIndices[b];
                int tmp = slot[idxA];
                slot[idxA] = slot[idxB];
                slot[idxB] = tmp;

                Note na = notes[idxA];
                na.Lane = KeyLayout.SlotToLane(rightHand[idxA], slot[idxA], lanes);
                notes[idxA] = na;

                Note nb = notes[idxB];
                nb.Lane = KeyLayout.SlotToLane(rightHand[idxB], slot[idxB], lanes);
                notes[idxB] = nb;

                result.Flips++;
            }
        }
    }
}
