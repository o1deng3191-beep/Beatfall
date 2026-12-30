using System;
using System.Collections.Generic;

namespace LaneReaderV2 {
    // A pulse owns one single or one same-hand pair. The extra strike never
    // consumes a turn. Validate a rest-delimited phrase before touching lanes.
    internal static class MixedPulse {
        const double Eps = .00035;
        // Float song clocks may round neighbouring timestamps differently.
        // Keep this below the pulse difference between 720 and 721 BPM.
        const double ClockError = .00010;
        static bool Clean(Note x,double time) {
            return x.HitTime == time && !x.MidSpin && x.HoldSeconds <= 0 &&
                   !x.PulseAccent && !x.LateAccent && x.RollSpacingSec == 0;
        }

        public static int Apply(IList<Note> notes,double[] time,int lanes,Settings cfg) {
            if (!cfg.DownshiftLowKey || !cfg.BeatPriority || cfg.FingeringPreset == 1 ||
                cfg.MergeRollMs <= 0 || cfg.SingleTapMaxBpm <= 0 ||
                cfg.SingleHandChordMaxBpm <= 0 || cfg.TwoKeyAltMaxBpm <= 0) return 0;
            double window = Math.Min(cfg.MergeRollMs,16.0)*.001;
            double recovery = 60.0/cfg.SingleTapMaxBpm;
            double minPulse = Math.Max(60.0/cfg.TwoKeyAltMaxBpm,
                              Math.Max(recovery,60.0/cfg.SingleHandChordMaxBpm)*.5);
            var heads = new List<int>();
            int merged = 0;
            double holdEnd = double.NegativeInfinity;
            for (int start=1; start+2<notes.Count; start++) {
                var prior=notes[start-1];
                if (prior.HoldSeconds>0) holdEnd=Math.Max(holdEnd,prior.HitTime+prior.HoldSeconds);
                if (time[start] <= holdEnd+Eps || prior.HoldSeconds>0) continue;
                double gap=time[start+1]-time[start];
                double pulse=gap<=window+Eps ? time[start+2]-time[start] : gap;
                // A regular two-hand stream with an accent one sixth of a pulse late.
                if (pulse+ClockError<minPulse || pulse>=recovery || pulse/6>window+ClockError) continue;
                double rest=Math.Max(recovery,1.5*pulse)-Eps;
                if (start>1 && time[start]-prior.HitTime<rest) continue;

                heads.Clear();
                int i=start, firstPair=-1, singles=0, clusters=0, streak=0;
                bool valid=true;
                while (i<notes.Count) {
                    int h=i++;
                    if (!Clean(notes[h],time[h])) { valid=false; break; }
                    bool pair=i<notes.Count && Math.Abs(time[i]-time[h]-pulse/6)<=Eps;
                    if (pair) {
                        if (time[i]-time[h]>window+ClockError || !Clean(notes[i],time[i])) {
                            valid=false; break;
                        }
                        if (firstPair<0) firstPair=heads.Count;
                        if (++streak==2) clusters++;
                        i++;
                    } else {
                        streak=0; singles++;
                    }
                    heads.Add(h);
                    if (i==notes.Count || time[i]-time[h]>=rest) break;
                    if (Math.Abs(time[i]-time[h]-pulse)>Eps ||
                        time[i]-time[h]+ClockError<minPulse) {valid=false; break;}
                }
                // Never rewrite a lone dyad, a pure double stream, or just a
                // prefix ending in a fast roll. Leave room for both neighbours.
                if (!valid || clusters<2 || singles<2 ||
                    (i<notes.Count && notes[i].HitTime-time[heads[heads.Count-1]]<rest)) continue;
                // Measure across the whole phrase too. A gradual tempo change
                // must not sneak through per-interval rounding tolerances.
                double period=(time[heads[heads.Count-1]]-time[start])/(heads.Count-1);
                for (int k=1; k<heads.Count; k++) {
                    if (Math.Abs(time[heads[k]]-time[start]-k*period)>Eps) {
                        valid=false; break;
                    }
                }
                if (!valid) continue;
                heads.Add(i);
                for (int k=0; k<heads.Count-1; k++) {
                    int h=heads[k];
                    bool pair=heads[k+1]==h+2;
                    bool right=((k-firstPair)&1)==0 ? cfg.DominantRight : !cfg.DominantRight;
                    for (int j=h; j<heads[k+1]; j++) {
                        var x=notes[j];
                        int finger=pair && ((j==h)==cfg.OuterRoll) ? 2 : 1;
                        x.Lane=KeyLayout.SlotToLane(right,finger,lanes);
                        // Only the mod's display plan shares a row. The source
                        // clock stays intact for replanning and revision switches.
                        x.HitTime=time[h];
                        notes[j]=x;
                    }
                }
                merged+=i-start-(heads.Count-1);
                start=i-1;
            }
            return merged;
        }
    }
}
