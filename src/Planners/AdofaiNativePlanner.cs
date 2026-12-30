using System;
using System.Collections.Generic;
using System.Text;

namespace LaneReaderV2
{
    /// <summary>
    /// 冰与火之舞 拍子优先 · Sharky/Jipper 惯用手正统指法引擎 (v3.4.4)：
    ///
    /// 核心人体工学铁律：
    /// 1. 【定拍单双压锁惯用手 + 起手式双压必落惯用手（默认右手 J+K）】：
    ///    - 将双押按上下文分为三类：
    ///      (a) 定拍单点夹双压 / 孤立双压 / 慢中速双押梯子 -> 100% 锁死惯用手双压 (J+K)；
    ///      (b) 高速连续双押海的第 1 颗「起手式双压」 -> 100% 锁死惯用手双压 (J+K) 起手；
    ///      (c) 仅在真正的高速连续双押海（连续双押间隔 &lt; 单手双押上限）或变拍极端碰撞时，才允许换手使用副手双压 (D+F)！
    ///    - DP 动作空间正式引入「副手中指垫拍 (ActOff2，默认左手 D)」：
    ///      遇到定拍偶数个单音夹双压（如 `双 - 单 - 单 - 双`）或起手双压前奇偶受阻时，自动排出高阶标准解法
    ///      `[JK] -> F -> D -> [JK]`（外轮 `D -> F -> [JK]`），零左手双压、零同键连击、周期 100% 恒定！
    /// 2. 【彻底消灭不规则单点（零抽风 J->J / 零左手连点 F->F / 零跨段同键撞车）】：
    ///    - 禁止在连贯单音交互中为凑强拍强行插一次 J->J（强拍回正仅靠全局前瞻起手、停顿重启或三连/垫拍消化）；
    ///    - 即使跨越常规停顿（&lt; 450ms），也严禁左手无故连点 F->F；
    ///    - 跨段边界（DP <-> 三连/马蹄/高速轮指）启用硬物理防撞，杜绝 41ms 同键连击；
    ///    - 极短滑音（&lt; 45ms）受子句保护，绝不被劈成跨手单颗。
    /// 3. 【拍子优先 + 经典解法库 + Jipper 4主指核心】：
    ///    - 原生精确拍位（4/4 强-弱-次强-弱）锚定、三连拍头 `JK-F`、纯马蹄二连单手切、五连 `3+2`、2/3/4 押零副指。
    /// </summary>
    public static partial class AdofaiNativePlanner
    {
        public struct Result
        {
            public int[] Counts;
            public int Chords;
            public int Switches;
            public int DownbeatsTotal;
            public int DownbeatsOnDominant;
            public int TripletGroups;
            public int GallopPairs;
            public int OffHandPadCount;
            public string Summary;
        }

        private const double SameRowEpsilon = 0.0004;
        private const double InfCost = 1e12;

        // 段落分类
        private const int SegDp = 0;
        private const int SegTripletAnchor = 1;
        private const int SegMicroGallop = 2;
        private const int SegFastRoll = 3;

        // 双押语境角色分类
        private const int ChordRoleNone = 0;
        private const int ChordRoleIsolatedOrMixed = 1; // 定拍单点夹双压 / 孤立双压 / 慢梯子 -> 严锁右手 J+K
        private const int ChordRoleChainStart = 2;      // 高速连续双押海的第 1 颗起手式双压 -> 严锁右手 J+K 起手
        private const int ChordRoleChainFollow = 3;     // 高速连续双押海的后续连发双押 -> 允许 JK <-> DF 换手交替

        // 全局 DP 动作状态空间（主手/副手镜像无关，自动随 DominantRight 映射左右手）
        private const int ActDom1 = 0;     // 惯用手食指单点 (默认 J，左手镜像 F)
        private const int ActOff1 = 1;     // 非惯用手食指单点 (默认 F，左手镜像 J)
        private const int ActOff2 = 2;     // 非惯用手辅助中指垫拍 (默认 D，左手镜像 K)：专用于 `JK -> F -> D -> JK` 保右手双压！
        private const int ActDomChord = 3; // 惯用手主指双押 (默认 J+K，左手镜像 D+F) / 三押主手偏重
        private const int ActOffChord = 4; // 非惯用手主指双押 (默认 D+F，左手镜像 J+K) / 三押副手偏重
        private const int ActMulti = 5;    // 4押及以上多押
        private const int DpActionCount = 6;

        private struct Cluster
        {
            public int StartIdx;
            public int NoteCount;
            public double Time;
            public double DtPrev;
            public double DtNext;
            public double BeatPos;
            public double BeatStep;
            public int BeatLevel; // 4=小节第1拍强拍, 3=次强拍, 2=普通整拍, 1=半拍, 0=弱细分拍
            public int ChordRole;
            public bool TimedRoll;
            public bool IndexOnly;
            public bool AlternateFromPrevious;
            public bool HasBeatInfo;
            public bool HasHoldTail;
            public bool HasHoldHead;
            public double MaxHoldSec;
        }

        public static Result Assign(
            IList<Note> notes,
            int laneCount,
            bool downshiftLowKey,
            double singleTapMaxBpm,
            double singleHandChordMaxBpm,
            double twoKeyAltMaxBpm,
            double fourKeyRollMaxBpm,
            double sixKeyRollMaxBpm,
            bool outerRoll,
            bool holdSupport,
            Settings cfgForLabels, bool stableEdges=false)
        {
            int lanes = KeyLayout.NormalizeLaneCount(laneCount);
            int maxHandKeys = lanes / 2;

            bool domRight = (cfgForLabels == null) || cfgForLabels.DominantRight;
            bool beatPriority = (cfgForLabels == null) || cfgForLabels.BeatPriority;
            int preset = (cfgForLabels == null) ? 0 : cfgForLabels.FingeringPreset;
            int tripletStyle = (cfgForLabels == null) ? 0 : cfgForLabels.TripletStyle;
            int gallopStyle = (cfgForLabels == null) ? 0 : cfgForLabels.GallopStyle;
            int beatsPerBar = (cfgForLabels == null || cfgForLabels.BeatsPerBar < 2) ? 4 : cfgForLabels.BeatsPerBar;

            double beatWeightScale = !beatPriority ? 0.0 : ((preset == 2) ? 1.45 : 1.0);
            // 预设 0（Sharky/Jipper 拍子优先）与 2（强拍极简）强锁单双混合与起手式为惯用手双压
            bool strictDominantChord = (preset != 1);

            Result result = default(Result);
            result.Counts = new int[lanes];
            if (notes == null || notes.Count == 0)
            {
                result.Summary = "no notes";
                return result;
            }

            int count = notes.Count;
            double sec1K = 60.0 / Math.Max(80.0, singleTapMaxBpm);
            double sec1HChord = 60.0 / Math.Max(120.0, singleHandChordMaxBpm);
            double sec2K = 60.0 / Math.Max(300.0, twoKeyAltMaxBpm);
            double sec4K = 60.0 / Math.Max(twoKeyAltMaxBpm + 80.0, fourKeyRollMaxBpm);
            double sec6K = 60.0 / Math.Max(fourKeyRollMaxBpm + 100.0, sixKeyRollMaxBpm);

            bool[] isHoldTail = new bool[count];
            if (holdSupport)
            {
                for (int i = 1; i + 1 < count; i++)
                {
                    if (notes[i].HoldSeconds > 0.0)
                    {
                        isHoldTail[i + 1] = true;
                    }
                }
            }

            // 首砖（起跑砖）默认落在惯用手食指
            Note n0 = notes[0];
            n0.Lane = KeyLayout.SlotToLane(domRight, 1, lanes);
            notes[0] = n0;
            if (count == 1)
            {
                result.Summary = lanes + "K empty";
                return result;
            }

            List<Cluster> clusters = BuildClusters(notes, isHoldTail, holdSupport, beatsPerBar, sec1HChord, sec2K, strictDominantChord && downshiftLowKey && (cfgForLabels == null || cfgForLabels.MergeRollMs>0) ? maxHandKeys : 0);
            int cCount = clusters.Count;
            // At 9+ minutes Unity float timestamps vary by ~61us. Do not let
            // the first two-index pulse extend the preceding half-step roll.
            // Only the grouping intervals are snapped, never the hit clocks.
            if(stableEdges){
                double eps=Math.Min(.000075,sec2K*.0009);
                for(int i=0;i+1<cCount;){
                    if(!(Math.Abs(clusters[i].DtNext-sec2K)<=eps)){i++;continue;}
                    int a=i;
                    while(i+1<cCount && Math.Abs(clusters[i].DtNext-sec2K)<=eps)i++;
                    // Snap complete runs at the boundary of a sustained double-speed
                    // roll, including the pickup on the other side of the boundary.
                    bool before=a>=6,after=i+6<cCount;
                    for(int j=0;j<6;j++){
                        if(before && Math.Abs(clusters[a-1-j].DtNext*2-sec2K)>.001)before=false;
                        if(after && Math.Abs(clusters[i+j].DtNext*2-sec2K)>.001)after=false;
                    }
                    if(!before && !after)continue;
                    for(int j=a;j<i;j++){
                        Cluster x=clusters[j],y=clusters[j+1];
                        x.DtNext=y.DtPrev=sec2K;
                        clusters[j]=x; clusters[j+1]=y;
                    }
                }
            }

            // 第一步：识别经典题型与高速轮指分段
            int[] segKind = ClassifySegments(
                clusters, downshiftLowKey, sec1K, sec1HChord, sec2K, sec4K,
                tripletStyle, gallopStyle);

            int[] exchangeSlots=downshiftLowKey && strictDominantChord && beatPriority &&
                (cfgForLabels==null || cfgForLabels.MergeRollMs>0) ?
                MarkExchanges(notes,clusters,segKind,sec2K,outerRoll,maxHandKeys) : null;

            // 第二步：顺序协同求解各段落，并在段落边界执行硬防撞 + 跨段前瞻衔接
            double[] lastLaneTime = new double[lanes];
            double[] holdUntil = new double[lanes];
            for (int l = 0; l < lanes; l++)
            {
                lastLaneTime[l] = -100.0;
                holdUntil[l] = -100.0;
            }

            // -1 = 无偏好(新乐句), 0 = 上一拍用了副手, 1 = 上一拍用了主手(惯用手)
            int prevDomHint = -1;
            int prevLaneHint = -1;
            double prevTimeHint = -100.0;

            int k = 0;
            while (k < cCount)
            {
                int kind = segKind[k];
                if(kind==SegExchange || kind==SegMixed){
                    // Match the entry to the preceding gesture, including a short
                    // pair that the fast-roll classifier left outside this segment.
                    if(kind==SegMixed && (k==0 || segKind[k-1]!=SegMixed) && prevDomHint>=0 &&
                       clusters[k].Time-prevTimeHint<Math.Min(.21,sec1K) &&
                       (exchangeSlots[clusters[k].StartIdx]>0)==(prevDomHint==1)){
                        for(int q=k;q<cCount && segKind[q]==SegMixed;q++)
                            for(int n=0;n<clusters[q].NoteCount;n++)
                                exchangeSlots[clusters[q].StartIdx+n]*=-1;
                    }
                    Cluster group=clusters[k++];
                    for(int j=0;j<group.NoteCount;j++){
                        int ix=group.StartIdx+j, slot=exchangeSlots[ix];
                        Note stroke=notes[ix];
                        if(group.TimedRoll){
                            stroke.RollSpacingSec=(float)(notes[group.StartIdx+1].HitTime-group.Time);
                            notes[ix]=stroke;
                        }
                        PlaceSingleFinger(notes,ix,stroke.HitTime,slot>0?domRight:!domRight,Math.Abs(slot),
                            lanes,holdSupport,lastLaneTime,holdUntil);
                        prevLaneHint=notes[ix].Lane;
                        prevDomHint=IsLaneOnHand(prevLaneHint,domRight,lanes)?1:0;
                        prevTimeHint=stroke.HitTime;
                    }
                    continue;
                }
                if (kind == SegTripletAnchor)
                {
                    int runEnd = k;
                    while (runEnd + 1 < cCount && segKind[runEnd + 1] == SegTripletAnchor)
                    {
                        runEnd++;
                    }
                    double dtEntry = clusters[k].Time - prevTimeHint;
                    // 物理底线安全检查：若入口距离前一颗极短(< sec1K * 0.92)且前一颗正好落在惯用手，
                    // 则自动退回平滑轮指避免 41ms 同键撞车！
                    if (prevDomHint == 1 && dtEntry < sec1K * 0.92)
                    {
                        bool nextPreferDom = false;
                        AssignSegmentedFastStream(
                            notes, clusters, k, runEnd,
                            lanes, maxHandKeys, domRight, downshiftLowKey,
                            sec4K, sec6K, outerRoll, holdSupport,
                            beatPriority, tripletStyle, -1,
                            ref nextPreferDom, lastLaneTime, holdUntil);
                    }
                    else
                    {
                        AssignTripletAnchorRun(
                            notes, clusters, k, runEnd,
                            lanes, domRight, outerRoll, holdSupport,
                            lastLaneTime, holdUntil, ref result);
                    }

                    int endIdx = clusters[runEnd].StartIdx;
                    prevLaneHint = notes[endIdx].Lane;
                    prevDomHint = IsLaneOnHand(prevLaneHint, domRight, lanes) ? 1 : 0;
                    prevTimeHint = clusters[runEnd].Time;
                    k = runEnd + 1;
                }
                else if (kind == SegMicroGallop)
                {
                    int runEnd = Math.Min(k + 1, cCount - 1);
                    while (runEnd + 1 < cCount && segKind[runEnd + 1] == SegMicroGallop && (runEnd - k + 1) < 2)
                    {
                        runEnd++;
                    }
                    AssignMicroGallopPair(
                        notes, clusters, k, runEnd,
                        lanes, domRight, outerRoll, holdSupport,
                        sec1K, sec1HChord, prevDomHint, prevTimeHint,
                        lastLaneTime, holdUntil, ref result);

                    int endIdx = clusters[runEnd].StartIdx;
                    prevLaneHint = notes[endIdx].Lane;
                    prevDomHint = IsLaneOnHand(prevLaneHint, domRight, lanes) ? 1 : 0;
                    prevTimeHint = clusters[runEnd].Time;
                    k = runEnd + 1;
                }
                else if (kind == SegFastRoll)
                {
                    int runEnd = k;
                    // 只有真正连续高速(< sec2K)的轮指才合并为同一段；隔着长停顿的两段独立滑音/瀑布必须分开各自做起手与出口前瞻！
                    while (runEnd + 1 < cCount && segKind[runEnd + 1] == SegFastRoll && clusters[runEnd].DtNext < sec2K - 1E-09)
                    {
                        runEnd++;
                    }

                    double dtEntry = clusters[k].Time - prevTimeHint;
                    bool freshEntry = (prevDomHint < 0) || (dtEntry > Math.Max(0.32, sec1K * 1.2));
                    bool nextPreferDom = (prevDomHint == 0) || freshEntry;

                    // 出口前瞻：若本段高速轮指后紧跟「孤立双押 / 起手式双压海 / 强拍正拍」，期望副手收尾(0)，让紧接双压 100% 落右手 J+K！
                    int desiredExitDom = FastStreamDesiredExitDom(clusters, runEnd, sec1HChord, beatPriority);
                    bool flipFirstGroupToAvoidSameKey = false;
                    if (desiredExitDom >= 0)
                    {
                        int gCount = CountSegmentedFastStreamGroups(
                            clusters, k, runEnd, maxHandKeys, downshiftLowKey,
                            sec4K, sec6K, beatPriority, tripletStyle);
                        bool desiredStartDom = (desiredExitDom == 1) ? (gCount % 2 == 1) : (gCount % 2 == 0);
                        bool followedByChord = (runEnd + 1 < cCount && clusters[runEnd + 1].NoteCount == 2 && clusters[runEnd].DtNext < sec1HChord * 1.25);
                        int runLen = runEnd - k + 1;

                        if (followedByChord && !desiredStartDom && prevDomHint == 0 && k > 0 && clusters[k - 1].NoteCount == 1 && dtEntry >= Math.Max(0.060, sec2K * 0.72) && runLen >= 2)
                        {
                            // Sharky/高阶换指接双压：前一颗是左手(如 F)，现在是紧跟双押的滑音/轮指，
                            // 允许左手起手以把随后的双押 100% 留给右手 J+K，若首音与前一键同键则顺手反转首组起手键（如 F -> D-F -> JK）零同键连击！
                            nextPreferDom = false;
                            flipFirstGroupToAvoidSameKey = true;
                        }
                        else
                        {
                            // 常规物理防撞 + 严禁左手连点：若前一颗是左手，480ms 内不允许为普通拍子翻成左手起手制造 F -> F
                            bool conflictsPrev = (prevDomHint >= 0) && ((prevDomHint == 1) == desiredStartDom)
                                && ((prevDomHint == 0 && dtEntry < 0.48) || dtEntry < sec1K - 1E-09);
                            if (!conflictsPrev)
                            {
                                nextPreferDom = desiredStartDom;
                            }
                        }
                    }

                    AssignSegmentedFastStream(
                        notes, clusters, k, runEnd,
                        lanes, maxHandKeys, domRight, downshiftLowKey,
                        sec4K, sec6K, outerRoll, holdSupport,
                        beatPriority, tripletStyle,
                        flipFirstGroupToAvoidSameKey ? prevLaneHint : -1,
                        ref nextPreferDom, lastLaneTime, holdUntil);

                    int endNoteIdx = clusters[runEnd].StartIdx;
                    prevLaneHint = notes[endNoteIdx].Lane;
                    prevDomHint = IsLaneOnHand(prevLaneHint, domRight, lanes) ? 1 : 0;
                    prevTimeHint = clusters[runEnd].Time;
                    k = runEnd + 1;
                }
                else
                {
                    int segEnd = k;
                    while (segEnd + 1 < cCount && segKind[segEnd + 1] == SegDp)
                    {
                        segEnd++;
                    }

                    // 跨段前瞻：将下一段（三连/马蹄/高速轮指）的入口手别要求传递给 DP 终点（硬防撞级！）
                    int nextEntryDomPref = -1;
                    double nextEntryDt = 999.0;
                    bool nextEntryHardLock = false;
                    if (segEnd + 1 < cCount)
                    {
                        int nk = segEnd + 1;
                        nextEntryDt = clusters[segEnd].DtNext;
                        if (segKind[nk] == SegTripletAnchor)
                        {
                            nextEntryDomPref = 1;
                            nextEntryHardLock = true;
                        }
                        else if (segKind[nk] == SegMicroGallop)
                        {
                            int gEnd = Math.Min(nk + 1, cCount - 1);
                            bool followedByChord = (gEnd + 1 < cCount && clusters[gEnd + 1].NoteCount == 2 && clusters[gEnd].DtNext < sec1HChord * 0.96);
                            nextEntryDomPref = followedByChord ? 0 : 1;
                        }
                        else if (segKind[nk] == SegFastRoll)
                        {
                            int nextRunEnd = nk;
                            while (nextRunEnd + 1 < cCount && segKind[nextRunEnd + 1] == SegFastRoll && clusters[nextRunEnd].DtNext < sec2K - 1E-09)
                            {
                                nextRunEnd++;
                            }
                            int nextDesiredExit = FastStreamDesiredExitDom(clusters, nextRunEnd, sec1HChord, beatPriority);
                            if (nextDesiredExit >= 0)
                            {
                                int gCount = CountSegmentedFastStreamGroups(
                                    clusters, nk, nextRunEnd, maxHandKeys, downshiftLowKey,
                                    sec4K, sec6K, beatPriority, tripletStyle);
                                bool desiredNextStartDom = (nextDesiredExit == 1) ? (gCount % 2 == 1) : (gCount % 2 == 0);
                                nextEntryDomPref = desiredNextStartDom ? 1 : 0;
                                // 轮指后若紧跟双押（孤立/定拍/起手式双押），启用中强引导(+22 < 入口防撞30)，既能驱动前序预换手又不引发夹心单音撞车！
                                nextEntryHardLock = (nextRunEnd + 1 < cCount && clusters[nextRunEnd + 1].NoteCount == 2);
                            }
                        }
                    }

                    SolveRhythmicAndChordSegmentDP(
                        notes, clusters, k, segEnd,
                        lanes, maxHandKeys, domRight, downshiftLowKey,
                        beatWeightScale, strictDominantChord, gallopStyle,
                        sec1K, sec1HChord, sec2K, outerRoll, holdSupport, isHoldTail,
                        prevDomHint, prevLaneHint, prevTimeHint,
                        nextEntryDomPref, nextEntryDt, nextEntryHardLock,
                        lastLaneTime, holdUntil, ref result);

                    int lastIdx = clusters[segEnd].StartIdx;
                    prevLaneHint = notes[lastIdx].Lane;
                    prevDomHint = IsLaneOnHand(prevLaneHint, domRight, lanes) ? 1 : 0;
                    prevTimeHint = clusters[segEnd].Time;
                    k = segEnd + 1;
                }
            }

            if (downshiftLowKey) FitChordRolls(notes, clusters, segKind, lanes, sec2K, outerRoll);

            if (downshiftLowKey)
                RefineTransitions(notes, clusters, segKind, lanes, domRight, outerRoll, sec2K, sec4K, sec6K);
            if(downshiftLowKey && strictDominantChord && beatPriority && (cfgForLabels==null || cfgForLabels.MergeRollMs>0)){
                StabilizePulses(notes,clusters,segKind,lanes,domRight,sec2K);
                FitPulseBridges(notes,clusters,lanes,outerRoll,stableEdges,sec1K);
                FitDoubleBursts(notes,clusters,lanes,domRight,outerRoll);
            }
            if(downshiftLowKey)LimitIndexRuns(notes,clusters,lanes,sec2K,outerRoll);
            // 汇总统计
            int prevHand = -1;
            for (int i = 1; i < count; i++)
            {
                int l = notes[i].Lane;
                result.Counts[l]++;
                if (!isHoldTail[i])
                {
                    int h = (l >= maxHandKeys) ? 1 : 0;
                    if (prevHand >= 0 && h != prevHand)
                    {
                        result.Switches++;
                    }
                    prevHand = h;
                }
            }

            for (int ci = 0; ci < cCount; ci++)
            {
                Cluster c = clusters[ci];
                if (!c.HasBeatInfo || c.BeatLevel < 3 || c.HasHoldTail) continue;
                if (c.NoteCount >= 4) continue;
                result.DownbeatsTotal++;
                if (IsClusterDominant(notes, c, domRight, lanes))
                {
                    result.DownbeatsOnDominant++;
                }
            }

            StringBuilder dist = new StringBuilder();
            for (int l = 0; l < lanes; l++)
            {
                if (l > 0) dist.Append(' ');
                dist.Append(KeyLayout.KeyLabel(l, lanes, cfgForLabels)).Append('=').Append(result.Counts[l]);
            }

            string beatStat = (result.DownbeatsTotal > 0)
                ? string.Format(", 强拍主手={0:P0}", (double)result.DownbeatsOnDominant / result.DownbeatsTotal)
                : "";
            string solverStat = (result.TripletGroups > 0 || result.GallopPairs > 0 || result.OffHandPadCount > 0)
                ? string.Format(", 三连={0}, 马蹄={1}, 垫拍={2}", result.TripletGroups, result.GallopPairs, result.OffHandPadCount)
                : "";

            result.Summary = string.Format("v3.4.4 {0}K ({1}/{2}{3}), [{4}], chords={5}, switches={6}{7}{8}",
                lanes,
                domRight ? "右手惯用" : "左手惯用",
                outerRoll ? "外轮" : "内轮",
                beatPriority ? ", 拍子优先" : "",
                dist.ToString(), result.Chords, result.Switches, beatStat, solverStat);
            return result;
        }

        // A short roll can be boxed in by two chords. Once both chord hands
        // are known, try whole groups in the preferred direction. Never edit
        // the chords or any part of an index stream or a hold.
        private static void FitChordRolls(IList<Note> notes, List<Cluster> rows,
            int[] kind, int lanes, double sec2K, bool outer)
        {
            int[] trial = new int[4];
            int[] best = new int[4];
            double recovery = Math.Min(.090, sec2K * 1.1);
            for (int a = 0; a < rows.Count; a++)
            {
                if (kind[a] != SegFastRoll) continue;
                int b = a;
                while (b+1 < rows.Count && kind[b+1] == SegFastRoll && rows[b].DtNext < sec2K) b++;
                int start = a;
                a = b;
                if (start>0 && rows[start-1].NoteCount>=2)
                    for (int width = Math.Min(4,b-start+1); width>=2; width--)
                        FitRollEdge(notes, rows, start, start+width-1, lanes, outer, recovery, trial, best);
                if (b+1<rows.Count && rows[b+1].NoteCount>=2)
                    for (int width = Math.Min(4,b-start+1); width>=2; width--)
                        FitRollEdge(notes, rows, b-width+1, b, lanes, outer, recovery, trial, best);
            }
            // Resolve an even chain ending between quick singles. If changing
            // the second chord would reuse an index on the next single, finish
            // that hand's inward-to-outward motion with its ring finger.
            if (lanes < 6 || outer) return;
            const double jitterMargin = 0.0015;
            for (int i=1; i+2<rows.Count; i++)
            {
                Cluster prev=rows[i-1], cur=rows[i], tap=rows[i+1], next=rows[i+2];
                if (prev.NoteCount!=2 || cur.NoteCount!=2 || next.NoteCount!=2 ||
                    !IsSingleRollable(tap) || kind[i+1]!=SegDp ||
                    prev.HasHoldHead || prev.HasHoldTail || cur.HasHoldHead || cur.HasHoldTail ||
                    next.HasHoldHead || next.HasHoldTail) continue;
                if (cur.DtPrev>=sec2K-jitterMargin || tap.DtPrev>=sec2K-jitterMargin ||
                    tap.DtNext>=sec2K-jitterMargin || cur.DtPrev+tap.DtPrev<recovery) continue;
                int head=cur.StartIdx;
                bool right = notes[head].Lane >= lanes/2;
                int index=KeyLayout.SlotToLane(right,1,lanes);
                int middle=KeyLayout.SlotToLane(right,2,lanes);
                int lo=Math.Min(index,middle),hi=Math.Max(index,middle);
                if (notes[head].Lane!=lo || notes[head+1].Lane!=hi ||
                    notes[prev.StartIdx].Lane!=lo || notes[prev.StartIdx+1].Lane!=hi ||
                    notes[next.StartIdx].Lane!=lo || notes[next.StartIdx+1].Lane!=hi ||
                    notes[tap.StartIdx].Lane!=lanes-1-index) continue;
                if ((i>=2 && cur.Time-rows[i-2].Time<recovery) ||
                    (i+3<rows.Count && rows[i+3].Time-tap.Time<recovery)) continue;
                Note n1=notes[head], n2=notes[head+1], n3=notes[tap.StartIdx];
                n1.Lane=lanes-1-hi;
                n2.Lane=lanes-1-lo;
                n3.Lane=KeyLayout.SlotToLane(!right,3,lanes);
                notes[head]=n1;
                notes[head+1]=n2;
                notes[tap.StartIdx]=n3;
            }
        }

        private static void FitRollEdge(IList<Note> notes, List<Cluster> rows, int start,
            int b, int lanes, bool outer, double recovery, int[] trial, int[] best)
        {
            int len = b-start+1;
            if (len < 2 || start == 0 || b+1 == rows.Count) return;
            Cluster left = rows[start-1], right = rows[b+1];
            if (left.HasHoldHead || left.HasHoldTail || right.HasHoldHead || right.HasHoldTail) return;
            int first = rows[start].StartIdx;
            int last = rows[b].StartIdx;
            int lo = first, hi = last;
            while (lo > 1 && notes[first].HitTime - notes[lo-1].HitTime < recovery) lo--;
            while (hi+1 < notes.Count && notes[hi+1].HitTime - notes[last].HitTime < recovery) hi++;
            bool clash = false;
            for (int i=first; i<=last; i++)
                for (int j=lo; j<=hi; j++)
                    if ((j<first || j>last) && notes[i].Lane == notes[j].Lane &&
                        Math.Abs(notes[i].HitTime-notes[j].HitTime)<recovery) clash = true;
            if (!clash) return;

            int minCost = int.MaxValue;
            // One group per hand. Allow a middle-finger pickup after
            // a three-key chord that occupied both index fingers.
            for (int hand=0; hand<2; hand++)
            for (int split=1; split<=len; split++)
            for (int skip=0; skip<=(left.NoteCount>=3 ? 1 : 0); skip++)
            {
                int depth = Math.Max(split+skip,len-split);
                if (depth > Math.Min(3,lanes/2)) continue;
                int cost = 6*Math.Max(0,depth-2) + 3*skip + Math.Abs(2*split-len);
                for (int k=0; k<len; k++)
                {
                    bool initial = k<split;
                    int slot = initial ? skip+(outer ? split-k : k+1) : (outer ? len-k : k-split+1);
                    trial[k] = KeyLayout.SlotToLane(initial == (hand==1),slot,lanes);
                    if (trial[k]!=notes[first+k].Lane) cost++;
                    for (int j=lo; j<=hi; j++)
                        if ((j<first || j>last) && notes[j].Lane==trial[k] &&
                            Math.Abs(notes[first+k].HitTime-notes[j].HitTime)<recovery)
                            cost += 100;
                }
                if (cost<100 && cost<minCost)
                {
                    minCost = cost;
                    Array.Copy(trial,best,len);
                }
            }
            if (minCost==int.MaxValue) return;
            for (int k=0;k<len;k++)
            {
                Note n = notes[first+k];
                n.Lane=best[k];
                notes[first+k]=n;
            }
        }

        private static bool IsLaneOnHand(int lane, bool rightHand, int lanes)
        {
            int half = lanes / 2;
            return rightHand ? (lane >= half) : (lane < half);
        }

        private static bool IsClusterDominant(IList<Note> notes, Cluster c, bool domRight, int lanes)
        {
            if (c.NoteCount == 1)
            {
                return IsLaneOnHand(notes[c.StartIdx].Lane, domRight, lanes);
            }
            int domHits = 0;
            for (int p = 0; p < c.NoteCount; p++)
            {
                if (IsLaneOnHand(notes[c.StartIdx + p].Lane, domRight, lanes)) domHits++;
            }
            return domHits * 2 >= c.NoteCount;
        }

        // A beat is a short two-finger stroke, followed by two evenly spaced index taps.
        // Timing is measured from the first note of the pair, not its slightly delayed second note.
        private static bool PairedBeat(List<Cluster> rows, int i, int end, double minStep, out double step)
        {
            step=0;
            if (i+3>end) return false;
            for(int k=0;k<=3;k++){
                Cluster c=rows[i+k];
                if(c.HasHoldHead || c.HasHoldTail || (k==0 || k==3 ?
                   (!c.TimedRoll || c.NoteCount!=2) : c.NoteCount!=1))return false;
            }
            step=(rows[i+3].Time-rows[i].Time)/3;
            if(step<minStep-1e-6 || step>.22)return false;
            // Paired accents can remain in time while either index tap swings.
            // Keep the slower interval on alternating hands, not two padding fingers.
            double d1=rows[i+1].Time-rows[i].Time;
            double d2=rows[i+2].Time-rows[i+1].Time;
            double d3=rows[i+3].Time-rows[i+2].Time;
            if(Math.Min(d1,Math.Min(d2,d3))>=Math.Max(minStep,.095)-1e-6 &&
                Math.Abs(d1-step)<step*.08 && Math.Abs(d2-step)<step*.28 &&
                Math.Abs(d3-step)<step*.28)return true;
            for(int k=1;k<=3;k++)
                if(Math.Abs(rows[i+k].Time-rows[i+k-1].Time-step)>step*.065)return false;
            return true;
        }

        // A rapid roll can end on the first pair. Protect its original times and include
        // it only when two more full beats confirm the pattern beyond the roll.
        private static void JoinPairedPickup(List<Cluster> rows, double minStep)
        {
            for(int i=1;i+10<rows.Count;i++){
                Cluster a=rows[i], b=rows[i+1];
                if(a.NoteCount!=1 || b.NoteCount!=1 || a.HasHoldHead || a.HasHoldTail ||
                   b.HasHoldHead || b.HasHoldTail || a.Time-rows[i-1].Time>=minStep ||
                   b.Time-a.Time<=SameRowEpsilon || b.Time-a.Time>.020001)continue;
                double step, next;
                if(!PairedBeat(rows,i+4,rows.Count-1,minStep,out step) ||
                   !PairedBeat(rows,i+7,rows.Count-1,minStep,out next) || Math.Abs(next-step)>step*.065)continue;
                bool match=true;
                for(int k=1;k<=3;k++){
                    Cluster r=rows[i+1+k];
                    if((k<3 && (r.NoteCount!=1 || r.HasHoldHead || r.HasHoldTail)) ||
                       Math.Abs(r.Time-a.Time-k*step)>step*.065)match=false;
                }
                if(!match)continue;
                a.NoteCount=2; a.TimedRoll=true;
                rows[i]=a; rows.RemoveAt(i+1);
            }
        }

        private static List<Cluster> BuildClusters(
            IList<Note> notes,
            bool[] isHoldTail,
            bool holdSupport,
            int beatsPerBar,
            double sec1HChord, double sec2K, int rollDepth)
        {
            int count = notes.Count;
            bool hasPrecomputedBeats = false;
            int validBeatCount = 0;
            for (int i = 1; i < count; i++)
            {
                if (!double.IsNaN(notes[i].BeatPos) && notes[i].BeatPos > 1E-05)
                {
                    validBeatCount++;
                }
            }
            if (count >= 3 && validBeatCount >= (count - 1) * 0.5)
            {
                hasPrecomputedBeats = true;
            }

            List<Cluster> list = new List<Cluster>(count);
            int idx = 1;
            double fallbackBeatPos = 0.0;
            double prevTime = notes[0].HitTime;

            while (idx < count)
            {
                double t = notes[idx].HitTime;
                int end = idx + 1;
                bool hasTail = isHoldTail[idx];
                bool hasHead = holdSupport && notes[idx].HoldSeconds > 0.0;
                double maxHold = hasHead ? notes[idx].HoldSeconds : 0.0;

                while (end < count && Math.Abs(notes[end].HitTime - t) <= SameRowEpsilon)
                {
                    if (isHoldTail[end]) hasTail = true;
                    if (holdSupport && notes[end].HoldSeconds > 0.0)
                    {
                        hasHead = true;
                        if (notes[end].HoldSeconds > maxHold) maxHold = notes[end].HoldSeconds;
                    }
                    end++;
                }

                int timed = rollDepth>=2 && end==idx+1 ? DoublePressMerge.TimedGroup(notes,idx) : 0;
                if(timed>rollDepth)timed=0;
                if(timed>0)end=idx+timed;
                double beatPos;
                bool hasBeatInfo;
                if (hasPrecomputedBeats && !double.IsNaN(notes[idx].BeatPos))
                {
                    beatPos = notes[idx].BeatPos;
                    hasBeatInfo = true;
                }
                else
                {
                    double dtFromPrev = Math.Max(0.0, t - prevTime);
                    double lbpm = (notes[idx].LocalBpm > 10.0) ? notes[idx].LocalBpm : 0.0;
                    if (lbpm > 0.0)
                    {
                        if (list.Count > 0)
                        {
                            fallbackBeatPos += dtFromPrev * lbpm / 60.0;
                        }
                        beatPos = fallbackBeatPos;
                        hasBeatInfo = true;
                    }
                    else
                    {
                        beatPos = double.NaN;
                        hasBeatInfo = false;
                    }
                }

                Cluster c = default(Cluster);
                c.TimedRoll = timed>0;
                c.StartIdx = idx;
                c.NoteCount = end - idx;
                c.Time = t;
                c.BeatPos = beatPos;
                c.HasBeatInfo = hasBeatInfo;
                c.BeatLevel = hasBeatInfo ? ComputeBeatLevel(beatPos, beatsPerBar) : 0;
                c.HasHoldTail = hasTail;
                c.HasHoldHead = hasHead;
                c.MaxHoldSec = maxHold;
                list.Add(c);

                prevTime = t;
                idx = end;
            }

            if(rollDepth>=2) JoinPairedPickup(list,sec2K);
            // 第一遍填 dtPrev / dtNext / BeatStep
            for (int i = 0; i < list.Count; i++)
            {
                Cluster c = list[i];
                c.DtPrev = (i > 0) ? Math.Max(0.0, c.Time - list[i - 1].Time) : 999.0;
                c.DtNext = (i + 1 < list.Count) ? Math.Max(0.0, list[i + 1].Time - c.Time) : 999.0;
                if (c.HasBeatInfo && i + 1 < list.Count && list[i + 1].HasBeatInfo)
                {
                    c.BeatStep = Math.Max(0.0, list[i + 1].BeatPos - c.BeatPos);
                }
                else if (!double.IsNaN(notes[c.StartIdx].BeatStep) && notes[c.StartIdx].BeatStep > 0.0)
                {
                    c.BeatStep = notes[c.StartIdx].BeatStep;
                }
                else
                {
                    c.BeatStep = 0.0;
                }
                list[i] = c;
            }

            // 第二遍标注双押角色（Sharky 核心规则：区分定拍单双夹杂、起手式双压与高速连发双押海！）
            for (int i = 0; i < list.Count; i++)
            {
                Cluster c = list[i];
                if (c.NoteCount == 2)
                {
                    bool prevIsFastChord = (i > 0) && (list[i - 1].NoteCount >= 2) && (c.DtPrev < sec1HChord - 1E-09);
                    bool nextIsFastChord = (i + 1 < list.Count) && (list[i + 1].NoteCount >= 2) && (c.DtNext < sec1HChord - 1E-09);
                    if (prevIsFastChord)
                    {
                        c.ChordRole = ChordRoleChainFollow;
                    }
                    else if (nextIsFastChord)
                    {
                        c.ChordRole = ChordRoleChainStart;
                    }
                    else
                    {
                        c.ChordRole = ChordRoleIsolatedOrMixed;
                    }
                }
                else
                {
                    c.ChordRole = ChordRoleNone;
                }
                list[i] = c;
            }

            return list;
        }

        private static int ComputeBeatLevel(double beatPos, int beatsPerBar)
        {
            if (double.IsNaN(beatPos) || double.IsInfinity(beatPos)) return 0;
            double nearestInt = Math.Round(beatPos);
            if (Math.Abs(beatPos - nearestInt) <= 0.045)
            {
                int b = (int)nearestInt;
                int mod = ((b % beatsPerBar) + beatsPerBar) % beatsPerBar;
                if (mod == 0) return 4;
                if (beatsPerBar % 2 == 0 && mod == beatsPerBar / 2) return 3;
                return 2;
            }
            double frac = beatPos - Math.Floor(beatPos);
            if (Math.Abs(frac - 0.5) <= 0.045)
            {
                return 1;
            }
            return 0;
        }

        // Protect the two index fingers as a pair. Test physical spacing before
        // meter, so a long 240 x 3 subdivision can still be played at 720.
        // Six gaps span two triplets. Twelve cover larger timestamp jitter.
        private static void MarkIndexStreams(List<Cluster> rows, double sec1K, double sec2K)
        {
            double ceiling = Math.Min(sec1K, 0.165);
            double jitter = Math.Min(0.0015, sec2K * 0.02);
            for (int start = 0; start + 6 < rows.Count; start++)
            {
                Cluster first = rows[start];
                if (first.NoteCount != 1 || first.HasHoldHead || first.HasHoldTail) continue;
                double lo = double.MaxValue, hi = 0;
                for (int end = start + 1; end <= start + 12 && end < rows.Count; end++)
                {
                    Cluster c = rows[end];
                    if (c.NoteCount != 1 || c.HasHoldHead || c.HasHoldTail) break;
                    lo = Math.Min(lo, c.DtPrev);
                    hi = Math.Max(hi, c.DtPrev);
                    if (lo < 0.80 * sec2K - jitter || hi > ceiling + jitter) break;
                    // Consecutive strokes of the same finger are two gaps apart.
                    // A single short gap is safe when its neighbour compensates.
                    if (end > start+1 && c.Time - rows[end-2].Time < 2*sec2K - 2*jitter) break;
                    int gaps = end - start;
                    if (gaps != 6 && gaps != 12) continue;
                    double mean = (c.Time - first.Time) / gaps;
                    // Keep short chord fills free to use their usual padding finger.
                    if (gaps < 12 && mean > sec2K * 1.15) continue;
                    // At 720 the tolerance is 75 microseconds, less than
                    // the 116 microseconds separating 720 from sustained 721.
                    if (mean < sec2K * 0.9991 || mean > ceiling + 1E-09) continue;
                    for (int j = start; j <= end; j++)
                    {
                        Cluster r = rows[j];
                        r.IndexOnly = true;
                        if (j > start) r.AlternateFromPrevious = true;
                        rows[j] = r;
                    }
                    break;
                }
            }
        }

        private static int[] ClassifySegments(
            List<Cluster> clusters,
            bool downshiftLowKey,
            double sec1K,
            double sec1HChord,
            double sec2K,
            double sec4K,
            int tripletStyle,
            int gallopStyle)
        {
            int n = clusters.Count;
            int[] seg = new int[n];
            if (n < 2) return seg;

            if (downshiftLowKey) MarkIndexStreams(clusters, sec1K, sec2K);
            bool[] fastRoll = MarkTrueFastRolls(clusters, sec2K, downshiftLowKey);

            // 若三连音选择「双指交互硬抗 (tripletStyle == 2)」，将中速纯三连放回 DP 交互区
            if (downshiftLowKey && tripletStyle == 2)
            {
                int i = 0;
                while (i + 2 < n)
                {
                    if (fastRoll[i] && IsTripletBeatStep(clusters[i].BeatStep) && clusters[i].DtNext >= sec4K * 1.05)
                    {
                        int end = i;
                        while (end + 1 < n && fastRoll[end + 1] && IsTripletBeatStep(clusters[end].BeatStep) && clusters[end].DtNext >= sec4K * 1.05)
                        {
                            end++;
                        }
                        if (end - i + 1 >= 3)
                        {
                            for (int p = i; p <= end; p++) fastRoll[p] = false;
                        }
                        i = end + 1;
                    }
                    else
                    {
                        i++;
                    }
                }
            }

            // 规则 A：三连音拍头锚定段（仅 tripletStyle == 0 且速度在 4 指三连黄金区间）
            if (downshiftLowKey && tripletStyle == 0)
            {
                int i = 0;
                while (i + 2 < n)
                {
                    if (!IsSingleRollable(clusters[i]) || !IsSingleRollable(clusters[i + 1]) || !IsSingleRollable(clusters[i + 2]))
                    {
                        i++;
                        continue;
                    }
                    double dt0 = clusters[i].DtNext;
                    if (dt0 >= sec2K * 1.15 || dt0 < sec4K * 0.85)
                    {
                        i++;
                        continue;
                    }
                    if (!IsTripletBeatStep(clusters[i].BeatStep))
                    {
                        i++;
                        continue;
                    }

                    int end = i + 2;
                    double minDt = Math.Min(dt0, clusters[i + 1].DtNext);
                    double maxDt = Math.Max(dt0, clusters[i + 1].DtNext);
                    if (maxDt > minDt * 1.22)
                    {
                        i++;
                        continue;
                    }
                    while (end + 1 < n && IsSingleRollable(clusters[end + 1]))
                    {
                        double dNext = clusters[end].DtNext;
                        if (dNext < minDt * 0.82 || dNext > maxDt * 1.22) break;
                        if (!IsTripletBeatStep(clusters[end].BeatStep)) break;
                        if (dNext < minDt) minDt = dNext;
                        if (dNext > maxDt) maxDt = dNext;
                        end++;
                    }

                    int totalLen = end - i + 1;
                    int usableLen = (totalLen / 3) * 3;
                    if (usableLen >= 3 && (!clusters[i].HasBeatInfo || clusters[i].BeatLevel >= 1 || usableLen >= 6))
                    {
                        int tripEnd = i + usableLen - 1;
                        bool safeBoundary = (tripEnd + 1 >= n) || !fastRoll[tripEnd + 1] || (clusters[tripEnd].DtNext > maxDt * 1.22) || (clusters[tripEnd + 1].BeatLevel >= 2);
                        // 入口必须和前一颗没有极短粘连，防止截断 32 分瀑布引发同键撞车
                        bool safeEntry = (i == 0) || (clusters[i].DtPrev >= minDt * 1.35) || (clusters[i].BeatLevel >= 2);
                        if (safeBoundary && safeEntry)
                        {
                            for (int p = i; p <= tripEnd; p++)
                            {
                                seg[p] = SegTripletAnchor;
                                fastRoll[p] = false;
                            }
                            i = tripEnd + 1;
                            continue;
                        }
                    }
                    i++;
                }
            }

            // 规则 B：严格限定「纯马蹄大停顿极短二连单手切」（哒哒 — 明显大停顿 — 哒哒），绝不误伤常规直道折角！
            if (downshiftLowKey && gallopStyle == 0)
            {
                double microMax = Math.Min(0.058, sec2K * 0.72);
                for (int i = 0; i + 1 < n; i++)
                {
                    if (seg[i] != SegDp || seg[i + 1] != SegDp) continue;
                    if (!IsSingleRollable(clusters[i]) || !IsSingleRollable(clusters[i + 1])) continue;

                    double dtInner = clusters[i].DtNext;
                    if (dtInner >= microMax || dtInner <= 0.001) continue;

                    double dtBefore = clusters[i].DtPrev;
                    double dtAfter = clusters[i + 1].DtNext;
                    // 前后都必须是真正的大停顿（>= 3 倍二连时长且 >= 1.05 * sec1K），才算纯马蹄单手一刮！
                    bool isolatedGallop = (dtBefore >= Math.Max(dtInner * 3.0, sec1K * 1.05))
                                       && (dtAfter >= Math.Max(dtInner * 3.0, sec1K * 1.05));
                    bool prevInRoll = (i > 0 && fastRoll[i - 1] && dtBefore < sec1K);
                    bool nextInRoll = (i + 2 < n && fastRoll[i + 2] && dtAfter < sec1K);

                    if (isolatedGallop && !prevInRoll && !nextInRoll)
                    {
                        seg[i] = SegMicroGallop;
                        seg[i + 1] = SegMicroGallop;
                        fastRoll[i] = false;
                        fastRoll[i + 1] = false;
                        i++;
                    }
                }
            }

            for (int i = 0; i < n; i++)
            {
                if (seg[i] == SegDp && fastRoll[i])
                {
                    seg[i] = SegFastRoll;
                }
            }

            // 清理孤立单颗 SegFastRoll（两侧间隔均 >= sec2K 或邻段非 SegFastRoll）：单颗音符不构成轮指，交回 DP 统一前瞻求解！
            for (int i = 0; i < n; i++)
            {
                if (seg[i] != SegFastRoll) continue;
                bool linkPrev = (i > 0 && seg[i - 1] == SegFastRoll && clusters[i - 1].DtNext < sec2K - 1E-09);
                bool linkNext = (i + 1 < n && seg[i + 1] == SegFastRoll && clusters[i].DtNext < sec2K - 1E-09);
                if (!linkPrev && !linkNext)
                {
                    seg[i] = SegDp;
                }
            }

            return seg;
        }

        private static bool IsTripletBeatStep(double beatStep)
        {
            if (beatStep <= 0.0) return false;
            return Math.Abs(beatStep - (1.0 / 3.0)) <= 0.045
                || Math.Abs(beatStep - (1.0 / 6.0)) <= 0.025
                || Math.Abs(beatStep - (2.0 / 3.0)) <= 0.050;
        }

        private static bool[] MarkTrueFastRolls(List<Cluster> clusters, double sec2K, bool downshiftLowKey)
        {
            int n = clusters.Count;
            bool[] roll = new bool[n];
            if (n < 2) return roll;

            double twoFingerPeriod = sec2K * 2.0;
            double microFlickSec = Math.Min(0.040, sec2K * 0.55);

            if (!downshiftLowKey)
            {
                for (int i = 0; i + 1 < n; i++)
                {
                    if (IsSingleRollable(clusters[i]) && IsSingleRollable(clusters[i + 1]) && clusters[i].DtNext < sec2K - 1E-09)
                    {
                        roll[i] = true;
                        roll[i + 1] = true;
                    }
                }
                return roll;
            }

            // 规则 1：任意连续 3 颗单音，两步之和 < 2*sec2K 且两步都快于 sec2K * 1.12 -> 2 指超载必进轮指
            for (int i = 1; i + 1 < n; i++)
            {
                if (!IsSingleRollable(clusters[i - 1]) || !IsSingleRollable(clusters[i]) || !IsSingleRollable(clusters[i + 1]))
                {
                    continue;
                }
                double dt1 = clusters[i - 1].DtNext;
                double dt2 = clusters[i].DtNext;
                if ((dt1 + dt2) < twoFingerPeriod - 1E-09 && dt1 < sec2K * 1.12 && dt2 < sec2K * 1.12)
                {
                    roll[i - 1] = true;
                    roll[i] = true;
                    roll[i + 1] = true;
                }
            }

            // 规则 2：极短单步二连滑音（<40ms）
            for (int i = 0; i + 1 < n; i++)
            {
                if (!IsSingleRollable(clusters[i]) || !IsSingleRollable(clusters[i + 1])) continue;
                if (clusters[i].DtNext < microFlickSec)
                {
                    roll[i] = true;
                    roll[i + 1] = true;
                }
            }

            // 规则 3：紧贴轮指邻居且 < sec2K 的单音纳入完整轮指串
            bool changed = true;
            while (changed)
            {
                changed = false;
                for (int i = 0; i + 1 < n; i++)
                {
                    if (IsSingleRollable(clusters[i]) && IsSingleRollable(clusters[i + 1]) && clusters[i].DtNext < sec2K - 1E-09)
                    {
                        if (roll[i] && !roll[i + 1]) { roll[i + 1] = true; changed = true; }
                        else if (!roll[i] && roll[i + 1]) { roll[i] = true; changed = true; }
                    }
                }
            }

            return roll;
        }

        private static bool IsSingleRollable(Cluster c)
        {
            return !c.IndexOnly && c.NoteCount == 1 && !c.HasHoldTail && !c.HasHoldHead;
        }

        private static void AssignTripletAnchorRun(
            IList<Note> notes,
            List<Cluster> clusters,
            int start,
            int end,
            int lanes,
            bool domRight,
            bool outerRoll,
            bool holdSupport,
            double[] lastLaneTime,
            double[] holdUntil,
            ref Result result)
        {
            int pos = start;
            while (pos <= end)
            {
                int rem = end - pos + 1;
                if (rem >= 3)
                {
                    int slot1 = outerRoll ? 2 : 1;
                    int slot2 = outerRoll ? 1 : 2;
                    PlaceSingleFinger(notes, clusters[pos].StartIdx, clusters[pos].Time, domRight, slot1, lanes, holdSupport, lastLaneTime, holdUntil);
                    PlaceSingleFinger(notes, clusters[pos + 1].StartIdx, clusters[pos + 1].Time, domRight, slot2, lanes, holdSupport, lastLaneTime, holdUntil);
                    PlaceSingleFinger(notes, clusters[pos + 2].StartIdx, clusters[pos + 2].Time, !domRight, 1, lanes, holdSupport, lastLaneTime, holdUntil);
                    result.TripletGroups++;
                    pos += 3;
                }
                else
                {
                    PlaceSingleFinger(notes, clusters[pos].StartIdx, clusters[pos].Time, domRight, 1, lanes, holdSupport, lastLaneTime, holdUntil);
                    pos++;
                }
            }
        }

        private static void AssignMicroGallopPair(
            IList<Note> notes,
            List<Cluster> clusters,
            int start,
            int end,
            int lanes,
            bool domRight,
            bool outerRoll,
            bool holdSupport,
            double sec1K,
            double sec1HChord,
            int prevDomHint,
            double prevTimeHint,
            double[] lastLaneTime,
            double[] holdUntil,
            ref Result result)
        {
            double dtEntry = clusters[start].Time - prevTimeHint;
            bool followedByChord = (end + 1 < clusters.Count)
                && clusters[end + 1].NoteCount == 2
                && clusters[end].DtNext < sec1HChord * 0.96;
            bool tightPrevDom = (prevDomHint == 1 && dtEntry < sec1K * 0.92);

            bool useHandRight = (followedByChord || tightPrevDom) ? !domRight : domRight;

            int count = end - start + 1;
            if (count == 2)
            {
                int slot1 = outerRoll ? 2 : 1;
                int slot2 = outerRoll ? 1 : 2;
                PlaceSingleFinger(notes, clusters[start].StartIdx, clusters[start].Time, useHandRight, slot1, lanes, holdSupport, lastLaneTime, holdUntil);
                PlaceSingleFinger(notes, clusters[end].StartIdx, clusters[end].Time, useHandRight, slot2, lanes, holdSupport, lastLaneTime, holdUntil);
                result.GallopPairs++;
            }
            else
            {
                PlaceSingleFinger(notes, clusters[start].StartIdx, clusters[start].Time, useHandRight, 1, lanes, holdSupport, lastLaneTime, holdUntil);
            }
        }

        /// <summary>
        /// Sharky/Jipper 拍子优先全局前瞻 Viterbi DP 求解器（6 状态，含副手中指垫拍 ActOff2）：
        /// · 保证定拍单点夹双压 100% 右手双压（偶数单音自动走 `JK -> F -> D -> JK`，外轮 `D -> F -> JK`）；
        /// · 保证高速双押海起手式 100% 右手 J+K 起手；
        /// · 彻底封杀交互中不规则单点 J->J 抽风与停顿后左手连点 F->F！
        /// </summary>
        private static void SolveRhythmicAndChordSegmentDP(
            IList<Note> notes,
            List<Cluster> clusters,
            int segStart,
            int segEnd,
            int lanes,
            int maxHandKeys,
            bool domRight,
            bool downshiftLowKey,
            double beatWeightScale,
            bool strictDominantChord,
            int gallopStyle,
            double sec1K,
            double sec1HChord,
            double sec2K,
            bool outerRoll,
            bool holdSupport,
            bool[] isHoldTail,
            int prevDomHint,
            int prevLaneHint,
            double prevTimeHint,
            int nextEntryDomPref,
            double nextEntryDt,
            bool nextEntryHardLock,
            double[] lastLaneTime,
            double[] holdUntil,
            ref Result result)
        {
            int len = segEnd - segStart + 1;
            // Match regular chord-to-chord cells before local beat costs can flip the phase.
            int[] cycle = new int[len]; // action + 1, zero outside confirmed repeats
            int[] motif = new int[len]; // zero = free, otherwise action + 1
            if (strictDominantChord && beatWeightScale > 0 && maxHandKeys >= 2)
            {
                // Confirm four consecutive eighth notes before overriding slow single taps.
                for (int q = segStart; q + 3 <= segEnd; q++)
                {
                    bool eighths = true;
                    for (int j = q; j <= q + 3; j++)
                    {
                        Cluster x = clusters[j];
                        if (!x.HasBeatInfo || x.NoteCount != 1 || x.HasHoldHead || x.HasHoldTail ||
                            Math.Abs(x.BeatPos * 2 - Math.Round(x.BeatPos * 2)) > 0.035 ||
                            (j > q && (Math.Abs(x.BeatPos - clusters[j-1].BeatPos - 0.5) > 0.02 ||
                            x.DtPrev > Math.Min(0.27, sec1K * 1.5) || x.DtPrev < sec2K - 1e-9)))
                        { eighths = false; break; }
                    }
                    if (!eighths) continue;
                    for (int j = q; j <= q + 3; j++)
                        motif[j - segStart] = clusters[j].BeatLevel >= 2 ? ActDom1 + 1 : ActOff1 + 1;
                }
                // Alternate the whole gesture, so neither hand plays two slow padding taps.
                for(int a=segStart;a+6<=segEnd;a++){
                    double step, other;
                    if(!PairedBeat(clusters,a,segEnd,sec2K,out step) ||
                       !PairedBeat(clusters,a+3,segEnd,sec2K,out other) || Math.Abs(step-other)>.065*step)continue;
                    int last=a+6;
                    while(PairedBeat(clusters,last,segEnd,sec2K,out other) && Math.Abs(step-other)<=step*.065)last+=3;
                    for(int j=a;j<=last;j++){
                        bool main=((j-a)&1)==0;
                        bool pair=(j-a)%3==0;
                        cycle[j-segStart]=1+(pair ? (main?ActDomChord:ActOffChord) : (main?ActDom1:ActOff1));
                    }
                    a=last;
                }
                int anchor = -1;
                for (int q = segStart; q <= segEnd; q++)
                {
                    Cluster row = clusters[q];
                    if (row.HasHoldHead || row.HasHoldTail) { anchor = -1; continue; }
                    if (row.NoteCount == 1) continue;
                    if (row.NoteCount != 2 || row.ChordRole != ChordRoleIsolatedOrMixed)
                    { anchor = -1; continue; }
                    int a = anchor;
                    anchor = q;
                    int taps = q - a - 1;
                    if (a < 0 || taps < 1 || taps > 8) continue;
                    double step = (row.Time - clusters[a].Time) / (taps + 1);
                    if (step < sec2K - 1e-9 || step > Math.Min(0.27, sec1K * 1.44)) continue;
                    bool steady = true;
                    for (int j = a + 1; j <= q; j++)
                        if (Math.Abs(clusters[j].DtPrev - step) > step * 0.065)
                            steady = false;
                    if (!steady) continue;
                    motif[a - segStart] = motif[q - segStart] = ActDomChord + 1;
                    for (int j = 1; j <= taps; j++)
                        motif[a + j - segStart] = 1 + ((j % 2 != 0) ? ActOff1 :
                            (j == taps ? ActOff2 : ActDom1));
                }
            }
            if (len <= 0) return;

            double[,] dp = new double[len, DpActionCount];
            int[,] parent = new int[len, DpActionCount];
            double[,] pathLastDom = new double[len, DpActionCount];
            double[,] pathLastOff = new double[len, DpActionCount];

            for (int i = 0; i < len; i++)
            {
                for (int a = 0; a < DpActionCount; a++)
                {
                    dp[i, a] = InfCost;
                    parent[i, a] = -1;
                    pathLastDom[i, a] = -100.0;
                    pathLastOff[i, a] = -100.0;
                }
            }

            bool[] inAltContext = new bool[len];
            for (int i = 0; i < len; i++)
            {
                Cluster c = clusters[segStart + i];
                double dPrev = c.DtPrev;
                double dNext = c.DtNext;
                bool fastNeighbor = (dPrev < sec1K - 1E-09) || (dNext < sec1K - 1E-09);
                bool swingPair = (dPrev < sec1K * 1.55 && dNext < sec1K * 1.55 && (dPrev + dNext) < sec1K * 2.25);
                inAltContext[i] = fastNeighbor || swingPair;
            }

            int domIdxLane = KeyLayout.SlotToLane(domRight, 1, lanes);
            int domMidLane = KeyLayout.SlotToLane(domRight, 2, lanes);
            int offIdxLane = KeyLayout.SlotToLane(!domRight, 1, lanes);
            int offMidLane = KeyLayout.SlotToLane(!domRight, 2, lanes);
            double initDomT = Math.Max(lastLaneTime[domIdxLane], lastLaneTime[domMidLane]);
            double initOffT = Math.Max(lastLaneTime[offIdxLane], lastLaneTime[offMidLane]);

            for (int i = 0; i < len; i++)
            {
                Cluster cur = clusters[segStart + i];
                double t = cur.Time;

                for (int act = 0; act < DpActionCount; act++)
                {
                    if (!IsActionValidForCluster(cur, act, maxHandKeys)) continue;
                    if(notes[cur.StartIdx].LateAccent && cur.NoteCount==2 && cur.DtPrev>=sec2K*.9991){
                        if(act!=ActOffChord)continue;
                    }else if(cycle[i]!=0){
                        if(act+1!=cycle[i])continue;
                    } else if (cur.TimedRoll && act!=ActDomChord)continue;
                    if (cur.IndexOnly && act != ActDom1 && act != ActOff1) continue;
                    // A leisurely single before another single needs no padding finger.
                    if (act == ActOff2 && cur.DtPrev >= sec1K && i+1 < len &&
                        clusters[segStart+i+1].NoteCount == 1 && cur.DtNext >= sec1K) continue;
                    double baseCost = ActionBaseCost(cur, act, inAltContext[i], beatWeightScale, strictDominantChord, gallopStyle);
                    // Compare the two phases without allowing repeated beat bonuses
                    // to overwhelm an adjacent chord or the start of a phrase.
                    if (cur.IndexOnly)
                    {
                        baseCost *= 0.05;
                        if (!cur.AlternateFromPrevious && cur.BeatLevel >= 2 && act == ActOff1)
                            baseCost += 1.5 * beatWeightScale;
                    }
                    else if (cycle[i]==0 && motif[i] != 0 && motif[i] != act + 1) baseCost += 12.0;

                    if (i == 0)
                    {
                        double entryCost = 0.0;
                        double dtFromBoundary = t - prevTimeHint;
                        bool freshPhrase = (prevDomHint < 0) || (dtFromBoundary > Math.Max(0.36, sec1K * 1.5));

                        if (act == ActOff2)
                        {
                            // 仅当刚从副手食指过来且紧接主手双押时，才允许入口就用副手中指垫拍，绝不平白无故起手按 D
                            bool validEntryPad = (!freshPhrase && prevDomHint == 0 && prevLaneHint == offIdxLane && dtFromBoundary < sec1K * 1.2);
                            if (!validEntryPad) entryCost += 30.0;
                        }
                        else if (!freshPhrase)
                        {
                            bool actDom = IsDominantAction(act);
                            bool actOff = IsOffHandAction(act);
                            bool collideDom = (prevDomHint == 1 && actDom);
                            bool collideOff = (prevDomHint == 0 && actOff);
                            double smoothAltCeiling = Math.Max(0.23, sec1K * 1.25);
                            if ((collideDom || collideOff) && dtFromBoundary < sec1K)
                            {
                                // 若刚从副手非食指(如 D/S)出来且距今 >=65ms，改用副手食指 F 属于异指换指(非同键撞车)，
                                // 降为轻代价 +8.0，使紧随其后的孤立双押稳稳交给右手 J+K！
                                bool offDifferentFinger = (collideOff && act == ActOff1 && prevLaneHint >= 0 && prevLaneHint != offIdxLane && dtFromBoundary >= 0.065);
                                if (offDifferentFinger)
                                {
                                    entryCost += 8.0;
                                }
                                else
                                {
                                    double ratio = (sec1K - Math.Max(0.0, dtFromBoundary)) / sec1K;
                                    entryCost += (cur.NoteCount >= 2 ? 34.0 : 26.0) + 28.0 * ratio * ratio;
                                }
                            }
                            else if (collideOff && act == ActOff1 && dtFromBoundary < 0.48)
                            {
                                // 即使跨过略长停顿也不允许左手无故连点 F -> F
                                entryCost += 18.0;
                            }
                            else if (collideDom && act == ActDom1 && inAltContext[0] && dtFromBoundary < smoothAltCeiling)
                            {
                                // 刚出轮指进入活跃交互区（如 167ms 接 83ms）：保持顺滑左右交替，绝不突然插 J -> J！
                                entryCost += 14.0;
                            }
                        }
                        else
                        {
                            if (act == ActOff1 && cur.NoteCount == 1) entryCost += 1.6;
                            else if (act == ActOffChord) entryCost += 10.0; // 新乐句起手双压绝对优先惯用手右手！
                        }

                        dp[0, act] = baseCost + entryCost;
                        parent[0, act] = -1;
                        UpdateHandTimes(act, t, initDomT, initOffT, out pathLastDom[0, act], out pathLastOff[0, act]);
                        continue;
                    }

                    Cluster prev = clusters[segStart + i - 1];
                    double dt = Math.Max(0.0, t - prev.Time);
                    bool phraseReset = (dt > Math.Max(0.28, sec1K * 1.55))
                                    || (dt > prev.DtPrev * 2.15 && dt > Math.Max(0.24, sec1K * 1.25));

                    double bestVal = InfCost;
                    int bestPrev = -1;
                    double bestDomT = initDomT;
                    double bestOffT = initOffT;

                    for (int pAct = 0; pAct < DpActionCount; pAct++)
                    {
                        if (dp[i - 1, pAct] >= InfCost * 0.5) continue;
                        if (cur.AlternateFromPrevious && pAct == act) continue;

                        double pDT = pathLastDom[i - 1, pAct];
                        double pOT = pathLastOff[i - 1, pAct];
                        double trans = TransitionCost(
                            prev, pAct, cur, act, dt,
                            pDT, pOT,
                            inAltContext[i - 1], inAltContext[i], phraseReset,
                            beatWeightScale,
                            sec1K, sec1HChord, sec2K);

                        if ((prev.IndexOnly && cur.NoteCount == 2 || prev.NoteCount == 2 && cur.IndexOnly)
                            && dt < Math.Min(sec1HChord * 0.96, sec2K * 1.55)
                            && IsDominantAction(pAct) == IsDominantAction(act))
                            trans += 100.0;
                        double cand = dp[i - 1, pAct] + baseCost + trans;
                        if (cand < bestVal)
                        {
                            bestVal = cand;
                            bestPrev = pAct;
                            UpdateHandTimes(act, t, pDT, pOT, out bestDomT, out bestOffT);
                        }
                    }

                    dp[i, act] = bestVal;
                    parent[i, act] = bestPrev;
                    pathLastDom[i, act] = bestDomT;
                    pathLastOff[i, act] = bestOffT;
                }
            }

            // 反向回溯全局最优人类手序路径（纳入下一段入口手别约束）
            int[] chosenActs = new int[len];
            int bestEndAct = ActDom1;
            double bestEndCost = InfCost;
            for (int a = 0; a < DpActionCount; a++)
            {
                if (dp[len - 1, a] >= InfCost * 0.5) continue;
                double endCost = dp[len - 1, a];
                // 副手垫拍 ActOff2 若位于段末，只有后面紧跟惯用手入口才合理，否则重罚防末尾怪键
                if (a == ActOff2 && !(nextEntryDomPref == 1 && nextEntryDt < sec1HChord * 1.15))
                {
                    endCost += 18.0;
                }
                if (nextEntryDomPref >= 0 && nextEntryDt < 0.50)
                {
                    bool actIsDom = IsDominantAction(a);
                    bool actIsOff = IsOffHandAction(a);
                    if ((nextEntryDomPref == 1 && actIsDom) || (nextEntryDomPref == 0 && actIsOff))
                    {
                        // 严格优先级全序：物理防撞(30~54) > 右手双压锁(24~28) > 跨段双压前瞻(22) > 副手垫拍(5.5) > 强拍锚定(2.6)
                        bool endIsChord = (clusters[segEnd].NoteCount >= 2);
                        double pen = endIsChord ? 3.5 : (nextEntryHardLock ? 22.0 : 10.0);
                        endCost += pen;
                    }
                }
                if (endCost < bestEndCost)
                {
                    bestEndCost = endCost;
                    bestEndAct = a;
                }
            }

            int curAct = bestEndAct;
            for (int i = len - 1; i >= 0; i--)
            {
                chosenActs[i] = curAct;
                int p = parent[i, curAct];
                curAct = (p >= 0) ? p : ActDom1;
            }

            // 外轮偏好顺手化：若连续出现副手垫拍 `ActOff1 -> ActOff2`（内轮 F -> D），外轮模式自动翻为 `D -> F`！
            bool[] swapOffPadOrder = new bool[len];
            if (outerRoll)
            {
                for (int i = 0; i + 1 < len; i++)
                {
                    if (!clusters[segStart + i].IndexOnly && chosenActs[i] == ActOff1 && chosenActs[i + 1] == ActOff2)
                    {
                        swapOffPadOrder[i] = true;
                        swapOffPadOrder[i + 1] = true;
                    }
                }
            }

            for (int i = 0; i < len; i++)
            {
                Cluster cur = clusters[segStart + i];
                int act = chosenActs[i];
                if (cur.NoteCount == 1)
                {
                    if (act == ActOff2) result.OffHandPadCount++;
                    int emitAct = act;
                    if (swapOffPadOrder[i])
                    {
                        emitAct = (act == ActOff1) ? ActOff2 : ActOff1;
                    }
                    EmitSingleFromAction(
                        notes, cur, emitAct, lanes, maxHandKeys, domRight, downshiftLowKey,
                        outerRoll, holdSupport, isHoldTail, lastLaneTime, holdUntil);
                }
                else
                {
                    EmitChordFromAction(
                        notes, cur, act, lanes, maxHandKeys, domRight, outerRoll, holdSupport,
                        isHoldTail, lastLaneTime, holdUntil);
                    if(!cur.TimedRoll)result.Chords++;
                }
            }
        }

        private static bool IsActionValidForCluster(Cluster c, int act, int maxHandKeys)
        {
            if (c.NoteCount == 1)
            {
                if (act == ActDom1 || act == ActOff1) return true;
                if (act == ActOff2) return maxHandKeys >= 2 && !c.HasHoldTail && !c.HasHoldHead;
                return false;
            }
            if (c.NoteCount == 2 || c.NoteCount == 3) return act == ActDomChord || act == ActOffChord;
            return act == ActMulti;
        }

        private static bool IsDominantAction(int act)
        {
            return act == ActDom1 || act == ActDomChord;
        }

        private static bool IsOffHandAction(int act)
        {
            return act == ActOff1 || act == ActOff2 || act == ActOffChord;
        }

        private static void UpdateHandTimes(int act, double t, double prevDT, double prevOT, out double newDT, out double newOT)
        {
            newDT = prevDT;
            newOT = prevOT;
            if (act == ActDom1 || act == ActDomChord) newDT = t;
            else if (act == ActOff1 || act == ActOff2 || act == ActOffChord) newOT = t;
            else { newDT = t; newOT = t; }
        }

        private static double ActionBaseCost(
            Cluster cur,
            int act,
            bool inAltCtx,
            double beatWeightScale,
            bool strictDominantChord,
            int gallopStyle)
        {
            if (cur.NoteCount == 1)
            {
                if (act == ActOff2)
                {
                    // 副手中指垫拍基础代价 +5.5：
                    // · 远高于普通交替 (+0.15) -> 普通直道/摇摆拍/马蹄永不误触发！
                    // · 远低于把定拍双压/起手双压丢给左手 (+24..28) -> 遇到 `双-单-单-双` 必稳出 `JK -> F -> D -> JK`！
                    return 5.5;
                }

                double cost = (act == ActDom1) ? 0.0 : (inAltCtx ? 0.15 : 1.1);

                // 乐理四级强弱拍锚定（温和且持久，驱动全局前瞻预换手而不破坏局部交替连贯性！）
                if (beatWeightScale > 0.0 && cur.HasBeatInfo)
                {
                    if (cur.BeatLevel == 4)
                    {
                        cost += (act == ActDom1) ? (-0.55 * beatWeightScale) : (2.6 * beatWeightScale);
                    }
                    else if (cur.BeatLevel == 3)
                    {
                        cost += (act == ActDom1) ? (-0.35 * beatWeightScale) : (1.8 * beatWeightScale);
                    }
                    else if (cur.BeatLevel == 2)
                    {
                        cost += (act == ActDom1) ? (-0.15 * beatWeightScale) : (1.1 * beatWeightScale);
                    }
                    else if (cur.BeatLevel == 0 && gallopStyle == 0 && inAltCtx)
                    {
                        cost += (act == ActOff1) ? (-0.20 * beatWeightScale) : (0.25 * beatWeightScale);
                    }
                }
                return cost;
            }

            if (cur.NoteCount == 2)
            {
                if (act == ActDomChord) return 0.0;

                // Sharky 核心双压铁律：按双押角色精准定价非惯用手双压！
                double offPenalty;
                if (strictDominantChord)
                {
                    if (cur.ChordRole == ChordRoleIsolatedOrMixed)
                    {
                        // 定拍单点夹双压 / 孤立双压 / 慢梯子：严锁惯用手右手双压！
                        offPenalty = 28.0;
                    }
                    else if (cur.ChordRole == ChordRoleChainStart)
                    {
                        // 高速连续双押海的第 1 颗「起手式双压」：严锁右手 J+K 起手！
                        offPenalty = 24.0;
                    }
                    else
                    {
                        // 真正的高速连续双押海后续音：允许丝滑 JK <-> DF 换手交替！
                        offPenalty = 3.5;
                    }
                }
                else
                {
                    offPenalty = (cur.ChordRole == ChordRoleChainFollow) ? 3.5 : 12.0;
                }

                if (beatWeightScale > 0.0 && cur.HasBeatInfo)
                {
                    if (cur.BeatLevel == 4) offPenalty += 3.0 * beatWeightScale;
                    else if (cur.BeatLevel == 3) offPenalty += 2.0 * beatWeightScale;
                    else if (cur.BeatLevel == 2) offPenalty += 0.8 * beatWeightScale;
                }
                return offPenalty;
            }

            if (cur.NoteCount == 3)
            {
                return (act == ActDomChord) ? 0.0 : 3.2;
            }
            return 0.0;
        }

        private static double TransitionCost(
            Cluster prev,
            int pAct,
            Cluster cur,
            int act,
            double dt,
            double prevDT,
            double prevOT,
            bool prevAltCtx,
            bool curAltCtx,
            bool phraseReset,
            double beatWeightScale,
            double sec1K,
            double sec1HChord,
            double sec2K)
        {
            double cost = 0.0;

            // 副手中指垫拍 ActOff2 的严格人体工学转移规则（只服务于 `F -> D -> [JK]`！）
            if (pAct == ActOff2 || act == ActOff2)
            {
                if (act == ActOff2)
                {
                    // 进入 ActOff2：只能紧跟在副手食指 ActOff1 之后（构成左手双指顺畅垫拍 F -> D）！
                    if (pAct == ActOff1 && !phraseReset && dt < sec1K * 1.45)
                    {
                        // 极顺手的左手食指->中指切换，仅保留极低转移代价
                        return (dt < sec2K * 0.45) ? 6.0 : 0.2;
                    }
                    // 绝不允许 D->D、JK->D、J->D 或 DF->D！
                    return 40.0;
                }
                else // pAct == ActOff2
                {
                    // 离开 ActOff2：必须交给惯用手（特别是右手双压 ActDomChord 或右手正拍 ActDom1）！
                    if (act == ActDomChord)
                    {
                        // 完美闭环 `F -> D -> [JK]`！给一点小奖励确保顺滑闭环
                        return -1.5;
                    }
                    if (act == ActDom1)
                    {
                        return 2.5;
                    }
                    // 绝不允许 `F -> D -> F` 或 `F -> D -> DF` 三连左手怪招！
                    return 32.0;
                }
            }

            // 新乐句呼吸重启：明显休止拍后，偏好从惯用手重新起正拍；同时严禁左手连点 F -> F！
            if (phraseReset)
            {
                if (act == ActOff1 && cur.NoteCount == 1)
                {
                    cost += 2.0;
                    // 核心修复：即使跨越 250~450ms 停顿，也严禁左手无故连点 F -> F（除非后面紧跟右手双押预换手）！
                    if (pAct == ActOff1 && dt < 0.48)
                    {
                        cost += 16.0;
                    }
                }
                if (act == ActOffChord) cost += 8.0;
                return cost;
            }

            // 1. 单音 -> 单音 转移（ActDom1 / ActOff1）
            if (prev.NoteCount == 1 && cur.NoteCount == 1)
            {
                bool sameHand = (pAct == act);
                if (sameHand)
                {
                    if (act == ActOff1)
                    {
                        // 永远严禁非惯用手单指连点 F -> F！
                        cost += 26.0;
                    }
                    else
                    {
                        // 惯用手单指连点 J -> J：
                        if (dt < sec1K - 1E-09)
                        {
                            // 速度高于 1 指单点上限：严厉禁止单指硬抗，强制左右交互！
                            double ratio = (sec1K - dt) / sec1K;
                            cost += 32.0 + 40.0 * ratio * ratio;
                        }
                        else if (prevAltCtx || curAltCtx)
                        {
                            // 核心修复（彻底消灭 Digital Love / 摇摆拍中的不规则 J -> J 单点！）：
                            // 在活跃交互语境中（如 83ms-167ms-83ms 或 120ms-200ms 摇摆拍），
                            // 即使这一拍刚好压线略慢于 sec1K，也不许为了凑单个强拍突然插一记 J -> J 打断双手交替！
                            // 只有间隔显著拉长（>= Math.Max(0.23, sec1K * 1.25)）才允许轻度回正。
                            double smoothAltCeiling = Math.Max(0.23, sec1K * 1.25);
                            if (dt < smoothAltCeiling)
                            {
                                cost += 14.0;
                            }
                            else
                            {
                                cost += (beatWeightScale > 0.0 && cur.HasBeatInfo && cur.BeatLevel >= 3) ? 2.2 : 4.5;
                            }
                        }
                        // 纯慢拍段（!prevAltCtx && !curAltCtx）：右手食指 J 稳稳踩慢拍，零惩罚！
                    }
                }
                else
                {
                    // 左右食指交替 (J <-> F)
                    double fingerGap = (act == ActDom1) ? (cur.Time - prevDT) : (cur.Time - prevOT);
                    if (fingerGap < sec2K * 1.8)
                    {
                        double def = (sec2K * 1.8 - Math.Max(0.0, fingerGap)) / (sec2K * 1.8);
                        cost += 12.0 * def * def;
                    }
                    if (prevAltCtx || curAltCtx)
                    {
                        cost -= 0.9;
                    }
                }
                return cost;
            }

            // 2. 双押 -> 双押 转移
            if (prev.NoteCount == 2 && cur.NoteCount == 2)
            {
                bool sameHand = (pAct == act);
                if (sameHand)
                {
                    if (act == ActOffChord)
                    {
                        cost += 38.0; // 严禁非惯用手连续砸双押 DF -> DF
                    }
                    else
                    {
                        if (dt < sec1HChord - 1E-09)
                        {
                            double ratio = (sec1HChord - dt) / sec1HChord;
                            cost += 24.0 + 36.0 * ratio * ratio;
                        }
                        else
                        {
                            cost -= 1.5;
                        }
                    }
                }
                else
                {
                    cost += (dt >= sec1HChord * 1.05) ? 2.5 : -1.2;
                }
                return cost;
            }

            // 3. 单音 <-> 双押 混合转移
            if ((prev.NoteCount == 1 && cur.NoteCount == 2) || (prev.NoteCount == 2 && cur.NoteCount == 1))
            {
                bool sameHand = (IsDominantAction(pAct) && IsDominantAction(act))
                             || (IsOffHandAction(pAct) && IsOffHandAction(act));

                if (sameHand)
                {
                    double safeSingleHandGap = sec1HChord * 0.96;
                    if (dt < safeSingleHandGap)
                    {
                        double ratio = (safeSingleHandGap - dt) / safeSingleHandGap;
                        cost += 26.0 + 34.0 * ratio * ratio;
                    }
                    else if (IsOffHandAction(act))
                    {
                        cost += 16.0;
                    }
                    else
                    {
                        cost += 1.6;
                    }
                }
                else
                {
                    double targetHandGap = IsDominantAction(act) ? (cur.Time - prevDT) : (cur.Time - prevOT);
                    if (cur.NoteCount == 2 && targetHandGap < sec1HChord * 0.85)
                    {
                        double def = (sec1HChord * 0.85 - Math.Max(0.0, targetHandGap)) / (sec1HChord * 0.85);
                        cost += 14.0 * def * def;
                    }
                    cost -= 1.0;
                }
                return cost;
            }

            // 4. 三押 / 四押 / 多押转移
            bool sameSideGeneral = (IsDominantAction(pAct) && IsDominantAction(act))
                                || (IsOffHandAction(pAct) && IsOffHandAction(act));
            if (sameSideGeneral && dt < sec1HChord)
            {
                cost += 16.0;
            }
            return cost;
        }

        private static void EmitSingleFromAction(
            IList<Note> notes,
            Cluster cur,
            int act,
            int lanes,
            int maxHandKeys,
            bool domRight,
            bool downshiftLowKey,
            bool outerRoll,
            bool holdSupport,
            bool[] isHoldTail,
            double[] lastLaneTime,
            double[] holdUntil)
        {
            int noteIdx = cur.StartIdx;
            double t = cur.Time;

            if (isHoldTail[noteIdx] && noteIdx > 1)
            {
                int headLane = notes[noteIdx - 1].Lane;
                Note tail = notes[noteIdx];
                tail.Lane = headLane;
                notes[noteIdx] = tail;
                return;
            }

            bool useRight = (act == ActDom1) ? domRight : !domRight;
            int targetSlot = (act == ActOff2) ? 2 : 1;

            int lane;
            if (!downshiftLowKey && maxHandKeys > 2 && act != ActOff2)
            {
                lane = KeyLayout.SlotToLane(useRight, 1, lanes);
                double bestIdle = -1.0;
                for (int s = 1; s <= maxHandKeys; s++)
                {
                    int sl = outerRoll ? (maxHandKeys - s + 1) : s;
                    int cand = KeyLayout.SlotToLane(useRight, sl, lanes);
                    if (holdSupport && holdUntil[cand] > t + 0.0015) continue;
                    double idle = t - lastLaneTime[cand];
                    if (idle > bestIdle) { bestIdle = idle; lane = cand; }
                }
            }
            else
            {
                lane = KeyLayout.SlotToLane(useRight, targetSlot, lanes);
                if (holdSupport && holdUntil[lane] > t + 0.0015)
                {
                    int oppIndex = KeyLayout.SlotToLane(!useRight, 1, lanes);
                    lane = (holdUntil[oppIndex] <= t + 0.0015)
                        ? oppIndex
                        : FindUnlockedMainFirstLane(useRight, lanes, holdUntil, t);
                }
            }

            Note n = notes[noteIdx];
            n.Lane = lane;
            notes[noteIdx] = n;
            lastLaneTime[lane] = t;
            if (holdSupport && n.HoldSeconds > 0.0)
            {
                holdUntil[lane] = Math.Max(holdUntil[lane], t + n.HoldSeconds);
            }
        }

        private static void EmitChordFromAction(
            IList<Note> notes,
            Cluster cur,
            int act,
            int lanes,
            int maxHandKeys,
            bool domRight,
            bool outerRoll,
            bool holdSupport,
            bool[] isHoldTail,
            double[] lastLaneTime,
            double[] holdUntil)
        {
            if(cur.TimedRoll){
                for(int j=0;j<cur.NoteCount;j++){
                    int ix=cur.StartIdx+j;
                    Note stroke=notes[ix];
                    double before=j>0 ? stroke.HitTime-notes[ix-1].HitTime : double.PositiveInfinity;
                    double after=j+1<cur.NoteCount ? notes[ix+1].HitTime-stroke.HitTime : double.PositiveInfinity;
                    stroke.RollSpacingSec=(float)Math.Min(before,after);
                    notes[ix]=stroke;
                    int slot=outerRoll ? cur.NoteCount-j : j+1;
                    PlaceSingleFinger(notes,ix,notes[ix].HitTime,act==ActOffChord ? !domRight : domRight,slot,lanes,holdSupport,lastLaneTime,holdUntil);
                }
                return;
            }
            int start = cur.StartIdx;
            int end = start + cur.NoteCount;
            double t = cur.Time;

            bool[] lockedOrUsed = new bool[lanes];
            if (holdSupport)
            {
                for (int l = 0; l < lanes; l++)
                {
                    if (holdUntil[l] > t + 0.0015) lockedOrUsed[l] = true;
                }
            }

            List<int> pending = new List<int>(cur.NoteCount);
            for (int idx = start; idx < end; idx++)
            {
                if (isHoldTail[idx] && idx > 1)
                {
                    int tailLane = notes[idx - 1].Lane;
                    Note tn = notes[idx];
                    tn.Lane = tailLane;
                    notes[idx] = tn;
                    lockedOrUsed[tailLane] = true;
                }
                else
                {
                    pending.Add(idx);
                }
            }

            int need = pending.Count;
            if (need == 0) return;

            int domIdx = KeyLayout.SlotToLane(domRight, 1, lanes);
            int domMid = KeyLayout.SlotToLane(domRight, 2, lanes);
            int offIdx = KeyLayout.SlotToLane(!domRight, 1, lanes);
            int offMid = KeyLayout.SlotToLane(!domRight, 2, lanes);

            bool domMainFree = !lockedOrUsed[domIdx] && !lockedOrUsed[domMid];
            bool offMainFree = !lockedOrUsed[offIdx] && !lockedOrUsed[offMid];

            List<int> chosen = new List<int>(need);
            bool pickDom = (act != ActOffChord);

            if (need == 2)
            {
                if (pickDom && domMainFree)
                {
                    chosen.Add(domIdx);
                    chosen.Add(domMid);
                }
                else if (!pickDom && offMainFree)
                {
                    chosen.Add(offIdx);
                    chosen.Add(offMid);
                }
                else if (domMainFree)
                {
                    chosen.Add(domIdx);
                    chosen.Add(domMid);
                }
                else if (offMainFree)
                {
                    chosen.Add(offIdx);
                    chosen.Add(offMid);
                }
            }
            else if (need == 3)
            {
                if (pickDom && !lockedOrUsed[offIdx] && domMainFree)
                {
                    chosen.Add(offIdx); chosen.Add(domIdx); chosen.Add(domMid);
                }
                else if (!lockedOrUsed[domIdx] && offMainFree)
                {
                    chosen.Add(offMid); chosen.Add(offIdx); chosen.Add(domIdx);
                }
            }
            else if (need == 4)
            {
                if (domMainFree && offMainFree)
                {
                    chosen.Add(offMid); chosen.Add(offIdx); chosen.Add(domIdx); chosen.Add(domMid);
                }
            }

            if (chosen.Count < need)
            {
                foreach (int cl in chosen) lockedOrUsed[cl] = true;
                for (int s = 1; s <= maxHandKeys && chosen.Count < need; s++)
                {
                    int dl = KeyLayout.SlotToLane(domRight, s, lanes);
                    if (!lockedOrUsed[dl]) { lockedOrUsed[dl] = true; chosen.Add(dl); }
                    if (chosen.Count >= need) break;
                    int ol = KeyLayout.SlotToLane(!domRight, s, lanes);
                    if (!lockedOrUsed[ol]) { lockedOrUsed[ol] = true; chosen.Add(ol); }
                }
            }

            chosen.Sort();
            for (int p = 0; p < need; p++)
            {
                int nIdx = pending[p];
                int lane = chosen[p];
                Note n = notes[nIdx];
                n.Lane = lane;
                notes[nIdx] = n;
                lastLaneTime[lane] = t;
                if (holdSupport && n.HoldSeconds > 0.0)
                {
                    holdUntil[lane] = Math.Max(holdUntil[lane], t + n.HoldSeconds);
                }
            }
        }

        /// <summary>
        /// 出口手别前瞻（返回 -1=无偏好，0=期望副手收尾，1=期望主手收尾）：
        /// · 若轮指后紧跟「任何双押（包括孤立双押与高速双押海的起手式双压！）」-> 期望副手收尾(0)，让紧接双压 100% 稳落右手 J+K！
        /// · 若轮指后紧跟「1 颗单音 + 双押」-> 期望主手收尾(1)，让中间单音落副手 F、双押稳落右手 J+K！
        /// · 若开启拍子优先且轮指后紧跟整拍强拍 -> 期望副手收尾(0)，让强拍交回右手 J！
        /// </summary>
        private static int FastStreamDesiredExitDom(List<Cluster> clusters, int runEnd, double sec1HChord, bool beatPriority)
        {
            int cCount = clusters.Count;
            if (runEnd + 1 >= cCount) return -1;

            // 情况 1：轮指后直接紧跟任何双押（孤立双押 OR 连续双押海起手式双压！）-> 期望副手收尾 (0)！
            if (clusters[runEnd + 1].NoteCount == 2 && clusters[runEnd].DtNext < sec1HChord * 1.25)
            {
                return 0;
            }

            // 情况 2：轮指后紧跟「1 颗单音 + 双押」-> 期望主手收尾 (1)
            if (runEnd + 2 < cCount
                && clusters[runEnd + 1].NoteCount == 1
                && clusters[runEnd + 2].NoteCount == 2
                && clusters[runEnd].DtNext < sec1HChord * 1.15
                && clusters[runEnd + 1].DtNext < sec1HChord * 0.96)
            {
                return 1;
            }

            // 情况 3（拍子优先）：轮指后紧跟强拍整拍单音 -> 期望副手收尾 (0)
            if (beatPriority
                && clusters[runEnd + 1].NoteCount == 1
                && clusters[runEnd + 1].HasBeatInfo
                && clusters[runEnd + 1].BeatLevel >= 3
                && clusters[runEnd].DtNext < sec1HChord * 1.15)
            {
                return 0;
            }

            return -1;
        }

        private static int CountSegmentedFastStreamGroups(
            List<Cluster> clusters,
            int streamStart,
            int streamEnd,
            int maxHandKeys,
            bool downshiftLowKey,
            double sec4K,
            double sec6K,
            bool beatPriority,
            int tripletStyle)
        {
            int groups = 0;
            int segStart = streamStart;
            while (segStart <= streamEnd)
            {
                if (segStart == streamEnd)
                {
                    groups++;
                    break;
                }

                int emitEndNote, handDepth, fastIntervals;
                FindNextFastSubSegment(
                    clusters, segStart, streamEnd, maxHandKeys, downshiftLowKey,
                    sec4K, sec6K, beatPriority, tripletStyle,
                    out emitEndNote, out handDepth, out fastIntervals);

                int subTotal = emitEndNote - segStart + 1;
                int pos = segStart;
                while (pos <= emitEndNote)
                {
                    int rem = emitEndNote - pos + 1;
                    int groupSize = ComputeFastGroupSize(handDepth, rem, subTotal, fastIntervals, maxHandKeys, downshiftLowKey);
                    pos += groupSize;
                    groups++;
                }

                segStart = emitEndNote + 1;
            }
            return groups;
        }

        private static void AssignSegmentedFastStream(
            IList<Note> notes,
            List<Cluster> clusters,
            int streamStart,
            int streamEnd,
            int lanes,
            int maxHandKeys,
            bool domRight,
            bool downshiftLowKey,
            double sec4K,
            double sec6K,
            bool outerRoll,
            bool holdSupport,
            bool beatPriority,
            int tripletStyle,
            int avoidFirstLane,
            ref bool nextPreferDom,
            double[] lastLaneTime,
            double[] holdUntil)
        {
            bool curDom = nextPreferDom;
            int domIdxLane = KeyLayout.SlotToLane(domRight, 1, lanes);
            int offIdxLane = KeyLayout.SlotToLane(!domRight, 1, lanes);
            double entryT = clusters[streamStart].Time;
            if (avoidFirstLane < 0)
            {
                if (curDom && (entryT - lastLaneTime[domIdxLane] < 0.085) && (entryT - lastLaneTime[offIdxLane] > entryT - lastLaneTime[domIdxLane] + 0.015))
                {
                    curDom = false;
                }
                else if (!curDom && (entryT - lastLaneTime[offIdxLane] < 0.085) && (entryT - lastLaneTime[domIdxLane] > entryT - lastLaneTime[offIdxLane] + 0.015))
                {
                    curDom = true;
                }
            }

            bool isFirstGroup = true;
            int segStart = streamStart;
            while (segStart <= streamEnd)
            {
                if (segStart == streamEnd)
                {
                    bool useRight = curDom ? domRight : !domRight;
                    int slot = 1;
                    // 若轮指末尾孤零零剩最后 1 颗单音且紧跟双押，若刚好落右手而前一颗是左手食指 F，顺手用左手中指 D 垫拍以把双押留给右手 JK！
                    if (curDom
                        && streamEnd + 1 < clusters.Count
                        && clusters[streamEnd + 1].NoteCount == 2
                        && clusters[streamEnd].DtNext < 0.175
                        && segStart > streamStart
                        && clusters[segStart].DtPrev >= 0.045
                        && maxHandKeys >= 2)
                    {
                        int prevL = notes[clusters[segStart - 1].StartIdx].Lane;
                        if (prevL == KeyLayout.SlotToLane(!domRight, 1, lanes))
                        {
                            useRight = !domRight;
                            slot = 2;
                            curDom = false;
                        }
                        else if (prevL == KeyLayout.SlotToLane(!domRight, 2, lanes) && clusters[segStart].DtPrev >= 0.065)
                        {
                            useRight = !domRight;
                            slot = 1;
                            curDom = false;
                        }
                    }
                    PlaceSingleFinger(notes, clusters[segStart].StartIdx, clusters[segStart].Time, useRight, slot, lanes, holdSupport, lastLaneTime, holdUntil);
                    curDom = !curDom;
                    break;
                }

                int emitEndNote, handDepth, fastIntervals;
                FindNextFastSubSegment(
                    clusters, segStart, streamEnd, maxHandKeys, downshiftLowKey,
                    sec4K, sec6K, beatPriority, tripletStyle,
                    out emitEndNote, out handDepth, out fastIntervals);

                int subTotal = emitEndNote - segStart + 1;
                int pos = segStart;
                while (pos <= emitEndNote)
                {
                    int rem = emitEndNote - pos + 1;
                    int groupSize = ComputeFastGroupSize(handDepth, rem, subTotal, fastIntervals, maxHandKeys, downshiftLowKey);
                    bool useRight = curDom ? domRight : !domRight;

                    bool localOuter = outerRoll;
                    if (isFirstGroup && avoidFirstLane >= 0 && groupSize >= 2)
                    {
                        int firstSlot = localOuter ? groupSize : 1;
                        if (KeyLayout.SlotToLane(useRight, firstSlot, lanes) == avoidFirstLane)
                        {
                            localOuter = !localOuter;
                        }
                    }

                    for (int g = 0; g < groupSize; g++)
                    {
                        int cIdx = pos + g;
                        int slot = localOuter ? (groupSize - g) : (g + 1);
                        PlaceSingleFinger(notes, clusters[cIdx].StartIdx, clusters[cIdx].Time, useRight, slot, lanes, holdSupport, lastLaneTime, holdUntil);
                    }

                    isFirstGroup = false;
                    pos += groupSize;
                    curDom = !curDom;
                }

                segStart = emitEndNote + 1;
            }

            nextPreferDom = curDom;
        }

        private static void FindNextFastSubSegment(
            List<Cluster> clusters,
            int segStart,
            int streamEnd,
            int maxHandKeys,
            bool downshiftLowKey,
            double sec4K,
            double sec6K,
            bool beatPriority,
            int tripletStyle,
            out int emitEndNote,
            out int handDepth,
            out int fastIntervals)
        {
            int baseTier = StepTierOf(clusters[segStart].DtNext, sec4K, sec6K);
            int segLastInterval = segStart;
            while (segLastInterval + 1 < streamEnd)
            {
                double dtCur = clusters[segLastInterval].DtNext;
                double dtNext = clusters[segLastInterval + 1].DtNext;
                int nextTier = StepTierOf(dtNext, sec4K, sec6K);
                if (nextTier != baseTier && (dtNext > dtCur * 1.42 || dtCur > dtNext * 1.42))
                {
                    break;
                }
                // 拍子优先：仅当已有 >=2 颗音符且下一整拍出现明显变速突变时才在整拍处切分（绝不劈开 21ms 极短滑音！）
                if (beatPriority
                    && segLastInterval > segStart
                    && dtCur >= 0.045
                    && clusters[segLastInterval + 1].HasBeatInfo
                    && clusters[segLastInterval + 1].BeatLevel >= 2
                    && (dtNext > dtCur * 1.32 || dtCur > dtNext * 1.32))
                {
                    break;
                }
                segLastInterval++;
            }

            bool isFinalSubSegment = (segLastInterval == streamEnd - 1);
            bool absorbLandingNote = isFinalSubSegment;
            if (!isFinalSubSegment)
            {
                double fastDt = clusters[segLastInterval].DtNext;
                double slowerDt = clusters[segLastInterval + 1].DtNext;
                bool nextIsBeatBoundary = beatPriority
                    && clusters[segLastInterval + 1].HasBeatInfo
                    && clusters[segLastInterval + 1].BeatLevel >= 2;
                // 核心修复：若 fastDt < 45ms（极短 21ms 滑音），强制吸收落点音符构成同手滑音，绝不把 21ms 劈成两手！
                if (fastDt < 0.045 || (slowerDt > fastDt * 1.42 && !nextIsBeatBoundary))
                {
                    absorbLandingNote = true;
                }
            }

            emitEndNote = absorbLandingNote ? (segLastInterval + 1) : segLastInterval;
            fastIntervals = segLastInterval - segStart + 1;
            handDepth = ResolveJipperHandDepth(
                clusters, segStart, segLastInterval, fastIntervals,
                baseTier, maxHandKeys, downshiftLowKey, tripletStyle);
        }

        private static int ComputeFastGroupSize(int handDepth, int rem, int subTotal, int fastIntervals, int maxHandKeys, bool downshiftLowKey)
        {
            // 五连音 3+2 标准解法（6K/8K 下 5 音高速爆发用 3+2 两手打完，紧跟正拍稳回右手 J）
            if (downshiftLowKey && maxHandKeys >= 3 && subTotal == 5 && rem == 5 && handDepth == 2)
            {
                return 3;
            }
            int groupSize = Math.Min(handDepth, rem);
            if (handDepth == 3 && rem == 4 && fastIntervals != 3)
            {
                groupSize = 2;
            }
            return groupSize;
        }

        private static int StepTierOf(double dt, double sec4K, double sec6K)
        {
            if (dt < sec6K - 1E-09) return 2;
            if (dt < sec4K - 1E-09) return 1;
            return 0;
        }

        private static int ResolveJipperHandDepth(
            List<Cluster> clusters,
            int segStart,
            int segLastInterval,
            int fastIntervals,
            int baseTier,
            int maxHandKeys,
            bool downshiftLowKey,
            int tripletStyle)
        {
            if (!downshiftLowKey) return maxHandKeys;
            if (maxHandKeys <= 2 || fastIntervals <= 1) return 2;

            if (baseTier == 0)
            {
                if (maxHandKeys >= 3
                    && (fastIntervals == 6 || (tripletStyle == 1 && fastIntervals % 3 == 0 && fastIntervals >= 3) || (fastIntervals == 3 && IsTripletBeatStep(clusters[segStart].BeatStep)))
                    && IsUniformTriplet(clusters, segStart, segLastInterval))
                {
                    return 3;
                }
                return 2;
            }
            if (baseTier == 1)
            {
                return Math.Min(maxHandKeys, 3);
            }
            if (fastIntervals < 5)
            {
                return Math.Min(maxHandKeys, 3);
            }
            return maxHandKeys;
        }

        private static bool IsUniformTriplet(List<Cluster> clusters, int start, int lastInterval)
        {
            double minDt = double.MaxValue;
            double maxDt = 0.0;
            for (int i = start; i <= lastInterval; i++)
            {
                double dt = clusters[i].DtNext;
                if (dt < minDt) minDt = dt;
                if (dt > maxDt) maxDt = dt;
            }
            double avgBpm = (minDt > 0.001) ? (60.0 / ((minDt + maxDt) * 0.5)) : 0.0;
            return avgBpm >= 850.0 && minDt > 0.001 && (maxDt / minDt) <= 1.22;
        }

        private static void PlaceSingleFinger(
            IList<Note> notes,
            int noteIdx,
            double t,
            bool rightHand,
            int slot,
            int lanes,
            bool holdSupport,
            double[] lastLaneTime,
            double[] holdUntil)
        {
            int lane = KeyLayout.SlotToLane(rightHand, slot, lanes);
            if (holdSupport && holdUntil[lane] > t + 0.0015)
            {
                lane = FindUnlockedMainFirstLane(rightHand, lanes, holdUntil, t);
            }
            Note n = notes[noteIdx];
            n.Lane = lane;
            notes[noteIdx] = n;
            lastLaneTime[lane] = t;
            if (holdSupport && n.HoldSeconds > 0.0)
            {
                holdUntil[lane] = Math.Max(holdUntil[lane], t + n.HoldSeconds);
            }
        }

        private static int FindUnlockedMainFirstLane(bool preferRight, int lanes, double[] holdUntil, double now)
        {
            int maxHandKeys = lanes / 2;
            for (int s = 1; s <= Math.Min(2, maxHandKeys); s++)
            {
                int cand1 = KeyLayout.SlotToLane(preferRight, s, lanes);
                if (holdUntil[cand1] <= now + 0.0015) return cand1;
                int cand2 = KeyLayout.SlotToLane(!preferRight, s, lanes);
                if (holdUntil[cand2] <= now + 0.0015) return cand2;
            }
            for (int s = 3; s <= maxHandKeys; s++)
            {
                int cand1 = KeyLayout.SlotToLane(preferRight, s, lanes);
                if (holdUntil[cand1] <= now + 0.0015) return cand1;
                int cand2 = KeyLayout.SlotToLane(!preferRight, s, lanes);
                if (holdUntil[cand2] <= now + 0.0015) return cand2;
            }
            return KeyLayout.SlotToLane(preferRight, 1, lanes);
        }
    }
}

