using System.Collections.Generic;
using System;

namespace LaneReaderV2
{
    public static partial class AdofaiNativePlanner
    {
        // Repeating short-long pairs near the limit are harder than a
        // straight stream of the same average BPM. Require four real pairs
        // so quantisation, pickups and one-off tempo changes stay separate.
        private static void MarkTightSwing(IList<Note> notes,List<Cluster> rows,
            int[] kind,double step,bool outer,ref int[] slots)
        {
            for(int a=0;a+7<rows.Count;a++){
                double fast=rows[a].DtNext, slow=rows[a+1].DtNext;
                if(fast<.7*step || fast>.94*step || slow<1.04*step ||
                   fast+slow>2.06*step || rows[a].DtPrev<.96*step)continue;
                int end=a;
                while(end+1<rows.Count){
                    Cluster x=rows[end],y=rows[end+1];
                    if(kind[end]>=SegExchange || kind[end+1]>=SegExchange ||
                       !PlainPulse(x) || !PlainPulse(y) || x.NoteCount!=1 || y.NoteCount!=1 ||
                       Math.Abs(x.DtNext-fast)>.025*step ||
                       (end>a && Math.Abs(x.DtPrev-slow)>.025*step))break;
                    end+=2;
                }
                if(end-a<8 || rows[end-1].DtNext<.96*step)continue;
                if(slots==null)slots=new int[notes.Count];
                int sign=1;
                for(int i=a;i<end;i+=2){
                    slots[rows[i].StartIdx]=sign*(outer?2:1);
                    slots[rows[i+1].StartIdx]=sign*(outer?1:2);
                    kind[i]=kind[i+1]=SegMixed;
                    sign=-sign;
                }
                a=end-1;
            }
        }

        private static bool IsIndexTap(IList<Note> notes, Cluster row, int lanes)
        {
            if(row.NoteCount!=1 || row.HasHoldHead || row.HasHoldTail)return false;
            int lane=notes[row.StartIdx].Lane;
            return lane==lanes/2 || lane==lanes/2-1;
        }

        // The segment classifiers can each be correct but share a short
        // boundary. Check the actual emitted fingers across that boundary.
        private static void LimitIndexRuns(IList<Note> notes,List<Cluster> rows,
            int lanes,double step,bool outer)
        {
            double budget=2*step*.9991;
            for(int i=0;i+2<rows.Count;i++){
                Cluster a=rows[i], b=rows[i+1], c=rows[i+2];
                if(c.Time-a.Time>=budget || !IsIndexTap(notes,a,lanes) ||
                   !IsIndexTap(notes,b,lanes) || !IsIndexTap(notes,c,lanes) ||
                   notes[a.StartIdx].Lane!=notes[c.StartIdx].Lane ||
                   notes[a.StartIdx].Lane==notes[b.StartIdx].Lane)continue;
                // Float and millisecond quantisation can straddle a real
                // 720 boundary. Preserve confirmed even streams only.
                if(a.IndexOnly && b.IndexOnly && c.IndexOnly &&
                   Math.Min(a.DtNext,b.DtNext)>=step*.976)continue;
                // A partial view into an existing multi-finger sweep is not
                // a standalone two-index phrase.
                if((i>0 && a.DtPrev<step*.9991 && !IsIndexTap(notes,rows[i-1],lanes)) ||
                   (i+3<rows.Count && c.DtNext<step*.9991 && !IsIndexTap(notes,rows[i+3],lanes)))continue;
                int start=a.DtNext<b.DtNext?i:i+1;
                // A two-finger flick at the end, or 2+2 in the middle. Never
                // add a lone middle finger inside a steady stream.
                if(TryIndexRoll(notes,rows,start,2,lanes,budget,outer))continue;
                if(TryIndexRoll(notes,rows,start,4,lanes,budget,outer))continue;
                TryIndexRoll(notes,rows,i,4,lanes,budget,outer);
            }
        }

        private static bool TryIndexRoll(IList<Note> notes,List<Cluster> rows,int start,
            int count,int lanes,double budget,bool outer)
        {
            int end=start+count;
            if(end>rows.Count)return false;
            bool lead=notes[rows[start].StartIdx].Lane>=lanes/2;
            if(count==2 && end<rows.Count && rows[end].DtPrev<budget*.90 &&
                (notes[rows[end].StartIdx].Lane>=lanes/2)==lead)return false;
            for(int j=start;j<end;j++){
                if(!IsIndexTap(notes,rows[j],lanes) ||
                    (j>start && rows[j].DtPrev>budget*.65))return false;
                int k=j-start;
                int slot=outer?2-k%2:1+k%2;
                int lane=KeyLayout.SlotToLane(k<2?lead:!lead,slot,lanes);
                double t=rows[j].Time;
                for(int n=start-1;n>=0 && t-rows[n].Time<budget;n--)
                    if(Uses(notes,rows[n],lane))return false;
                for(int n=end;n<rows.Count && rows[n].Time-t<budget;n++)
                    if(Uses(notes,rows[n],lane))return false;
            }
            for(int j=start;j<end;j++){
                int k=j-start, ix=rows[j].StartIdx;
                Note n=notes[ix];
                n.Lane=KeyLayout.SlotToLane(k<2?lead:!lead,outer?2-k%2:1+k%2,lanes);
                notes[ix]=n;
            }
            return true;
        }
    }
}

