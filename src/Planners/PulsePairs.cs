using System;
using System.Collections.Generic;

namespace LaneReaderV2 {
    // A double on every other pulse, with an extra note one third of
    // a pulse after its head. Count pulses through the straight tail, not
    // individual notes. In particular, a missing extra must not flip phase.
    internal static class PulsePairs {
        const double Eps=.00045;
        static bool Near(double a,double b) => Math.Abs(a-b)<=Eps;

        static bool Clean(Note x,double t) =>
            x.HitTime==t && !x.MidSpin && x.HoldSeconds<=0 &&
            !x.PulseAccent && !x.LateAccent && x.RollSpacingSec==0;

        static bool Fits(IList<Note> n, int start, List<int> keys,double recovery){
            int end=start+keys.Count;
            for(int k=0;k<keys.Count;k++){
                int i=start+k;
                for(int j=i-1;j>=1 && n[i].HitTime-n[j].HitTime+Eps<recovery;j--){
                    if(keys[k]==(j<start?n[j].Lane:keys[j-start]))return false;
                }
                for(int j=end;j<n.Count && n[j].HitTime-n[i].HitTime+Eps<recovery;j++)
                    if(n[j].Lane==keys[k])return false;
            }
            return true;
        }

        public static int Apply(IList<Note> n,double[] t,int lanes,Settings c){
            if(!c.BeatPriority || !c.DownshiftLowKey || c.FingeringPreset==1 ||
               c.TwoKeyAltMaxBpm<=0 || c.SingleTapMaxBpm<=0)return 0;
            double recovery=60.0/c.SingleTapMaxBpm;
            int main=KeyLayout.SlotToLane(c.DominantRight,1,lanes);
            int extra=KeyLayout.SlotToLane(c.DominantRight,2,lanes);
            int off=KeyLayout.SlotToLane(!c.DominantRight,1,lanes);
            int matched=0;
            for(int a=1;a+9<n.Count;a++){
                // Average over six pulses to avoid float jitter at 720 BPM.
                double p=(t[a+9]-t[a])/6;
                if(p+Eps<60.0/c.TwoKeyAltMaxBpm || 2*p+Eps<recovery ||
                   p/3>.0321 || p<.080 || !Near(t[a+1]-t[a],p/3))continue;
                bool valid=true;
                for(int m=0;m<3;m++){
                    int h=a+m*3;
                    double expected=t[a]+2*m*p;
                    if(!Near(t[h],expected) || !Near(t[h+1],expected+p/3) ||
                       !Near(t[h+2],expected+p)){valid=false;break;}
                }
                if(!valid)continue;
                int start=a;
                while(start>1 && Near(t[start]-t[start-1],p))start--;
                if(start>1 && (t[start]-t[start-1]<1.5*p || n[start-1].HoldSeconds>0))continue;

                var plan=new List<int>();
                int i=start;
                for(int k=start-a;i<n.Count && Near(t[i],t[a]+k*p);k++){
                    bool on=(k&1)==0;
                    bool tap=on && k>=0 && i+1<n.Count && Near(t[i+1]-t[i],p/3);
                    plan.Add(on?(tap && c.OuterRoll?extra:main):off);
                    i++;
                    if(tap){plan.Add(c.OuterRoll?main:extra);i++;}
                }
                // A partial match ending in a roll, syncopation or speed
                // change cannot be safely treated as a complete phrase.
                if(i<n.Count && t[i]-t[i-1]<1.5*p)continue;
                for(int j=start;j<i;j++)if(!Clean(n[j],t[j])){valid=false;break;}
                // In the reverse roll the index travels from the extra to the
                // next unaccented main pulse (2P - P/3). The underlying hand
                // cycle still has to meet the full 2P limit above.
                double fingerGap=c.OuterRoll?Math.Min(recovery,5*p/3):recovery;
                if(!valid || !Fits(n,start,plan,fingerGap))continue;
                for(int j=start;j<i;j++){
                    var x=n[j];x.Lane=plan[j-start];n[j]=x;
                }
                matched++;
                a=i-1;
            }
            return matched;
        }
    }
}
