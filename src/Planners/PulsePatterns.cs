using System;
using System.Collections.Generic;

namespace LaneReaderV2
{
    public static partial class AdofaiNativePlanner
    {
        // Three pulses, first pulse subdivided: 1/2 + 1/2 + 1 + 1.
        // Keep the two attacks separate. The next cell starts on the other hand.
        private static void MarkSplitTriples(IList<Note> notes,List<Cluster> rows,
            int[] kind,double minStep,bool outer,ref int[] slots)
        {
            for(int a=0;a+15<rows.Count;a++){
                double step=rows[a+2].Time-rows[a].Time;
                if(step<Math.Max(.100,minStep)-1e-6 || step>=.120 ||
                   rows[a].DtPrev<.70*step)continue;
                int end=a;
                while(end+3<rows.Count){
                    bool ok=true;
                    for(int j=0;j<4;j++){
                        Cluster row=rows[end+j];
                        double expect=(j==1 || j==2) ? step*.5 : step;
                        if(row.NoteCount!=1 || row.HasHoldHead || row.HasHoldTail || kind[end+j]==SegMixed || kind[end+j]==SegExchange ||
                           ((end+j!=a) && Math.Abs(row.DtPrev-expect)>.032*step)){
                            ok=false;
                            break;
                        }
                    }
                    if(!ok)break;
                    end+=4;
                }
                if(end-a<16)continue;
                if(slots==null)slots=new int[notes.Count];
                int sign=1;
                for(int i=a;i<end;i+=4){
                    int ix=rows[i].StartIdx;
                    slots[ix]=sign*(outer?2:1);
                    slots[ix+1]=sign*(outer?1:2);
                    slots[ix+2]=-sign;
                    slots[ix+3]=sign;
                    for(int j=i;j<i+4;j++)kind[j]=SegMixed;
                    sign=-sign;
                }
                a=end-1;
            }
        }

        private static bool PlainPulse(Cluster c)
        {
            return !c.TimedRoll && !c.HasHoldHead && !c.HasHoldTail &&
                (c.NoteCount==1 || c.NoteCount==2);
        }

        // Choose the phase once per contiguous grid. A double occupies one
        // pulse, so it never changes the hand of the following single.
        private static void StabilizePulses(IList<Note> notes,List<Cluster> rows,int[] kind,
            int lanes,bool right,double minStep)
        {
            for(int a=0;a+5<rows.Count;a++){
                double step=rows[a].DtNext;
                if(step<Math.Max(.079,minStep-.001) || step>.110 ||
                   !PlainPulse(rows[a]) || kind[a]>=SegExchange)continue;
                int b=a, doubles=rows[a].NoteCount-1;
                while(b+1<rows.Count && Math.Abs(rows[b].DtNext-step)<.024*step &&
                    PlainPulse(rows[b+1]) && kind[b+1]<SegExchange){
                    b++;
                    doubles+=rows[b].NoteCount-1;
                }
                bool recognized=false;
                for(int i=a;i<=b;i++)
                    if(rows[i].NoteCount==2 && notes[rows[i].StartIdx+1].PulseAccent)recognized=true;
                if(!recognized || b-a<5 || doubles<2 || 2*doubles>b-a+2){a=b;continue;}
                // Avoid taking the first tap of a following fast roll.
                if(rows[b].DtNext<step*.72 && rows[b].NoteCount==1)b--;
                double best=double.MaxValue;
                bool lead=right;
                for(int phase=0;phase<2;phase++){
                    double cost=0;
                    int offHand=0, alternations=0, prev=-1, prevGap=0;
                    for(int i=a;i<=b;i++){
                        bool hand=((i-a+phase)%2==0)==right;
                        if(rows[i].NoteCount==2){
                            if(hand!=right)offHand++;
                            int gap=prev<0?0:i-prev;
                            if(gap%2==1 && gap==prevGap)alternations++;
                            prevGap=gap;
                            prev=i;
                        }
                        for(int j=0;j<rows[i].NoteCount;j++){
                            int lane=KeyLayout.SlotToLane(hand,j+1,lanes);
                            if(!Uses(notes,rows[i],lane))cost+=.025;
                            cost+=BoundaryCost(notes,rows,a,b,i,lane);
                        }
                    }
                    // Preserve the dominant chord unless repeated odd-length
                    // groups confirm the same change of hand at least twice.
                    if(offHand>0 && (alternations<2 || offHand*2>doubles))continue;
                    bool first=phase==0?right:!right;
                    bool last=((b-a+phase)%2==0)==right;
                    if((a>0 && rows[a].DtPrev<.165 && Uses(notes,rows[a-1],KeyLayout.SlotToLane(first,1,lanes))) ||
                       (b+1<rows.Count && rows[b].DtNext<.165 && Uses(notes,rows[b+1],KeyLayout.SlotToLane(last,1,lanes))))continue;
                    cost+=2*offHand;
                    if(cost<best){best=cost;lead=phase==0?right:!right;}
                }
                if(best<200){
                    for(int i=a;i<=b;i++){
                        for(int j=0;j<rows[i].NoteCount;j++){
                            int ix=rows[i].StartIdx+j;
                            Note stroke=notes[ix];
                            stroke.Lane=KeyLayout.SlotToLane(lead,lead?j+1:rows[i].NoteCount-j,lanes);
                            notes[ix]=stroke;
                        }
                        lead=!lead;
                    }
                }
                a=b;
            }
        }

        // A half-speed landing can otherwise steal the last finger from a
        // fast roll. Use full alternating groups and preserve both neighbours.
        private static void FitPulseBridges(IList<Note> notes,List<Cluster> rows,int lanes,bool outer,
                                            bool fixLanding,double recovery)
        {
            if(lanes<6)return;
            for(int a=2;a+8<rows.Count;a++){
                double step=rows[a].DtNext;
                if(step<.039 || step>.049 || Math.Abs(rows[a].DtPrev-2*step)>.04*step ||
                   rows[a-1].NoteCount!=1 || !PlainPulse(rows[a-1]))continue;
                int anchor=a-2;
                while(anchor>0 && a-anchor<5 && rows[anchor].NoteCount==1 && PlainPulse(rows[anchor]) &&
                    Math.Abs(rows[anchor].DtPrev-2*step)<.04*step)anchor--;
                bool fromGrid=rows[anchor].NoteCount==2 && notes[rows[anchor].StartIdx+1].PulseAccent;
                int b=a;
                while(b<rows.Count && PlainPulse(rows[b]) && rows[b].NoteCount==1 &&
                    Math.Abs(rows[b].DtNext-step)<.04*step)b++;
                if(b+1>=rows.Count || b-a<8 || !PlainPulse(rows[b]) ||
                   rows[b].DtNext<1.96*step)continue;
                int landing=b;
                while(landing+1<rows.Count && landing-b<5 && PlainPulse(rows[landing]) &&
                    rows[landing].NoteCount==1 && Math.Abs(rows[landing].DtNext-2*step)<.04*step)landing++;
                if(!fromGrid && (rows[landing].NoteCount!=2 || !notes[rows[landing].StartIdx+1].PulseAccent))continue;
                bool lead=notes[rows[a-1].StartIdx].Lane<lanes/2;
                bool exit=notes[rows[b].StartIdx].Lane>=lanes/2;
                // A roll between an accented grid and a landing chord may only
                // fit if the chord changes hands. Keep three fingers on each
                // full sweep and put the shorter two-finger group at the front.
                if(fromGrid && rows[b].NoteCount==2 && b-a==8 &&
                   rows[b].DtNext>=3.8*step && !rows[b+1].HasHoldTail){
                    int[] bridge=new int[10];
                    bool safe=true;
                    for(int k=0;k<10;k++){
                        bool side=k<2 || (k>=5 && k<8)?lead:!lead;
                        int pos=k<2?k:k<5?k-2:k<8?k-5:k-8;
                        int width=(k<2 || k>=8)?2:3;
                        int slot=k>=8?(side?1+pos:2-pos):(outer?width-pos:1+pos);
                        int key=KeyLayout.SlotToLane(side,slot,lanes);
                        int ix=rows[a].StartIdx+k;
                        double t=notes[ix].HitTime;
                        for(int q=a-1;q>=0 && t-rows[q].Time<3.8*step;q--)
                            if(Uses(notes,rows[q],key))safe=false;
                        for(int q=0;q<k;q++)
                            if(bridge[q]==key && t-notes[rows[a].StartIdx+q].HitTime<3.8*step)safe=false;
                        bridge[k]=key;
                    }
                    if(safe){
                        for(int k=0;k<10;k++){
                            int ix=rows[a].StartIdx+k;
                            Note n=notes[ix];n.Lane=bridge[k];notes[ix]=n;
                        }
                        // Return to index taps when two full pulses lead
                        // into another accent on the original hand.
                        if(b+3<rows.Count && PlainPulse(rows[b+1]) && PlainPulse(rows[b+2]) &&
                           rows[b+1].NoteCount==1 && rows[b+2].NoteCount==1 &&
                           Math.Abs(rows[b+1].DtNext-2*step)<.05*step &&
                           Math.Abs(rows[b+2].DtNext-2*step)<.05*step &&
                           !Uses(notes,rows[b+3],KeyLayout.SlotToLane(!lead,1,lanes))){
                            for(int k=1;k<=2;k++){
                                int ix=rows[b+k].StartIdx;
                                Note n=notes[ix];
                                n.Lane=KeyLayout.SlotToLane(k==1?lead:!lead,1,lanes);notes[ix]=n;
                            }
                        }
                        a=b;
                        continue;
                    }
                }
                int count=b-a;
                // Maximise 3+3 groups, filling the remainder with 2+2.
                // A change of hand at the end determines group parity.
                int groups=(count+2)/3;
                if(((groups%2)==0)!=(lead==exit))groups++;
                if(2*groups>count)continue;
                int triples=count-2*groups;
                int[] plan=new int[count];
                bool ok=true;
                int j=0;
                for(int g=0;g<groups;g++){
                    int width=g<triples?3:2;
                    for(int k=0;k<width;k++,j++){
                        int lane=KeyLayout.SlotToLane(lead,outer?width-k:1+k,lanes);
                        plan[j]=lane;
                        for(int q=a-1;q>=0 && rows[a+j].Time-rows[q].Time<3.8*step;q--)
                            if(Uses(notes,rows[q],lane))ok=false;
                        for(int q=b;q<rows.Count && rows[q].Time-rows[a+j].Time<3.8*step;q++)
                            if(Uses(notes,rows[q],lane))ok=false;
                    }
                    lead=!lead;
                }
                if(!ok)continue;
                for(j=0;j<count;j++){
                    int ix=rows[a+j].StartIdx;
                    Note n=notes[ix];n.Lane=plan[j];notes[ix]=n;
                }
                // A refitted roll can leave the second finger of an old sweep
                // isolated. Only reset it when this is a single between two
                // opposite-hand taps and the index has time to recover.
                if(fixLanding && landing>=b+2 && rows[b+1].NoteCount==1 &&
                   (plan[count-1]>=lanes/2)!=exit && (notes[rows[b+1].StartIdx].Lane>=lanes/2)!=exit){
                    int ix=rows[b].StartIdx;
                    Note n=notes[ix];
                    int key=KeyLayout.SlotToLane(exit,1,lanes);
                    bool safe=n.Lane==KeyLayout.SlotToLane(exit,2,lanes) && !n.MidSpin;
                    for(int q=b-1;safe && q>=0 && rows[b].Time-rows[q].Time+.00045<recovery;q--)
                        if(Uses(notes,rows[q],key) || rows[q].HasHoldHead)safe=false;
                    for(int q=b+1;safe && q<rows.Count && rows[q].Time-rows[b].Time+.00045<recovery;q++)
                        if(Uses(notes,rows[q],key) || rows[q].HasHoldTail)safe=false;
                    if(safe){n.Lane=key;notes[ix]=n;}
                }
                a=b;
            }
        }

        // Two tight double-single bursts can exhaust both index fingers.
        // Fit a three-finger sweep on each side and let the next two singles
        // return to the first hand. Only accept a collision-free landing.
        private static void FitDoubleBursts(IList<Note> notes,List<Cluster> rows,int lanes,
            bool right,bool outer)
        {
            if(lanes<6)return;
            for(int a=0;a+6<rows.Count;a++){
                double step=rows[a].DtNext;
                if(step<.035 || step>=.045 || rows[a].NoteCount!=2 || rows[a+2].NoteCount!=2 ||
                    rows[a+6].DtNext<1.8*step)continue;
                bool ok=true;
                for(int j=0;j<=6;j++){
                    Cluster c=rows[a+j];
                    if(!PlainPulse(c) || c.NoteCount!=((j==0 || j==2)?2:1) ||
                        Math.Abs(c.Time-rows[a].Time-j*step)>.05*step)ok=false;
                }
                if(!ok)continue;
                for(int phase=0;phase<2;phase++){
                    bool lead=phase==0?right:!right;
                    int start=rows[a].StartIdx;
                    int[] plan=new int[9];
                    ok=true;
                    for(int k=0;k<9;k++){
                        // Two [index+middle] -> ring gestures, then a pair and a single.
                        bool hand=(k<3 || k==6 || k==7)?lead:!lead;
                        int slot;
                        if(k<6)slot=k%3==2?3:(hand?1+k%3:2-k%3);
                        else if(k<8)slot=outer?8-k:k-5;
                        else slot=1;
                        int lane=KeyLayout.SlotToLane(hand,slot,lanes);
                        int row=a+(k==0?0:k<4?k-1:k-2);
                        if(BoundaryCost(notes,rows,a,a+6,row,lane)>0)ok=false;
                        for(int prev=0;prev<k;prev++)
                            if(plan[prev]==lane && notes[start+k].HitTime-notes[start+prev].HitTime<.110)ok=false;
                        plan[k]=lane;
                    }
                    if(!ok)continue;
                    for(int k=0;k<9;k++){
                        Note note=notes[start+k];note.Lane=plan[k];notes[start+k]=note;
                    }
                    break;
                }
            }
        }
    }
}










