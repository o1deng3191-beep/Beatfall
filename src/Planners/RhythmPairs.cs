using System;
using System.Collections.Generic;

namespace LaneReaderV2
{
    // Post-process only repeated index-finger swings. Never quantize a time,
    // reuse an input slot or feed a changed phase back into the planner.
    public static class RhythmPairs
    {
        const double Eps = .00001;

        static bool Plain(Note n, double original)
        {
            return n.HoldSeconds<=0 && !n.MidSpin && !n.PulseAccent && !n.LateAccent &&
                   n.RollSpacingSec==0 && n.HitTime==original;
        }

        // Test both phases against actual adjacent strokes. Avoid a fast repeated
        // key even if this requires starting a phrase on the non-dominant hand.
        static int BoundaryCost(IList<Note> notes, int begin, int end, int lanes,
                                bool firstRight, bool outer, double recovery)
        {
            int penalty=0;
            for(int edge=0;edge<2;edge++){
                int k=edge==0 ? begin : end-2;
                bool right=firstRight ^ (((k-begin)/2 & 1)!=0);
                for(int offset=0;offset<2;offset++){
                    int slot=outer ? 2-offset : 1+offset;
                    int lane=KeyLayout.SlotToLane(right,slot,lanes);
                    for(int j=edge==0 ? begin-1 : end; j>0 && j<notes.Count; j+=edge==0 ? -1 : 1){
                        double delta=Math.Abs(notes[k+offset].HitTime-notes[j].HitTime);
                        if(delta+Eps>=recovery)break;
                        if(notes[j].Lane==lane)return int.MaxValue;
                        if((notes[j].Lane>=lanes/2)==right)penalty++;
                    }
                }
            }
            return penalty;
        }

        public static int Apply(IList<Note> notes, double[] original, int lanes, Settings cfg)
        {
            if(cfg==null || cfg.RhythmPairMode<1 || cfg.RhythmPairMode>2 ||
               !cfg.DownshiftLowKey || !cfg.BeatPriority || cfg.FingeringPreset==1 ||
               cfg.GallopStyle!=0 || cfg.MergeRollMs<=0 || !(cfg.TwoKeyAltMaxBpm>0) ||
               notes==null || original==null || notes.Count!=original.Length ||
               (lanes!=4 && lanes!=6 && lanes!=8))return 0;

            bool adaptive=cfg.RhythmPairMode==2;
            double tolerance=adaptive ? .045 : .008;
            double two=60.0/cfg.TwoKeyAltMaxBpm;
            double recovery=60.0/Math.Max(160,cfg.SingleTapMaxBpm);
            int right=lanes/2, left=right-1;
            int changed=0;
            for(int start=1;start+5<notes.Count;start++){
                double unit=original[start+1]-original[start];
                if(unit<(adaptive ? .055 : .065)-Eps || unit>.080+Eps ||
                   unit+Eps>=two || unit<=cfg.MergeRollMs*.001+Eps ||
                   original[start]-original[start-1]<unit*(2-2*tolerance))continue;
                int end=start;
                while(end+1<notes.Count){
                    double gap=original[end+1]-original[end];
                    if(Math.Abs(gap-unit)>unit*tolerance)break;
                    if(end>start && Math.Abs(original[end]-original[end-1]-2*unit)>2*unit*tolerance)break;
                    end+=2;
                }
                if(end-start<6)continue;
                int begin=start;
                start=end-1;
                if(end<notes.Count && original[end]-original[end-1]<unit*(2-2*tolerance))continue;
                if((begin>1 && notes[begin-2].HoldSeconds>0) || !Plain(notes[begin-1],original[begin-1]) ||
                   (end<notes.Count && !Plain(notes[end],original[end])))continue;
                bool ok=true;
                for(int k=begin;k<end;k+=2){
                    Note a=notes[k], b=notes[k+1];
                    double dt=b.HitTime-a.HitTime;
                    if(!Plain(a,original[k]) || !Plain(b,original[k+1]) ||
                       !((a.Lane==left && b.Lane==right)||(a.Lane==right && b.Lane==left)) ||
                       dt+Eps>=two || dt>.080+Eps || dt<=cfg.MergeRollMs*.001 ||
                       (k>=begin+4 && (a.HitTime-notes[k-4].HitTime+Eps<recovery ||
                                        b.HitTime-notes[k-3].HitTime+Eps<recovery))){
                        ok=false;break;
                    }
                }
                if(!ok)continue;
                int dom=BoundaryCost(notes,begin,end,lanes,cfg.DominantRight,cfg.OuterRoll,recovery);
                int off=BoundaryCost(notes,begin,end,lanes,!cfg.DominantRight,cfg.OuterRoll,recovery);
                if(Math.Min(dom,off)==int.MaxValue)continue;
                bool useRight=dom<=off ? cfg.DominantRight : !cfg.DominantRight;
                for(int k=begin;k<end;k+=2){
                    Note a=notes[k], b=notes[k+1];
                    a.Lane=KeyLayout.SlotToLane(useRight,cfg.OuterRoll ? 2 : 1,lanes);
                    b.Lane=KeyLayout.SlotToLane(useRight,cfg.OuterRoll ? 1 : 2,lanes);
                    a.RollSpacingSec=b.RollSpacingSec=(float)(b.HitTime-a.HitTime);
                    notes[k]=a;notes[k+1]=b;
                    useRight=!useRight;
                    changed++;
                }
            }
            return changed;
        }
    }
}
