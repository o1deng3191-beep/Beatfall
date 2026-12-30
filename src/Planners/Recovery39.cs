using System;
using System.Collections.Generic;

namespace LaneReaderV2 {
    internal static partial class CandidateRankerPlan {
        static double Gap(IList<Note> notes,double[] time,int i,int j){
            return Math.Min(Math.Abs(time[i]-time[j]),Math.Abs(notes[i].HitTime-notes[j].HitTime));
        }
        // Never borrow a finger during its recovery on either side of a
        // phrase. This includes the tail of the following hand movement.
        static bool Free(IList<Note> notes,double[] t,int[] keys,int at,int key,double one){
            for(int d=-1;d<=1;d+=2){
                for(int j=at+d;j>0 && j<t.Length;j+=d){
                    double min=Math.Abs(j-at)==1?Math.Max(one,.27):one;
                    if(Gap(notes,t,at,j)+ClockTolerance>=min)break;
                    if(keys[j]==key)return false;
                }
            }
            return true;
        }
        static void EaseRepeatedKeys(IList<Note> n,double[] t,int[] keys,bool[] locked,int half,double one,bool outer){
            // Recover a split row by moving its lone outlier to a free
            // finger on the majority hand. No extra attacks or time shifts.
            for(int a=1,b;a<keys.Length;a=b){
                b=a+1;
                while(b<keys.Length && n[b].HitTime-n[a].HitTime<=RowTolerance)b++;
                if(b-a<2 || b-a>half)continue;
                int right=0;bool keep=false;
                for(int i=a;i<b;i++){if(locked[i])keep=true;if(keys[i]>=half)right++;}
                if(keep || right==0 || right==b-a)continue;
                bool target=right*2>b-a;
                if(right*2==b-a)target=keys[a]>=half;
                if(Math.Min(right,b-a-right)!=1)continue;
                int odd=a;
                while((keys[odd]>=half)==target)odd++;
                for(int slot=1;slot<=half;slot++){
                    int key=KeyLayout.SlotToLane(target,slot,half*2);
                    if(Free(n,t,keys,odd,key,one)){keys[odd]=key;break;}
                }
            }
            // An over-limit single can continue the existing sweep by one
            // adjacent slot. Never invent an isolated ring/pinky attack.
            for(int i=2;i+1<t.Length;i++){
                if(locked[i] || n[i].HitTime-n[i-1].HitTime<=RowTolerance ||
                   n[i+1].HitTime-n[i].HitTime<=RowTolerance)continue;
                bool collision=false;
                for(int j=i-1;j>0 && Gap(n,t,i,j)<one*.56;j--)
                    if(keys[j]==keys[i]){collision=true;break;}
                if(!collision)continue;
                bool hand=keys[i]>=half;
                for(int side=-1;side<=1;side+=2){
                    int near=keys[i+side];
                    if((near>=half)!=hand || Gap(n,t,i,i+side)>one*.56)continue;
                    int next=near+(hand!=outer?1:-1)*(-side);
                    if(next==keys[i] || next<0 || next>=2*half || (next>=half)!=hand)continue;
                    if(Index(next,half) && !Index(keys[i],half))continue;
                    if(Free(n,t,keys,i,next,one)){keys[i]=next;break;}
                }
            }
        }
    }
}
