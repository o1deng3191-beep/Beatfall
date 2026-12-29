using System;
using System.Collections.Generic;

namespace LaneReaderV2 {
    // A 16-pulse phrase with short taps attached to pulses 0, 3 and 6.
    // Count hand changes by the underlying pulse. Counting the three extra
    // notes flips the next phrase and can strand a middle finger in the exit.
    internal static class RepeatedAccents {
        const int Pulses=16, NotesPerPhrase=Pulses+3;
        const double Eps=.00032;
        static bool Near(double value,double target) => Math.Abs(value-target)<=Eps;
        static bool Plain(Note n,double time) =>
            n.HitTime==time && !n.MidSpin && !n.PulseAccent && !n.LateAccent &&
            n.HoldSeconds<=0 && n.RollSpacingSec==0;

        static bool Phrase(IList<Note> notes,double[] times,int start,double p) {
            if(start+NotesPerPhrase>notes.Count)return false;
            int pos=start;
            for(int k=0;k<Pulses;k++){
                double expected=times[start]+p*k;
                if(!Plain(notes[pos],times[pos]) || !Near(times[pos],expected))return false;
                pos++;
                if(k==0 || k==3 || k==6){
                    if(!Plain(notes[pos],times[pos]) || !Near(times[pos],expected+p/5))return false;
                    pos++;
                }
            }
            return true;
        }

        // The incoming/outgoing stroke can be in another planner's phrase.
        // Validate real finger recovery before writing any lane.
        static bool Fits(IList<Note> n,int first,int[] plan,double recovery){
            int end=first+plan.Length;
            for(int k=0;k<plan.Length;k++){
                int i=first+k;
                for(int j=i-1;j>0 && n[i].HitTime-n[j].HitTime+Eps<recovery;j--){
                    if((j<first?n[j].Lane:plan[j-first])==plan[k])return false;
                }
                for(int j=end;j<n.Count && n[j].HitTime-n[i].HitTime+Eps<recovery;j++)
                    if(n[j].Lane==plan[k])return false;
            }
            return true;
        }
        public static void Apply(IList<Note> n,double[] t,int lanes,Settings c) {
            if(!c.BeatPriority || !c.DownshiftLowKey || c.FingeringPreset==1 ||
               c.SingleTapMaxBpm<=0 || c.TwoKeyAltMaxBpm<=0)return;
            double recovery=60.0/c.SingleTapMaxBpm;
            for(int a=1;a+2*NotesPerPhrase<=n.Count;a++){
                // Measure the pulse over both phrases to tolerate float clocks.
                double p=(t[a+NotesPerPhrase]-t[a])/Pulses;
                if(p<.08325 || p>.1001 || p+Eps<60.0/c.TwoKeyAltMaxBpm ||
                   2*p+Eps<recovery || !Near(t[a+1]-t[a],p/5) ||
                   !Phrase(n,t,a,p) || !Phrase(n,t,a+NotesPerPhrase,p))continue;
                int first=a, end=a+2*NotesPerPhrase;
                // Carry the phase back only through the immediate straight
                // pickup, never through a rest, roll, hold or previous dyad.
                while(first>1 && a-first<8 && Near(t[first]-t[first-1],p) &&
                      Plain(n[first-1],t[first-1]) &&
                      (first==2 || t[first-1]-t[first-2]>=p-Eps))first--;
                if(first>1 && (n[first-1].HoldSeconds>0 || t[first]-t[first-1]<1.5*p))continue;
                int[] plan=new int[end-first];
                bool right=((a-first)%2==0)==c.DominantRight;
                for(int i=first;i<end;i++){
                    bool extra=i+1<end && Near(t[i+1]-t[i],p/5);
                    plan[i-first]=KeyLayout.SlotToLane(right,extra && c.OuterRoll?2:1,lanes);
                    if(extra){
                        i++;
                        plan[i-first]=KeyLayout.SlotToLane(right,c.OuterRoll?1:2,lanes);
                    }
                    right=!right;
                }
                if(!Fits(n,first,plan,recovery))continue;
                for(int k=0;k<plan.Length;k++){
                    var note=n[first+k];
                    note.Lane=plan[k];
                    n[first+k]=note;
                }
                a=end-1;
            }
        }
    }
}
