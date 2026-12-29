using System;
using System.Collections.Generic;
namespace LaneReaderV2.V322
{
    public static partial class AdofaiNativePlanner
    {
        // Search complete alternating hand groups around difficult transitions.
        // A finger used by a chord is busy just like one used by a single.
        private static bool Uses(IList<Note> notes, Cluster c, int lane)
        {
            for (int k=0;k<c.NoteCount;k++) if(notes[c.StartIdx+k].Lane==lane)return true;
            return false;
        }
        private static double Recovery(double dt)
        {
            if(dt<.090-1e-7) return 220+(.09-dt)*2000;
            if(dt<.118-1e-7) return (.118-dt)*230;
            return 0;
        }
        private static double BoundaryCost(IList<Note> notes,List<Cluster> rows,int a,int b,int i,int lane)
        {
            double t=rows[i].Time, cost=0;
            for(int j=a-1;j>=0 && t-rows[j].Time<.118;j--)
                if(Uses(notes,rows[j],lane)){cost+=Recovery(t-rows[j].Time);break;}
            for(int j=b+1;j<rows.Count && rows[j].Time-t<.118;j++)
                if(Uses(notes,rows[j],lane)){cost+=Recovery(rows[j].Time-t);break;}
            return cost;
        }
        private static void RefineTransitions(IList<Note> notes,List<Cluster> rows,int[] kind,
            int lanes,bool right,bool outer,double two,double four,double six)
        {
            int n=rows.Count;
            // When both neighbours need the same index, let the middle finger
            // supply the single side of a three-key row.
            for(int i=1;i+1<n;i++)
            {
                Cluster c=rows[i];
                if(c.NoteCount!=3 || c.HasHoldHead || c.HasHoldTail ||
                    rows[i-1].HasHoldHead || rows[i+1].HasHoldTail)continue;
                for(int k=c.StartIdx;k<c.StartIdx+3;k++){
                    int l=notes[k].Lane;
                    if(Math.Abs(l-(lanes-1)*.5)>.5)continue;
                    int alt=l<lanes/2?l-1:l+1;
                    if(Uses(notes,c,alt) || BoundaryCost(notes,rows,i,i,i,l)<200 ||
                       BoundaryCost(notes,rows,i,i,i,alt)>0)continue;
                    Note note=notes[k];note.Lane=alt;notes[k]=note;
                }
            }

            for(int i=0;i<n;i++){
                if(kind[i]!=SegFastRoll || !IsSingleRollable(rows[i]))continue;
                int a=i;
                while(i+1<n && kind[i+1]==SegFastRoll && IsSingleRollable(rows[i+1])
                    && rows[i].DtNext<two-1e-9)i++;
                if(i-a<2)continue;
                if((a>0 && (rows[a-1].HasHoldHead||rows[a-1].HasHoldTail)) ||
                   (i+1<n && (rows[i+1].HasHoldHead||rows[i+1].HasHoldTail)))continue;
                double cost=0;
                for(int j=a;j<=i;j++){
                    int l=notes[rows[j].StartIdx].Lane;
                    cost+=BoundaryCost(notes,rows,a,i,j,l);
                    for(int p=j-1;p>=a && rows[j].Time-rows[p].Time<.118;p--)
                        if(notes[rows[p].StartIdx].Lane==l){cost+=Recovery(rows[j].Time-rows[p].Time);break;}
                }
                if(cost>2) SolveGroups(notes,rows,a,i,lanes,right,outer,four,six,cost);
            }
            // A single placed either side of a three-key row may have no free
            // index. Fit the whole three-row gesture, including both neighbours.
            for(int i=1;i+1<n;i++){
                Cluster c=rows[i], prev=rows[i-1], next=rows[i+1];
                if(c.NoteCount!=3 || c.HasHoldHead || c.HasHoldTail ||
                   prev.HasHoldHead || prev.HasHoldTail || next.HasHoldHead || next.HasHoldTail)continue;
                for(int k=c.StartIdx;k<c.StartIdx+3;k++){
                    int lane=notes[k].Lane;
                    if(Math.Abs(lane-(lanes-1)*.5)>.5)continue;
                    bool side=lane>=lanes/2;
                    int mid=KeyLayout.SlotToLane(side,2,lanes);
                    if(Uses(notes,c,mid) || BoundaryCost(notes,rows,i,i,i,lane)<200)continue;
                    if(IsSingleRollable(prev) && IsSingleRollable(next) &&
                       notes[prev.StartIdx].Lane==lane && notes[next.StartIdx].Lane==mid &&
                       next.Time-prev.Time>=.118 && BoundaryCost(notes,rows,i,i+1,i,mid)==0 &&
                       BoundaryCost(notes,rows,i,i+1,i+1,lane)==0){
                        Note triple=notes[k], exit=notes[next.StartIdx];
                        triple.Lane=mid;exit.Lane=lane;
                        notes[k]=triple;notes[next.StartIdx]=exit;
                    }else if(IsSingleRollable(next) && notes[next.StartIdx].Lane==lane &&
                        BoundaryCost(notes,rows,i+1,i+1,i+1,mid)==0){
                        Note tap=notes[next.StartIdx];tap.Lane=mid;notes[next.StartIdx]=tap;
                    }
                }
            }
        }
        // DP state is the last complete group: hand and number of fingers.
        private static void SolveGroups(IList<Note> notes,List<Cluster> rows,int a,int b,int lanes,
            bool right,bool outer,double four,double six,double old)
        {
            int count=b-a+1, depth=lanes/2;
            double[,] score=new double[count+1,lanes];
            int[,] parent=new int[count+1,lanes];
            for(int j=1;j<=count;j++)for(int s=0;s<lanes;s++)score[j,s]=InfCost;
            for(int pos=0;pos<count;pos++)
            for(int hand=0;hand<=1;hand++)
            for(int size=1;size<=depth && pos+size<=count;size++)
            {
                bool r=hand==1;
                int idx=a+pos, state=hand*depth+size-1;
                double min=rows[idx].DtNext, local=0;
                for(int k=0;k<size;k++)
                {
                    int lane=KeyLayout.SlotToLane(r,outer?size-k:k+1,lanes);
                    Cluster c=rows[idx+k];
                    if(k==0 && pos==0 && a>0 && rows[a].DtPrev<.165 && Uses(notes,rows[a-1],lane))local+=1000;
                    if(pos+k==count-1 && b+1<rows.Count && rows[b].DtNext<.165 && Uses(notes,rows[b+1],lane))local+=1000;
                    local+=BoundaryCost(notes,rows,a,b,idx+k,lane);
                    if(notes[c.StartIdx].Lane!=lane)local+=.12;
                    if(k>0) min=Math.Min(min,c.DtPrev);
                }
                if(size>2 && min>=four)local+=4;
                if(size>3 && (min>=six || count<8 || rows[idx+size-1].Time-rows[idx].Time>3*six))continue;
                if(size==1 && pos+1<count)local+=1.8;
                if(pos+size<count && rows[idx+size-1].DtNext<.024)local+=1;
                if(rows[idx].BeatLevel>=3 && r!=right)local+=.3;
                if(pos==0){score[size,state]=local;parent[size,state]=-1;continue;}
                for(int prev=1;prev<=depth && prev<=pos;prev++){
                    int ps=(1-hand)*depth+prev-1;
                    double candidate=score[pos,ps]+local;
                    if(pos>prev)candidate+=Recovery(rows[idx].Time-rows[idx-prev-1].Time)*.04;
                    if(candidate<score[pos+size,state]){
                        score[pos+size,state]=candidate;
                        parent[pos+size,state]=ps;
                    }
                }
            }
            int end=0;
            for(int s=1;s<lanes;s++)if(score[count,s]<score[count,end])end=s;
            int[] path=new int[count];
            for(int j=count;j>0;){
                int size=end%depth+1;
                for(int k=0;k<size;k++)path[j-size+k]=KeyLayout.SlotToLane(end>=depth,outer?size-k:k+1,lanes);
                end=parent[j,end]; j-=size;
            }
            if(a>0 && rows[a].DtPrev<.165 && Uses(notes,rows[a-1],path[0]))return;
            if(b+1<rows.Count && rows[b].DtNext<.165 && Uses(notes,rows[b+1],path[count-1]))return;
            double actual=0;
            for(int j=0;j<count;j++){
                actual+=BoundaryCost(notes,rows,a,b,a+j,path[j]);
                for(int p=j-1;p>=0 && rows[a+j].Time-rows[a+p].Time<.118;p--)
                    if(path[p]==path[j]){actual+=Recovery(rows[a+j].Time-rows[a+p].Time);break;}
            }
            if(actual>=old-1e-6)return;
            for(int j=0;j<count;j++){
                int ix=rows[a+j].StartIdx;
                Note x=notes[ix]; x.Lane=path[j]; notes[ix]=x;
            }
        }
    }
}



