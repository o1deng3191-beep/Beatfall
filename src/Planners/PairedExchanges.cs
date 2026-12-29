using System;
using System.Collections.Generic;

namespace LaneReaderV2
{
    public static partial class AdofaiNativePlanner
    {
        private const int SegExchange = 4;
        private const int SegMixed = 5;

        // A short pair can be one timed cluster or two fast rows. The latter occurs
        // when the previous beat ends with two half-step taps. Count strokes, not rows.
        private static bool ExchangePair(IList<Note> notes, List<Cluster> rows, int a)
        {
            if(a>=rows.Count)return false;
            Cluster c=rows[a];
            if(c.HasHoldHead || c.HasHoldTail)return false;
            if(c.NoteCount==2)return c.TimedRoll;
            if(c.NoteCount!=1 || a+1>=rows.Count || rows[a+1].NoteCount!=1 ||
               rows[a+1].HasHoldHead || rows[a+1].HasHoldTail)return false;
            double gap=notes[c.StartIdx+1].HitTime-c.Time;
            return gap>SameRowEpsilon && gap<=.020001;
        }

        // Recognise (pair, single, single) and (pair, single, two half-steps).
        // In the second form the final two taps share a hand. Both forms transfer
        // the next pair to the opposite hand and have the same overall duration.
        private static int ExchangeEnd(IList<Note> notes,List<Cluster> rows,int a,
            double minStep,double reference,out double step,out bool split)
        {
            step=0; split=false;
            if(!ExchangePair(notes,rows,a))return -1;
            int tap=a+(rows[a].NoteCount==2?1:2);
            if(tap+2>=rows.Count)return -1;
            for(int i=tap;i<=tap+1;i++)
                if(rows[i].NoteCount!=1 || rows[i].HasHoldHead || rows[i].HasHoldTail)return -1;
            int end=tap+2;
            if(!ExchangePair(notes,rows,end)){
                if(rows[end].NoteCount!=1 || rows[end].HasHoldHead || rows[end].HasHoldTail ||
                   !ExchangePair(notes,rows,end+1))return -1;
                split=true;
                end++;
            }
            double t=rows[a].Time;
            step=(rows[end].Time-t)/3.0;
            if(step<Math.Max(.095,minStep)-1e-6 || step>.22 ||
               (reference>0 && Math.Abs(step-reference)>.065*reference))return -1;
            if(Math.Abs(rows[tap].Time-t-step)>.065*step ||
               Math.Abs(rows[tap+1].Time-t-2*step)>.065*step ||
               (split && Math.Abs(rows[tap+2].Time-t-2.5*step)>.05*step))return -1;
            return end;
        }

        // Same pulse, two different openings: a close pair and two taps, or
        // four separate taps at 0, 1/2, 1 and 2. Count a pair as one hand
        // gesture, but count the half-beat subdivision as a separate hand.
        static int MixedCell(IList<Note> notes,List<Cluster> rows,int[] kind,int a,
            double minStep,double reference,out double step,out bool pair)
        {
            step=0; pair=false;
            if(a+3>=rows.Count)return -1;
            pair=ExchangePair(notes,rows,a);
            int end=a+(pair && rows[a].NoteCount==2?3:4);
            if(end>=rows.Count)return -1;
            // The fourth tap may be replaced by the next pair one step early.
            bool shortLead=!pair && ExchangePair(notes,rows,end-1);
            if(shortLead)end--;
            for(int i=a;i<end;i++){
                Cluster c=rows[i];
                if(kind[i]==SegExchange || kind[i]==SegMixed || c.HasHoldHead || c.HasHoldTail ||
                   (c.NoteCount!=1 && !(i==a && pair)))return -1;
            }
            double start=rows[a].Time;
            step=(rows[end].Time-start)/(shortLead?2:3);
            if(step<Math.Max(.120,minStep)-1e-6 || step>.21 ||
               (reference>0 && Math.Abs(step-reference)>.065*reference))return -1;
            if(shortLead){
                if(Math.Abs(rows[a+1].Time-start-.5*step)>.04*step ||
                   Math.Abs(rows[a+2].Time-start-step)>.055*step ||
                   rows[a].DtPrev<step*.80 || rows[a+2].Time-start<.12-1e-6)return -1;
                return end;
            }
            if(Math.Abs(rows[end-2].Time-start-step)>.055*step ||
               Math.Abs(rows[end-1].Time-start-2*step)>.055*step)return -1;
            if(!pair && (Math.Abs(rows[a+1].Time-start-.5*step)>.04*step ||
                rows[a].DtPrev<step*.80 || rows[end-2].Time-start<.12-1e-6))return -1;
            return end;
        }

        static void MarkMixedSingles(IList<Note> notes,List<Cluster> rows,int[] kind,
            double minStep,bool outer,ref int[] slots)
        {
            for(int a=0;a+6<rows.Count;a++){
                double period=0;
                int end=a, pairs=0, singles=0;
                while(true){
                    bool pair;double step;
                    int next=MixedCell(notes,rows,kind,end,minStep,period,out step,out pair);
                    if(next<0)break;
                    if(period==0)period=step;
                    if(pair)pairs++;else singles++;
                    end=next;
                }
                if(pairs==0 || singles==0)continue;
                if(slots==null)slots=new int[notes.Count];
                int sign=1;
                for(int i=a;i<end;){
                    bool pair;double step;
                    int next=MixedCell(notes,rows,kind,i,minStep,period,out step,out pair);
                    int ix=rows[i].StartIdx;
                    if(pair){
                        slots[ix]=sign*(outer?2:1); slots[ix+1]=sign*(outer?1:2);
                        slots[ix+2]=-sign; slots[ix+3]=sign;
                        sign=-sign;
                    }else if(rows[i+2].Time-rows[i].Time < 2*minStep*.9991){
                        // Two subdivisions fit inside one pulse. Above the configured
                        // ceiling, roll the first two on the same hand, then exchange.
                        slots[ix]=sign*(outer?2:1);
                        slots[ix+1]=sign*(outer?1:2);
                        slots[ix+2]=-sign;
                        if(next-i==4){
                            slots[ix+3]=sign;
                            sign=-sign;
                        }
                    }else{
                        slots[ix]=slots[ix+2]=sign;
                        slots[ix+1]=-sign;
                        if(next-i==3)sign=-sign;
                        else slots[ix+3]=-sign;
                    }
                    for(;i<next;i++)kind[i]=SegMixed;
                }
                // Include the landing pair even if the next beat accelerates.
                // Forcing it back onto the dominant hand here breaks the index alternation.
                if(ExchangePair(notes,rows,end) && kind[end]!=SegExchange){
                    int after=end+(rows[end].NoteCount==2?1:2);
                    if(after==rows.Count || rows[after].Time-rows[end].Time>=period*.88){
                        int ix=rows[end].StartIdx;
                        slots[ix]=sign*(outer?2:1);
                        slots[ix+1]=sign*(outer?1:2);
                        for(int j=end;j<after;j++)kind[j]=SegMixed;
                        end=after;
                        if(end<rows.Count && kind[end]==SegDp && rows[end].NoteCount==1 &&
                            !rows[end].HasHoldHead && !rows[end].HasHoldTail &&
                            Math.Abs(rows[end].Time-rows[end-1].Time-period)<.18*period &&
                            rows[end].DtNext>.88*period){
                            slots[rows[end].StartIdx]=-sign;
                            kind[end++]=SegMixed;
                        }
                    }
                }
                a=end-1;
            }
        }

        // Signed finger slots relative to the dominant hand. Confirm the whole
        // phrase before taking any rows away from the regular DP or fast roll.
        private static int[] MarkExchanges(IList<Note> notes,List<Cluster> rows,int[] kind,
            double minStep,bool outer,int depth)
        {
            int[] slots=null;
            for(int a=0;a+6<rows.Count;a++){
                int end=a, cells=0;
                bool anySplit=false;
                double period=0;
                while(true){
                    double s;bool split;
                    int next=ExchangeEnd(notes,rows,end,minStep,period,out s,out split);
                    if(next<0)break;
                    if(cells==0)period=s;
                    cells++; anySplit|=split; end=next;
                }
                if(cells<2 || !anySplit)continue;
                if(slots==null)slots=new int[notes.Count];
                int sign=1;
                for(int i=a;i<end;){
                    double s;bool split;
                    int next=ExchangeEnd(notes,rows,i,minStep,period,out s,out split);
                    int ix=rows[i].StartIdx;
                    slots[ix]=sign*(outer?2:1);
                    slots[ix+1]=sign*(outer?1:2);
                    slots[ix+2]=-sign;
                    slots[ix+3]=sign*((split && outer)?2:1);
                    if(split)slots[ix+4]=sign*(outer?1:2);
                    for(;i<next;i++)kind[i]=SegExchange;
                    sign=-sign;
                }
                // Keep a following rapid cascade in its own solver. A final
                // isolated pair, on the other hand, completes the exchange.
                int after=end+(rows[end].NoteCount==2?1:2);
                if(after==rows.Count || rows[after].Time-rows[end].Time>=period*.88){
                    int ix=rows[end].StartIdx;
                    slots[ix]=sign*(outer?2:1); slots[ix+1]=sign*(outer?1:2);
                    for(int i=end;i<after;i++)kind[i]=SegExchange;
                }
                else if(depth>=3){
                    // A compressed continuation has three strokes per step instead
                    // of three steps per beat. Do not split its repeated 3+3 rolls
                    // at a beat line in the middle of a group.
                    int stop=end;
                    while(stop+3<rows.Count && ExchangePair(notes,rows,stop) &&
                          rows[stop].NoteCount==1 && rows[stop+2].NoteCount==1 &&
                          !rows[stop+2].HasHoldHead && !rows[stop+2].HasHoldTail &&
                          kind[stop]==SegFastRoll && kind[stop+1]==SegFastRoll && kind[stop+2]==SegFastRoll &&
                          Math.Abs(rows[stop+2].Time-rows[stop].Time-.5*period)<.045*period &&
                          Math.Abs(rows[stop+3].Time-rows[stop].Time-period)<.045*period)
                        stop+=3;
                    if(stop-end>=6){
                        for(int i=end;i<stop;i++){
                            int j=(i-end)%3;
                            slots[rows[i].StartIdx]=sign*(outer?3-j:1+j);
                            kind[i]=SegExchange;
                            if(j==2)sign=-sign;
                        }
                        end=stop;
                    }
                }
                a=end-1;
            }
            MarkMixedSingles(notes,rows,kind,minStep,outer,ref slots);
            MarkSplitTriples(notes,rows,kind,minStep,outer,ref slots);
            MarkTightSwing(notes,rows,kind,minStep,outer,ref slots);
            return slots;
        }
    }
}





