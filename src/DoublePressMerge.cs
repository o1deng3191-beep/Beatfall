using System;
using System.Collections.Generic;

namespace LaneReaderV2
{
    /// <summary>
    /// 多押合并（全速段等距高速轮指流保护）与轨道冲突消除工具 v2.4：
    /// 1) 精准区分「真同时/伪多押簇」与「超高速等距轮指流」：
    ///    · 仅 <= 3ms 的同帧重叠砖无条件合并；
    ///    · 对于 3ms..mergeMs 之间的短间隔，全程启用等距流保护（彻底修复 4320 BPM = 13.89ms 均匀大瀑布被误切成双押的 Bug）：
    ///      只有簇前后间距均明显宽于簇内最大步长（gapAfter >= maxInnerGap * 2.05 且 gapBefore >= maxInnerGap * 1.75）时，才判定为伪双押/多押簇并合并！
    /// 2) 严格保证同一水平线上绝不重轨、长条期间绝不撞指。
    /// </summary>
    public static class DoublePressMerge
    {
        private const double RoundOff = 1E-09;
        private const double SameRowEpsilon = 0.0004;
        private const double SameFrameChordSec = 0.003;

        // Isolated grace strokes are timed gestures. Do not collapse their
        // timestamps into a chord or split one between the two hands.
        internal static int TimedGroup(IList<Note> notes, int start)
        {
            if (start+1>=notes.Count || notes[start].HoldSeconds>0 ||
                (start>1 && (notes[start-1].HoldSeconds>0 ||
                 notes[start].HitTime-notes[start-1].HitTime<.079))) return 0;
            int j=start+1;
            for(;j<notes.Count;j++){
                double gap=notes[j].HitTime-notes[j-1].HitTime;
                if(gap>.020001)break;
                if(gap<=SameRowEpsilon || j-start>=3 || notes[j].HoldSeconds>0)return 0;
            }
            if(j-start<2 || (j<notes.Count && notes[j].HitTime-notes[j-1].HitTime<.079))return 0;
            // A neighbouring chord within a rapid chord chain needs both hands free.
            if (start>2 && notes[start].HitTime-notes[start-1].HitTime<.22 &&
                notes[start-1].HitTime-notes[start-2].HitTime<=.020001) return 0;
            if (j+1<notes.Count && notes[j].HitTime-notes[j-1].HitTime<.22 &&
                notes[j+1].HitTime-notes[j].HitTime<=.020001) return 0;
            // Keep dense chains and connected rolls free to switch hands.
            if (start>2 && notes[start].HitTime-notes[start-1].HitTime<.165 &&
                notes[start-1].HitTime-notes[start-2].HitTime<.079) return 0;
            if (j+1<notes.Count && notes[j].HitTime-notes[j-1].HitTime<.097 &&
                notes[j+1].HitTime-notes[j].HitTime<.079) return 0;
            return j-start;
        }

        public static int Apply(IList<Note> notes, double mergeMs, bool holdChains, int maxLanes, bool preserveRolls=false)
        {
            return Apply(notes,mergeMs,holdChains,maxLanes,preserveRolls,true);
        }

        internal static int Apply(IList<Note> notes, double mergeMs, bool holdChains, int maxLanes,
            bool preserveRolls, bool beatPriority, bool limitSpan=false)
        {
            double windowSec = mergeMs / 1000.0;
            if (notes == null || notes.Count <= 2 || double.IsNaN(windowSec) || double.IsInfinity(windowSec) || windowSec <= 0.0)
            {
                return 0;
            }
            int cap = KeyLayout.NormalizeLaneCount(maxLanes);
            int count = notes.Count;

            double[] origTimes = new double[count];
            for (int i = 0; i < count; i++) origTimes[i] = notes[i].HitTime;

            int mergedCount = 0;
            int idx = 1;
            while (idx < count)
            {
                if (holdChains && notes[idx].HoldSeconds > 0.0)
                {
                    idx++;
                    continue;
                }

                int burst = preserveRolls ? TimedGroup(notes,idx) : 0;
                if(burst>0){idx+=burst;continue;}
                int end = idx + 1;
                double maxInnerGap = 0.0;
                while (end < count && (end - idx) < cap)
                {
                    if (holdChains && notes[end - 1].HoldSeconds > 0.0)
                    {
                        break;
                    }
                    double stepDt = origTimes[end] - origTimes[end - 1];
                    double spanFromHead = origTimes[end] - origTimes[idx];
                    if (stepDt < 0.0 || (limitSpan && spanFromHead > windowSec + RoundOff)) break;

                    if (stepDt <= windowSec + RoundOff && (stepDt <= SameFrameChordSec || spanFromHead <= windowSec * 1.35 + RoundOff))
                    {
                        if (stepDt > maxInnerGap) maxInnerGap = stepDt;
                        end++;
                    }
                    else
                    {
                        break;
                    }
                }

                int clusterSize = end - idx;
                if (clusterSize >= 2)
                {
                    // 全速段等距流保护（仅 3ms 以内同帧叠砖豁免）：防止 3600~6000 BPM 的均匀瀑布流被误合并为双押！
                    bool isUniformStream = false;
                    if (maxInnerGap > SameFrameChordSec)
                    {
                        double gapAfter = (end < count) ? (origTimes[end] - origTimes[end - 1]) : 999.0;
                        double gapBefore = (idx > 1) ? (origTimes[idx] - origTimes[idx - 1]) : 999.0;
                        if (gapAfter < maxInnerGap * 2.05 || gapBefore < maxInnerGap * 1.75)
                        {
                            isUniformStream = true;
                        }
                    }

                    if (!isUniformStream)
                    {
                        double anchor = origTimes[idx];
                        for (int k = idx + 1; k < end; k++)
                        {
                            if (Math.Abs(notes[k].HitTime - anchor) > 1E-09)
                            {
                                Note n = notes[k];
                                n.HitTime = anchor;
                                notes[k] = n;
                                mergedCount++;
                            }
                        }
                        idx = end;
                        continue;
                    }
                }

                idx++;
            }

            if(preserveRolls && beatPriority && maxLanes>=4)
                mergedCount+=AlignRepeatedAccents(notes,origTimes)+AlignLateAccents(notes,origTimes);
            return mergedCount;
        }

        // A late pickup divides a single pulse into 2/3 + 1/3. Group it
        // with the following beat only when both sides prove a steady stream.
        private static int AlignLateAccents(IList<Note> notes,double[] t)
        {
            int changes=0;
            for(int i=5;i+6<t.Length;i++){
                double step=t[i+2]-t[i];
                if(step<.082 || step>.110 || Math.Abs((t[i+2]-t[i+1])/step-1.0/3)>.025)continue;
                bool stable=true;
                for(int j=i-4;j<=i+6;j++){
                    if(notes[j].HoldSeconds>0 || notes[j].HitTime!=t[j] ||
                       (j>i-4 && j!=i+1 && j!=i+2 && Math.Abs(t[j]-t[j-1]-step)>.015*step)){
                        stable=false;
                        break;
                    }
                }
                if(!stable)continue;
                Note pickup=notes[i+1];
                pickup.HitTime=t[i+2];
                pickup.LateAccent=true;
                notes[i+1]=pickup;
                changes++;
            }
            return changes;
        }

        // Split pulses in a stable index stream. Count pulses instead of
        // counting notes. A continuous fast roll has no full-step separators.
        private static int AlignRepeatedAccents(IList<Note> notes,double[] t)
        {
            int changes=0;
            for(int a=1;a+3<t.Length;a++){
                double step=t[a+2]-t[a];
                if(step<.079 || step>.110 || (a>1 && t[a]-t[a-1]<step*.74) ||
                   t[a+1]-t[a]<=SameRowEpsilon || t[a+1]-t[a]>.515*step)continue;
                int last=a-1, hits=0, pulses=0, idle=0;
                bool hasSplit=false;
                bool threePulseRoll=step>=.100-1e-6;
                for(int i=a;i+1<t.Length;){
                    if(notes[i].HoldSeconds>0 || notes[i+1].HoldSeconds>0 ||
                       (i>1 && notes[i-1].HoldSeconds>0))break;
                    double delta=t[i+1]-t[i];
                    if(Math.Abs(delta-step)<.022*step){
                        if(++idle>6)break;
                        i++;
                    }else{
                        if(delta<=SameRowEpsilon || delta>.515*step || (hits>0 && idle==0))break;
                        bool landing=i+2>=t.Length || t[i+2]-t[i]>step*1.3;
                        if(!landing && (Math.Abs(t[i+2]-t[i]-step)>.022*step ||
                            (i+3<t.Length && t[i+3]-t[i+2]<.74*step)))break;
                        if(delta>.020001)hasSplit=true;
                        if((hits>0 && idle!=2) || Math.Abs(delta-.5*step)>.032*step)threePulseRoll=false;
                        hits++;last=i;idle=0;
                        if(landing)break;
                        i+=2;
                    }
                    pulses++;
                }
                if(!hasSplit || (hits>=3 && threePulseRoll))continue;
                if(hits<3 || pulses<6){
                    // A single quick extra is safe only inside an otherwise
                    // uninterrupted grid, never at a roll entry or on a hold.
                    if(hits!=1 || a<5 || a+6>=t.Length || t[a+1]-t[a]>.36*step)continue;
                    bool steady=true;
                    for(int j=a-4;j<=a+6;j++){
                        if(notes[j].HoldSeconds>0 || (j!=a-4 && j!=a+1 && j!=a+2 &&
                            Math.Abs(t[j]-t[j-1]-step)>.022*step))steady=false;
                    }
                    if(!steady)continue;
                }
                for(int j=a;j<=last;j++){
                    if(t[j+1]-t[j]>.515*step)continue;
                    var stroke=notes[j+1];
                    stroke.PulseAccent=true;
                    if(Math.Abs(stroke.HitTime-t[j])>RoundOff){
                        stroke.HitTime=t[j];
                        changes++;
                    }
                    notes[j+1]=stroke;
                    j++;
                }
                a=last+1;
            }
            return changes;
        }

        public static int EnforceConstraints(IList<Note> notes, int laneCount, bool holdSupport, out int holdTailsFixed)
        {
            holdTailsFixed = 0;
            if (notes == null || notes.Count == 0)
            {
                return 0;
            }
            int lanes = KeyLayout.NormalizeLaneCount(laneCount);
            int count = notes.Count;

            for (int i = 0; i < count; i++)
            {
                if (notes[i].Lane < 0 || notes[i].Lane >= lanes)
                {
                    Note n = notes[i];
                    n.Lane = ((n.Lane % lanes) + lanes) % lanes;
                    notes[i] = n;
                }
            }

            bool[] isHoldTail = new bool[count];
            if (holdSupport)
            {
                for (int i = 1; i + 1 < count; i++)
                {
                    if (notes[i].HoldSeconds > 0.0)
                    {
                        isHoldTail[i + 1] = true;
                        if (notes[i + 1].Lane != notes[i].Lane)
                        {
                            Note tail = notes[i + 1];
                            tail.Lane = notes[i].Lane;
                            notes[i + 1] = tail;
                            holdTailsFixed++;
                        }
                    }
                }
            }

            double[] holdUntil = new double[lanes];
            double[] lastRowUsedAt = new double[lanes];
            for (int l = 0; l < lanes; l++)
            {
                holdUntil[l] = double.NegativeInfinity;
                lastRowUsedAt[l] = double.NegativeInfinity;
            }

            int deconflicted = 0;
            int idx = (count > 1) ? 1 : 0;
            while (idx < count)
            {
                double rowTime = notes[idx].HitTime;
                int end = idx + 1;
                while (end < count && Math.Abs(notes[end].HitTime - rowTime) <= SameRowEpsilon)
                {
                    end++;
                }

                bool[] usedInRow = new bool[lanes];
                for (int k = idx; k < end; k++)
                {
                    if (isHoldTail[k])
                    {
                        usedInRow[notes[k].Lane] = true;
                    }
                }

                for (int k = idx; k < end; k++)
                {
                    if (isHoldTail[k])
                    {
                        lastRowUsedAt[notes[k].Lane] = rowTime;
                        continue;
                    }
                    int lane = notes[k].Lane;
                    bool blockedByHold = holdSupport && (holdUntil[lane] > rowTime + 0.0015);
                    if (!usedInRow[lane] && !blockedByHold)
                    {
                        usedInRow[lane] = true;
                        lastRowUsedAt[lane] = rowTime;
                    }
                    else
                    {
                        int replacement = PickMainFirstFreeLane(lanes, usedInRow, holdUntil, lastRowUsedAt, rowTime, holdSupport);
                        if (replacement >= 0 && replacement != lane)
                        {
                            Note n = notes[k];
                            n.Lane = replacement;
                            notes[k] = n;
                            if (holdSupport && n.HoldSeconds > 0.0 && k + 1 < count)
                            {
                                Note tail = notes[k + 1];
                                tail.Lane = replacement;
                                notes[k + 1] = tail;
                            }
                            usedInRow[replacement] = true;
                            lastRowUsedAt[replacement] = rowTime;
                            deconflicted++;
                        }
                        else
                        {
                            usedInRow[lane] = true;
                            lastRowUsedAt[lane] = rowTime;
                        }
                    }
                }

                if (holdSupport)
                {
                    for (int k = idx; k < end; k++)
                    {
                        if (notes[k].HoldSeconds > 0.0)
                        {
                            double finish = notes[k].HitTime + notes[k].HoldSeconds;
                            int l = notes[k].Lane;
                            if (finish > holdUntil[l]) holdUntil[l] = finish;
                        }
                    }
                }

                idx = end;
            }

            return deconflicted;
        }

        /// <summary>
        /// 冲突兜底选轨：优先从核心 4 主指（D,F,J,K）中选最空闲轨道，绝不轻易把冲突音扔到外侧副指！
        /// </summary>
        private static int PickMainFirstFreeLane(
            int lanes,
            bool[] usedInRow,
            double[] holdUntil,
            double[] lastRowUsedAt,
            double rowTime,
            bool holdSupport)
        {
            int handKeys = lanes / 2;
            for (int pass = 0; pass < 2; pass++)
            {
                bool ignoreHold = (pass == 1);
                // 先搜核心主指 (slot 1..2)，再搜副指 (slot 3..handKeys)
                for (int tier = 0; tier < 2; tier++)
                {
                    int minSlot = (tier == 0) ? 1 : 3;
                    int maxSlot = (tier == 0) ? Math.Min(2, handKeys) : handKeys;
                    int bestLane = -1;
                    double bestIdle = -1.0;
                    for (int s = minSlot; s <= maxSlot; s++)
                    {
                        int rl = KeyLayout.SlotToLane(true, s, lanes);
                        if (!usedInRow[rl] && (ignoreHold || !holdSupport || holdUntil[rl] <= rowTime + 0.0015))
                        {
                            double idle = rowTime - lastRowUsedAt[rl];
                            if (idle > bestIdle) { bestIdle = idle; bestLane = rl; }
                        }
                        int ll = KeyLayout.SlotToLane(false, s, lanes);
                        if (!usedInRow[ll] && (ignoreHold || !holdSupport || holdUntil[ll] <= rowTime + 0.0015))
                        {
                            double idle = rowTime - lastRowUsedAt[ll];
                            if (idle > bestIdle) { bestIdle = idle; bestLane = ll; }
                        }
                    }
                    if (bestLane >= 0) return bestLane;
                }
            }
            return 0;
        }
    }
}









