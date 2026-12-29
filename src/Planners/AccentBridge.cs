using System;
using System.Collections.Generic;

namespace LaneReaderV2 {
    // A short dyad, two distinct singles around a rest, another short
    // dyad and a regular exit. A stranded secondary finger can make the
    // two singles look like a very slow two-finger roll.
    internal static class AccentBridge {
        // Offsets in quarter pulses relative to the first dyad.
        static readonly int[] Grid = {0,1,4,12,16,17,20,24,28,32};
        const double Eps=.00025;
        public static int Apply(IList<Note> notes,double[] t,int lanes,Settings c){
            if(!c.DownshiftLowKey || !c.BeatPriority || c.FingeringPreset==1 ||
               c.MergeRollMs<=0 || c.GallopStyle!=0 || c.SingleTapMaxBpm<=0 || c.TwoKeyAltMaxBpm<=0)return 0;
            int main=KeyLayout.SlotToLane(c.DominantRight,1,lanes);
            int other=KeyLayout.SlotToLane(!c.DominantRight,1,lanes);
            int second=KeyLayout.SlotToLane(!c.DominantRight,2,lanes);
            int[] path={main,c.OuterRoll?second:other,c.OuterRoll?other:second,main,other};
            double recovery=60.0/c.SingleTapMaxBpm;
            int count=0;
            for(int i=1;i+Grid.Length<=notes.Count;i++){
                // Only repair an actual off-hand index/middle split.
                if(notes[i+2].Lane!=other || notes[i+3].Lane!=second)continue;
                double p=(t[i+4]-t[i])*.25;
                if(p<.08325 || p>.1001 || p+Eps<60.0/c.TwoKeyAltMaxBpm ||
                   2*p+Eps<recovery || (i>1 && (notes[i-1].HoldSeconds>0 || t[i]-t[i-1]<p-Eps)))continue;
                bool ok=true;
                for(int k=0;k<Grid.Length;k++){
                    var a=notes[i+k];
                    if(Math.Abs(t[i+k]-t[i]-Grid[k]*p*.25)>Eps || a.HitTime!=t[i+k] ||
                       a.MidSpin || a.HoldSeconds>0 || a.PulseAccent || a.LateAccent){
                        ok=false;break;
                    }
                }
                if(!ok || (notes[i].Lane>=lanes/2)!=c.DominantRight ||
                   (notes[i+1].Lane>=lanes/2)!=c.DominantRight || notes[i+8].Lane!=main || notes[i+9].Lane!=other)continue;
                // Check the planned strokes and both untouched boundaries
                // before committing anything. Keep the two singles on time.
                int start=i+3,end=start+path.Length;
                var trial=new Note[path.Length];
                for(int k=0;k<path.Length;k++){
                    trial[k]=notes[start+k];
                    trial[k].Lane=path[k];
                    trial[k].RollSpacingSec=0;
                }
                // The second dyad alone is a simultaneous cue. No timing
                // threshold is raised for ordinary rolls or other passages.
                trial[2].HitTime=trial[1].HitTime;
                for(int k=0;k<trial.Length && ok;k++){
                    var tap=trial[k];
                    for(int j=start+k-1;j>0;j--){
                        var prev=j<start?notes[j]:trial[j-start];
                        if(tap.HitTime-prev.HitTime+Eps>=recovery)break;
                        if(prev.Lane==tap.Lane){ok=false;break;}
                    }
                    for(int j=end;j<notes.Count && notes[j].HitTime-tap.HitTime+Eps<recovery;j++)
                        if(notes[j].Lane==tap.Lane){ok=false;break;}
                }
                if(!ok)continue;
                for(int k=0;k<trial.Length;k++)notes[start+k]=trial[k];
                count++;
                i=end-1;
            }
            return count;
        }
    }
}
