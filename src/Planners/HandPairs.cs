using System;
using System.Collections.Generic;

namespace LaneReaderV2 {
    // Final hand assignment, after the planner and all accent passes. A narrow
    // two-stroke gesture is indivisible for hand selection, NOT for timing.
    internal static class HandPairs {
        const double Row=.0004, Short=.0321, Reach=.170;
        static bool Free(IList<Note> n,int i){
            return i>0 && i<n.Count && !n[i].MidSpin && n[i].HoldSeconds<=0 &&
                   (i==1 || n[i-1].HoldSeconds<=0);
        }
        static bool Pair(IList<Note> n,int i){
            if(i+1>=n.Count || !Free(n,i) || !Free(n,i+1))return false;
            double d=n[i+1].HitTime-n[i].HitTime;
            if(d<0 || d>Short)return false;
            // Keep a real two-note row together even next to a fast roll.
            // Separate timed strokes require daylight at BOTH ends.
            double outside=d<=Row?Row:Math.Max(Short,1.75*d);
            return (i==1 || n[i].HitTime-n[i-1].HitTime>outside) &&
                   (i+2==n.Count || n[i+2].HitTime-n[i+1].HitTime>outside);
        }
        static bool Same(int a,int b,int lanes){return (a<lanes/2)==(b<lanes/2);}
        static bool Index(int a,int lanes){return a==lanes/2 || a==lanes/2-1;}

        // Only replan a split pair and its immediate entry/exit gestures.
        // Never turn a member of a dense roll into an isolated tap.
        public static void Apply(IList<Note> n,int lanes,Settings c){
            int count=n.Count;
            if(count<3)return;
            var width=new byte[count];
            var edit=new bool[count];
            double holdEnd=double.NegativeInfinity;
            for(int i=1;i<count;){
                if(n[i].HoldSeconds>0)holdEnd=Math.Max(holdEnd,n[i].HitTime+n[i].HoldSeconds);
                if(n[i].HitTime<holdEnd){i++;continue;}
                if(Pair(n,i)){
                    width[i]=2;
                    i+=2;
                }else{
                    if(Free(n,i) && (i==1 || n[i].HitTime-n[i-1].HitTime>Short) &&
                       (i+1==count || n[i+1].HitTime-n[i].HitTime>Short))width[i]=1;
                    i++;
                }
            }
            for(int i=1;i<count-1;i++){
                if(width[i]!=2 || (Same(n[i].Lane,n[i+1].Lane,lanes) && n[i].Lane!=n[i+1].Lane))continue;
                edit[i]=true;
                int a=i>2 && width[i-2]==2?i-2:i-1;
                if(width[a]!=0 && n[i].HitTime-n[i-1].HitTime<Reach)edit[a]=true;
                if(i+2<count && width[i+2]!=0 && n[i+2].HitTime-n[i].HitTime<Reach)edit[i+2]=true;
            }
            for(int i=1;i<count;){
                if(!edit[i]){i++;continue;}
                int end=i+width[i];
                while(end<count && edit[end] && n[end].HitTime-n[end-1].HitTime<Reach)end+=width[end];
                Solve(n,lanes,c,width,i,end);
                i=end;
            }
        }

        sealed class Path {
            public Path Prev;
            public int Start,A,B;
            public double Score;
            public int At(int i){
                Path p=this;
                while(p.Start>i)p=p.Prev;
                return i==p.Start?p.A:p.B;
            }
        }
        // Reusing a finger before it can recover is much worse than moving
        // a neighbouring tap. Tiny float deltas at 720 BPM must not flip phase.
        static double Reuse(double dt){
            if(dt<.090)return 10000+(.090-dt)*10000;
            if(dt<.120)return 100+(.120-dt)*500;
            return Math.Max(0,.160-dt)*300;
        }
        static double Cost(IList<Note> n,Path p,int start,int end,int i,int lane){
            double t=n[i].HitTime,cost=0;
            for(int j=i-1;j>0 && t-n[j].HitTime<Reach;j--){
                if(lane==(j>=start?p.At(j):n[j].Lane)){
                    cost+=Reuse(t-n[j].HitTime);
                    break;
                }
            }
            for(int j=end;j<n.Count && n[j].HitTime-t<Reach;j++){
                if(lane==n[j].Lane){
                    cost+=Reuse(n[j].HitTime-t);
                    break;
                }
            }
            return cost;
        }
        static void Solve(IList<Note> n,int lanes,Settings c,byte[] width,int start,int end){
            var states=new List<Path>{null};
            for(int i=start;i<end;i+=width[i]){
                var next=new List<Path>();
                bool pair=width[i]==2;
                int a=n[i].Lane,b=pair?n[i+1].Lane:-1;
                bool valid=!pair || (a!=b && Same(a,b,lanes));
                foreach(var prev in states){
                    void Try(int x,int y){
                        var p=new Path{Prev=prev,Start=i,A=x,B=y,Score=prev==null?0:prev.Score};
                        bool main=(x>=lanes/2)==c.DominantRight;
                        if(pair){
                            if(valid && !Same(a,x,lanes))p.Score+=9;
                            // If the planner left the final pair in a burst backwards,
                            // restore the user's roll direction along with the hand.
                            if(Index(x,lanes)==c.OuterRoll)p.Score+=4;
                            if(i>=3 && width[i-2]==2 && n[i].HitTime-n[i-2].HitTime<Reach &&
                               Same(i==start?n[i-2].Lane:prev.At(i-2),x,lanes))p.Score+=15;
                            if(i+2==end && end<n.Count && width[end]==2 &&
                               n[end].HitTime-n[i].HitTime<Reach && Same(n[end].Lane,x,lanes))p.Score+=15;
                            if(!main)p.Score+=2;
                        }else{
                            if(x!=a)p.Score+=Index(a,lanes)?12:1;
                            if(!Index(x,lanes))p.Score+=x==a?3:
                                (x==lanes/2+1 || x==lanes/2-2)?35:70;
                        }
                        if(i>1 && n[i].HitTime-n[i-1].HitTime<.125){
                            int last=i==start?n[i-1].Lane:prev.At(i-1);
                            if(Same(last,x,lanes))p.Score+=5;
                        }
                        p.Score+=Cost(n,p,start,end,i,x);
                        if(pair)p.Score+=Cost(n,p,start,end,i+1,y);
                        next.Add(p);
                    }
                    if(valid)Try(a,b);
                    for(int h=0;h<2;h++){
                        bool right=h==0?c.DominantRight:!c.DominantRight;
                        int index=KeyLayout.SlotToLane(right,1,lanes);
                        int middle=KeyLayout.SlotToLane(right,2,lanes);
                        int x=pair && c.OuterRoll?middle:index;
                        int y=!pair?-1:c.OuterRoll?index:middle;
                        if(x!=a || y!=b)Try(x,y);
                        if(!pair && middle!=a)Try(middle,-1);
                        // Use a ring finger only if the four central keys are
                        // occupied by an incoming/outgoing high-speed burst.
                        if(!pair && lanes>=6){
                            int ring=KeyLayout.SlotToLane(right,3,lanes);
                            if(ring!=a)Try(ring,-1);
                        }
                    }
                }
                next.Sort((x,y)=>x.Score.CompareTo(y.Score));
                if(next.Count>24)next.RemoveRange(24,next.Count-24);
                states=next;
            }
            for(Path p=states[0];p!=null;p=p.Prev){
                var note=n[p.Start];note.Lane=p.A;n[p.Start]=note;
                if(p.B>=0){note=n[p.Start+1];note.Lane=p.B;n[p.Start+1]=note;}
            }
        }
    }
}
