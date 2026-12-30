using System;
using System.Collections.Generic;

namespace LaneReaderV2 {
    // Match on the unmodified time grid. A roll has three distinct strokes;
    // a grace note follows a main beat, without advancing the hand phase.
    internal static class FixedPulse {
        const double Eps=.00045;
        static bool Near(double d,double p){return Math.Abs(d-p)<=Eps;}
        static bool Grid(double p,Settings c){
            return p>=.080 && p<=.096 && p+Eps>=60.0/c.TwoKeyAltMaxBpm &&
                   2*p+Eps>=60.0/c.SingleTapMaxBpm;
        }
        static bool Commit(IList<Note> notes,double[] time,int a,List<int> keys,
                           double recovery,int lanes,Settings c){
            int b=a+keys.Count;
            if(a>1 && notes[a-1].HoldSeconds>0)return false;
            for(int i=a;i<b;i++){
                var x=notes[i];
                if(x.HitTime!=time[i] || x.HoldSeconds>0 || x.MidSpin ||
                   x.LateAccent || x.PulseAccent || x.RollSpacingSec>0)return false;
                // A signed slot describes a hand relative to the dominant one.
                int slot=keys[i-a];
                int lane=KeyLayout.SlotToLane(slot>0?c.DominantRight:!c.DominantRight,
                                               Math.Abs(slot),lanes);
                keys[i-a]=lane;
                for(int j=i-1;j>=1 && time[i]-notes[j].HitTime+Eps<recovery;j--)
                    if((j<a?notes[j].Lane:keys[j-a])==lane)return false;
                for(int j=b;j<notes.Count && notes[j].HitTime-time[i]+Eps<recovery;j++)
                    if(notes[j].Lane==lane)return false;
            }
            for(int i=a;i<b;i++){
                var x=notes[i];x.Lane=keys[i-a];notes[i]=x;
            }
            return true;
        }

        // Full-speed triples spaced P/2, P/2, P. Pin every triple to the
        // same three fingers and exit into a two-index stream. Require
        // repeated phrases and a terminal burst, not an isolated fast roll.
        static int Triples(IList<Note> n,double[] t,int lanes,Settings c){
            int count=0;
            for(int a=1;a+12<t.Length;a++){
                double p=(t[a+12]-t[a])/12;
                if(!Grid(p,c) || !Near(t[a+1]-t[a],p/2) ||
                   !Near(t[a+2]-t[a],p))continue;
                var keys=new List<int>();
                int cycles=0,i=a;
                while(i+12<t.Length && Near(t[i+12]-t[i],12*p)){
                    // Two rolls followed by a straight and a short rest.
                    if(!Match(t,i,p,Pickup))break;
                    Roll(keys,c);Roll(keys,c);
                    keys.AddRange(new[]{1,-1,1,-1,1,-1});
                    cycles++;i+=12;
                }
                if(cycles<2)continue;
                int burst=0;
                while(i+3<t.Length && Near(t[i+1]-t[i],p/2) &&
                      Near(t[i+2]-t[i],p) && Near(t[i+3]-t[i],2*p)){
                    Roll(keys,c);i+=3;burst++;
                }
                if(burst<3 || !Match(t,i,p,Exit))continue;
                keys.AddRange(new[]{1,-1,1,-1});
                // With reversed rolls, a middle-to-index pickup can leave
                // only 1.5 pulses for the index before the next plain tap.
                if(!Commit(n,t,a,keys,c.OuterRoll?1.5*p:2*p,lanes,c))continue;
                count++;a+=keys.Count-1;
            }
            return count;
        }
        // The last variation inserts a straight bridge before the burst and
        // lands on half-speed taps instead of the earlier syncopated exit.
        static readonly double[] Break={0,2,4,5,6,7,8,10,12};
        static readonly double[] Landing={0,2,4,6,8,10,12,13,14};
        public static int Finale(IList<Note> n,double[] t,int lanes,Settings c){
            if(!c.DownshiftLowKey || !c.BeatPriority || c.FingeringPreset==1 ||
               c.TripletStyle!=0 || c.SingleTapMaxBpm<=0 || c.TwoKeyAltMaxBpm<=0)return 0;
            int count=0;
            for(int a=1;a+24<t.Length;a++){
                double p=(t[a+12]-t[a])/12;
                if(!Grid(p,c) || !Near(t[a+1]-t[a],p/2))continue;
                int i=a;
                while(i+12<t.Length && Near(t[i+12]-t[i],12*p) && Match(t,i,p,Pickup))i+=12;
                if(i-a<24 || !Match(t,i,p,Break))continue;
                var keys=new List<int>();
                int start=a;
                // The incoming index stream and the pickup must share phase.
                while(start>1 && Near(t[start]-t[start-1],p))start--;
                if(start>1 && t[start]-t[start-1]<1.5*p)continue;
                for(int k=start;k<a;k++)keys.Add(((a-k)&1)==0?1:-1);
                for(int k=a;k<i;k+=12){
                    Roll(keys,c); Roll(keys,c);
                    keys.AddRange(new[]{1,-1,1,-1,1,-1});
                }
                keys.AddRange(new[]{1,-1,1,-1,1,-1,1,-1});
                i+=Break.Length-1;
                int burst=0;
                while(i+3<t.Length && Near(t[i+1]-t[i],p/2) &&
                      Near(t[i+2]-t[i],p) && Near(t[i+3]-t[i],2*p)){
                    Roll(keys,c);i+=3;burst++;
                }
                if(burst<3 || !Match(t,i,p,Landing))continue;
                int end=i+Landing.Length;
                while(end<t.Length && Near(t[end]-t[end-1],p))end++;
                if(end<t.Length && t[end]-t[end-1]<1.5*p)continue;
                for(int k=i;k<end;k++)keys.Add(((k-i)&1)==0?1:-1);
                if(!Commit(n,t,start,keys,c.OuterRoll?1.5*p:2*p,lanes,c))continue;
                count++;a=end-1;
            }
            return count;
        }

        static readonly double[] Pickup={0,.5,1,2,2.5,3,4,5,6,7,8,10};
        static readonly double[] Exit={0,2,3,4,6};
        static bool Match(double[] t,int a,double p,double[] pattern){
            if(a+pattern.Length>t.Length)return false;
            for(int k=1;k<pattern.Length;k++)
                if(!Near(t[a+k]-t[a],p*pattern[k]))return false;
            return true;
        }
        static void Roll(List<int> keys,Settings c){
            keys.Add(c.OuterRoll?2:1);
            keys.Add(c.OuterRoll?1:2);
            keys.Add(-1);
        }

        // A sustained main-hand clock at 2P. Each beat can have a short
        // extra at P/3 and/or a weak tap at P. Missing weak taps are rests:
        // alternating by note count would invert the next downbeat.
        static int Accents(IList<Note> n,double[] t,int lanes,Settings c){
            int count=0;
            for(int a=1;a+12<t.Length;a++){
                double p=(t[a+5]-t[a])/4;
                if(!Grid(p,c) || 2*p+Eps<60.0/c.SingleHandChordMaxBpm ||
                   !Near(t[a+1]-t[a],p/3) || !Near(t[a+2]-t[a],p) ||
                   !Near(t[a+3]-t[a],2*p) || !Near(t[a+4]-t[a],3*p) ||
                   !Near(t[a+6]-t[a+5],p/3))continue;
                int first=a;
                // Include just the straight pickup before the first accent.
                if(a>2 && Near(t[a]-t[a-1],p) && Near(t[a]-t[a-2],2*p))
                    first-=2;
                int i=first,beats=0,doubles=0,off=0,plain=0;
                var keys=new List<int>();
                // Compare neighbouring heads; multiplying a float-derived
                // interval over a long passage accumulates milliseconds.
                double previous=t[first]-2*p;
                while(i<t.Length && Near(t[i]-previous,2*p)){
                    double head=t[i++]; previous=head;
                    bool pair=i<t.Length && Near(t[i]-head,p/3);
                    keys.Add(pair && c.OuterRoll?2:1);
                    if(pair){keys.Add(c.OuterRoll?1:2);i++;doubles++;}
                    if(i<t.Length && Near(t[i]-head,p)){keys.Add(-1);i++;off++;}
                    else plain++;
                    beats++;
                }
                if(beats<48 || doubles<16 || off<12 || plain<12 ||
                   (i<t.Length && t[i]-t[i-1]<3*p))continue;
                if(!Commit(n,t,first,keys,c.OuterRoll?5*p/3:2*p,lanes,c))continue;
                count++;a=i-1;
            }
            return count;
        }
        public static int Apply(IList<Note> n,double[] t,int lanes,Settings c){
            if(!c.DownshiftLowKey || !c.BeatPriority || c.FingeringPreset==1 ||
               c.SingleTapMaxBpm<=0 || c.TwoKeyAltMaxBpm<=0)return 0;
            int changed=c.TripletStyle==0?Triples(n,t,lanes,c):0;
            if(c.SingleHandChordMaxBpm>0)changed+=Accents(n,t,lanes,c);
            return changed;
        }
    }
}
