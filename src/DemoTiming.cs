using System;
using System.Collections.Generic;

namespace LaneReaderV2 {
    // Song time only. Building and testing a take never calls a keyboard API.
    public sealed class DemoTiming {
        struct Stroke {
            internal int Lane,Seq;
            internal double Press,Release;
        }
        readonly List<Stroke> strokes=new List<Stroke>();
        public int Count { get {return strokes.Count;} }
        public double At(int i){return strokes[i].Press;}
        public double Up(int i){return strokes[i].Release;}
        public int Lane(int i){return strokes[i].Lane;}
        public int Seq(int i){return strokes[i].Seq;}

        public int Start(double now,int startFloor){
            int lo=0,hi=Count;
            while(lo<hi){
                int mid=lo+(hi-lo)/2;
                if(At(mid)<now-.028 || Seq(mid)<=startFloor)lo=mid+1;
                else hi=mid;
            }
            return lo;
        }
        public void Build(IList<Note> notes,int lanes,bool holds,int seed,double jitterMs){
            strokes.Clear();
            if(notes==null || notes.Count<2)return;
            if(lanes!=4 && lanes!=6 && lanes!=8)throw new ArgumentOutOfRangeException("lanes");
            var rng=new Random(seed);
            double maxJitter=Math.Min(10,Math.Max(0,jitterMs))*.001;
            double drift=0;
            for(int a=1,b;a<notes.Count;a=b){
                double t=notes[a].HitTime;
                if(double.IsNaN(t) || double.IsInfinity(t) || (a>1 && t<notes[a-1].HitTime-.0004))
                    throw new ArgumentException("invalid timeline");
                b=a+1;
                while(b<notes.Count && Math.Abs(notes[b].HitTime-t)<=.0004)b++;
                // Shared onset per chord. A small, correlated shift varies the
                // feel without changing the order even during dense sweeps.
                double before=a>1?t-notes[a-1].HitTime:.25;
                double after=b<notes.Count?notes[b].HitTime-t:.25;
                double spacing=Math.Max(0,Math.Min(before,after));
                drift=.64*drift+.36*(rng.NextDouble()*2-1);
                double move=.45*drift+.55*(rng.NextDouble()*2-1);
                double down=t+Math.Min(maxJitter,.19*spacing)*move;
                int row=0;
                for(int j=a;j<b;j++){
                    var n=notes[j];
                    if(holds && j>1 && notes[j-1].HoldSeconds>0)continue;
                    if(n.Lane<0 || n.Lane>=lanes || (row&(1<<n.Lane))!=0)
                        throw new ArgumentException("invalid or duplicate lane");
                    row|=1<<n.Lane;
                    double dwell=.041+.030*rng.NextDouble()+.021*Math.Min(1,spacing/.19);
                    double up=down+dwell;
                    if(holds && n.HoldSeconds>0){
                        up=t+n.HoldSeconds;
                        for(int k=j+1;k<notes.Count && notes[k].HoldSeconds>0;k++)
                            up=Math.Max(up,notes[k].HitTime+notes[k].HoldSeconds);
                    }
                    strokes.Add(new Stroke{Seq=n.SeqId,Lane=n.Lane,Press=down,Release=up});
                }
            }
            double[] next=new double[lanes];
            for(int l=0;l<lanes;l++)next[l]=double.PositiveInfinity;
            for(int k=Count-1;k>=0;k--){
                Stroke s=strokes[k];
                double gap=next[s.Lane]-s.Press;
                if(gap<=0)throw new ArgumentException("overlapping lane");
                s.Release=Math.Min(s.Release,next[s.Lane]-Math.Min(.023,gap*.34));
                if(s.Release<=s.Press)s.Release=s.Press+Math.Min(.01,gap*.5);
                strokes[k]=s;
                next[s.Lane]=s.Press;
            }
        }
    }

    // No timers or worker thread. A slow frame must not replay a stale backlog.
    internal sealed class DemoCursor {
        readonly double[] upAt=new double[8];
        internal int DownMask {get;private set;}
        internal int Next {get;private set;}
        internal double Last {get;private set;}
        internal void Seek(DemoTiming take,double now,int floor,bool futureOnly=false){
            Next=take.Start(futureOnly?now+.029:now,floor);DownMask=0;Last=now;
        }
        internal bool Step(DemoTiming take,double now,int floor,out int lift,out int press){
            lift=press=0;
            if(double.IsNaN(now) || double.IsInfinity(now) || now<Last-.020 || now>Last+.16)return false;
            Last=now;
            for(int k=0;k<8;k++)if((DownMask&(1<<k))!=0 && now>=upAt[k]) lift|=1<<k;
            while(Next<take.Count && take.At(Next)<=now){
                int i=Next++,lane=take.Lane(i),bit=1<<lane;
                if(take.Seq(i)<=floor)continue;
                if(take.At(i)<now-.045)return false;
                if((press&bit)!=0)return false;
                if((DownMask&bit)!=0)lift|=bit;
                press|=bit;upAt[lane]=take.Up(i);
            }
            DownMask=(DownMask&~lift)|press;
            return true;
        }
    }
}
