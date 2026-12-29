using System;
using System.Collections.Generic;

namespace LaneReaderV2.V342
{
    // Last pass only: the existing solver cannot propagate a new hand phase
    // beyond a repeated group. No edits to scrFloor or the game's hit logic.
    public static class RhythmPairs
    {
        const double Eps = .00001;
        static bool Plain(Note n, double original)
        {
            return n.HoldSeconds <= 0 && !n.MidSpin && !n.PulseAccent && !n.LateAccent &&
                   n.RollSpacingSec == 0 && n.HitTime == original;
        }
        static double Center(Note a, Note b) { return (a.HitTime+b.HitTime)*.5; }

        public static int Apply(IList<Note> notes, double[] original, int lanes, Settings cfg,
            Func<Note,double> countedWindow)
        {
            if (cfg == null || cfg.RhythmPairMode < 1 || cfg.RhythmPairMode > 2 ||
                !cfg.DownshiftLowKey || !cfg.BeatPriority || cfg.FingeringPreset == 1 ||
                cfg.GallopStyle != 0 || cfg.MergeRollMs <= 0 || countedWindow == null ||
                !(cfg.TwoKeyAltMaxBpm>0 && cfg.SingleHandChordMaxBpm>0) ||
                notes == null || original == null || notes.Count != original.Length ||
                (lanes!=4 && lanes!=6 && lanes!=8)) return 0;

            bool adaptive = cfg.RhythmPairMode == 2;
            double tolerance = adaptive ? .045 : .008;
            double two = 60.0/cfg.TwoKeyAltMaxBpm, cycle = 60.0/cfg.SingleHandChordMaxBpm;
            int right=lanes/2, left=right-1;
            int index=cfg.DominantRight ? right : left;
            int middle=index+(cfg.DominantRight ? 1 : -1);
            var pending=new List<int>();
            // First chart element is the start floor. Require clear edges on both sides.
            for(int start=1;start+5<notes.Count;start++){
                double unit=original[start+1]-original[start];
                if(unit < (adaptive ? .055 : .065)-Eps || unit > .080+Eps ||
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
                // Reject the entire phrase on a special note, held tail, a prior
                // reassignment, an unsafe boundary or an unknown timing window.
                if((begin>1 && notes[begin-2].HoldSeconds>0) || !Plain(notes[begin-1],original[begin-1]) ||
                   (end<notes.Count && !Plain(notes[end],original[end])))continue;
                double last=notes[begin-1].HitTime;
                bool ok=true;
                for(int k=begin;k<end;k+=2){
                    Note a=notes[k], b=notes[k+1];
                    double center=Center(a,b), half=(b.HitTime-a.HitTime)*.5;
                    if(!Plain(a,original[k]) || !Plain(b,original[k+1]) ||
                       !((a.Lane==left && b.Lane==right)||(a.Lane==right && b.Lane==left)) ||
                       2*half+Eps>=two || 2*half>.080+Eps || 2*half<=cfg.MergeRollMs*.001 ||
                       center-last+Eps<cycle ||
                       !(countedWindow(a)>=half+.010 && countedWindow(b)>=half+.010)){
                        ok=false;break;
                    }
                    last=center;
                }
                if(!ok || (end<notes.Count && notes[end].HitTime-last+Eps<cycle))continue;
                for(int k=begin;k<end;k+=2) pending.Add(k);
            }
            // Commit only after every native timing lookup succeeded.
            foreach(int k in pending){
                Note a=notes[k], b=notes[k+1];
                a.HitTime=b.HitTime=Center(a,b);
                a.Lane=index;b.Lane=middle;
                notes[k]=a;notes[k+1]=b;
            }
            return pending.Count;
        }
    }
}
