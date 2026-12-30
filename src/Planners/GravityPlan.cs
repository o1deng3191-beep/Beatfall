using System;
using System.Collections.Generic;
namespace LaneReaderV2 {
    // A gesture carries the hand and the relative order of its fingers.
    // A sparse set of slots is packed toward the index, never sorted in time.
    internal static class GravityPlan {
        const double Row=.0004, Clock=.00010;
        struct Gesture {
            public int Start,End;
            public bool Right,Free,Chord;
            public int Width => End-Start;
        }

        static List<Gesture> Group(IList<Note> n,int half,double recovery) {
            var result=new List<Gesture>();
            double busy=double.NegativeInfinity;
            for(int i=1;i<n.Count;){
                var g=new Gesture{Start=i,Right=n[i].Lane>=half,Free=true};
                g.Chord=i+1<n.Count && n[i+1].HitTime-n[i].HitTime<=Row;
                int used=0;
                do {
                    Note x=n[i];
                    int bit=1<<x.Lane;
                    if(x.MidSpin || x.HoldSeconds>0 || n[i-1].HoldSeconds>0 ||
                       x.HitTime<=busy+Row || (used&bit)!=0 || (x.Lane>=half)!=g.Right)
                        g.Free=false;
                    used|=bit;
                    if(x.HoldSeconds>0)busy=Math.Max(busy,x.HitTime+x.HoldSeconds);
                    if(++i==n.Count)break;
                    double gap=n[i].HitTime-x.HitTime;
                    if(g.Chord) {
                        if(gap>Row)break;
                    } else if((n[i].Lane>=half)!=g.Right || gap+Clock>=recovery ||
                              (i+1<n.Count && n[i+1].HitTime-n[i].HitTime<=Row))break;
                } while(true);
                g.End=i;
                if(g.Width>half)g.Free=false;
                result.Add(g);
            }
            return result;
        }

        // Check both edges against the actual neighbouring gestures. An action
        // is committed atomically: never move only half of a pair or roll.
        static bool Clear(IList<Note> n,int start,int end,int i,int key,double recovery) {
            // Do not turn an intentional same-hand filler into an index jack.
            double active=Math.Max(.250,recovery);
            if(i==start && start>1 && n[start-1].Lane==key && n[i].HitTime-n[start-1].HitTime<active-Clock)return false;
            if(i==end-1 && end<n.Count && n[end].Lane==key && n[end].HitTime-n[i].HitTime<active-Clock)return false;
            for(int j=start-1;j>=1 && n[i].HitTime-n[j].HitTime+Clock<recovery;j--)
                if(n[j].Lane==key)return false;
            for(int j=end;j<n.Count && n[j].HitTime-n[i].HitTime+Clock<recovery;j++)
                if(n[j].Lane==key)return false;
            return true;
        }

        static int Pack(IList<Note> n,Gesture g,int lanes,double recovery,int[] keys) {
            if(!g.Free)return 0;
            int changed=0;
            for(int i=g.Start;i<g.End;i++){
                int rank=1, lane=n[i].Lane;
                for(int j=g.Start;j<g.End;j++)
                    if(g.Right?n[j].Lane<lane:n[j].Lane>lane)rank++;
                int key=KeyLayout.SlotToLane(g.Right,rank,lanes);
                keys[i-g.Start]=key;
                if(lane==key)continue;
                if(!Clear(n,g.Start,g.End,i,key,recovery))return 0;
                changed++;
            }
            if(changed!=0)for(int i=g.Start;i<g.End;i++){
                Note x=n[i];x.Lane=keys[i-g.Start];n[i]=x;
            }
            return changed;
        }

        // Only monotone sequential strokes may participate in a sweep.
        // This excludes chords, held fingers and intentional permutations.
        static bool Sweepable(IList<Note> n,Gesture g,double step) {
            if(!g.Free || g.Chord || g.Width<3 || step<=Row)return false;
            int sign=Math.Sign(n[g.Start+1].Lane-n[g.Start].Lane);
            for(int j=g.Start+1;j<g.End;j++){
                if(Math.Sign(n[j].Lane-n[j-1].Lane)!=sign ||
                   Math.Abs(n[j].HitTime-n[j-1].HitTime-step)>.04*step)return false;
            }
            return true;
        }
        static int Sweep(IList<Note> n,List<Gesture> groups,int lanes,int direction,double recovery) {
            int changes=0;
            for(int a=0;a+1<groups.Count;a++){
                var first=groups[a];
                if(first.Width<3)continue;
                int start=first.Start,w=first.Width;
                double step=n[start+1].HitTime-n[start].HitTime;
                if(!Sweepable(n,first,step))continue;
                int b=a+1;
                while(b<groups.Count){
                    var next=groups[b];
                    if(next.Width!=w || next.Right==groups[b-1].Right ||
                       Math.Abs(n[next.Start].HitTime-n[next.Start-1].HitTime-step)>.04*step ||
                       !Sweepable(n,next,step))break;
                    b++;
                }
                if(b-a<2)continue;
                // Keep an unsafe entry or exit in its original orientation
                // without discarding the entire sweep. Always trim whole hands.
                for(int trim=0;trim<4;trim++) {
                    int lo=a+(trim&1),hi=b-(trim>>1);
                    if(hi-lo<2)continue;
                    int done=TrySweep(n,groups,lo,hi,lanes,direction,recovery);
                    if(done<0)continue;
                    changes+=done;
                    break;
                }
                a=b-1;
            }
            return changes;
        }
        static int TrySweep(IList<Note> n,List<Gesture> groups,int a,int b,int lanes,
                            int direction,double recovery) {
            int start=groups[a].Start,end=groups[b-1].End,w=groups[a].Width;
            bool free=(start==1 || n[start].HitTime-n[start-1].HitTime+Clock>=recovery) &&
                      (end==n.Count || n[end].HitTime-n[end-1].HitTime+Clock>=recovery);
            bool right=free && (b-a)%2==0 ? direction==2 : groups[a].Right;
            // Each full cycle uses every selected finger once. Only the edge
            // gestures may interfere with attacks outside the proposed cycle.
            int[] cycle=new int[2*w];
            for(int j=0;j<cycle.Length;j++) {
                bool hand=j<w ? right : !right;
                bool outward=(direction==1)==hand;
                cycle[j]=KeyLayout.SlotToLane(hand,outward?j%w+1:w-j%w,lanes);
            }
            for(int i=start;i<end;i++){
                int key=cycle[(i-start)%cycle.Length];
                if(key!=n[i].Lane && !Clear(n,start,end,i,key,recovery))return -1;
                if(i-start>=cycle.Length && n[i].HitTime-n[i-cycle.Length].HitTime+Clock<recovery &&
                   n[i].Lane!=n[i-cycle.Length].Lane)return -1;
            }
            int changes=0;
            for(int i=start;i<end;i++){
                int key=cycle[(i-start)%cycle.Length];
                Note x=n[i];if(x.Lane==key)continue;
                x.Lane=key;n[i]=x;changes++;
            }
            return changes;
        }
        public static int Apply(IList<Note> n,int lanes,Settings c) {
            if(lanes<6 || n.Count<2)return 0;
            double recovery=60.0/Math.Max(80.0,c.SingleTapMaxBpm);
            var groups=Group(n,lanes/2,recovery);
            var keys=new int[lanes/2];
            int moved=0;
            foreach(var g in groups)moved+=Pack(n,g,lanes,recovery,keys);
            if(c.SweepDirection==1 || c.SweepDirection==2)
                moved+=Sweep(n,groups,lanes,c.SweepDirection,recovery);
            return moved;
        }
    }
}
