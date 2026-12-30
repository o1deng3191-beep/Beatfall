using System;
using System.Collections.Generic;

namespace LaneReaderV2 {
    // A 3.9 plan is a lane-only refinement of a finished 3.8 plan.
    // The Lab model gets no write access to clocks, chords or hold metadata.
    internal static partial class CandidateRankerPlan {
        const double ClockTolerance=.00045;
        const double RowTolerance=.00040;

        // Recognise a reviewed phrase even with a different start offset or
        // editor brick index. The stored landmarks are independent of key mode.
        static bool[] Protected(IList<Note> notes,double[] t,double recovery) {
            bool[] locked=new bool[t.Length];
            int width=SampleAt[SampleAt.Length-1]+1;
            for(int a=1;a+width<=t.Length;a++){
                double span=(t[a+width-1]-t[a])*1e6;
                for(int p=0;p<Reviewed.Length;p++){
                    int[] mark=Reviewed[p];
                    if(Math.Abs(span-mark[mark.Length-1])>800)continue;
                    int j=0;
                    while(j<mark.Length && Math.Abs((t[a+SampleAt[j]]-t[a])*1e6-mark[j])<=800)j++;
                    if(j!=mark.Length)continue;
                    for(int k=a;k<a+width;k++)locked[k]=true;
                    break;
                }
            }
            double busy=double.NegativeInfinity;
            for(int i=1;i<t.Length;i++){
                Note n=notes[i];
                if(n.HoldSeconds>0 || n.HoldBeats>0 || n.MidSpin){
                    locked[i-1]=true;
                    busy=Math.Max(busy,t[i]+Math.Max(0,n.HoldSeconds)+recovery);
                }
                if(t[i]<=busy)locked[i]=true;
                // Preserve late accents, rolls and intentionally displayed
                // pseudo-chords, including pairs above the normal merge cap.
                if(n.PulseAccent || n.LateAccent || Math.Abs(t[i]-n.HitTime)>.0165)
                    locked[i-1]=locked[i]=true;
            }
            return locked;
        }

        sealed class Path {
            public int Start;
            public int[] Keys;
            public int[] Last;
            public double Score;
            public Path Prev;
        }
        static bool TooSoon(IList<Note> n,double[] raw,int i,int j,double recovery){
            if(j<=0)return false;
            double dt=Math.Min(raw[i]-raw[j],n[i].HitTime-n[j].HitTime);
            // Resist a new jack on consecutive notes even when the physical
            // limit alone would allow it. Leave deliberate slow taps alone.
            double minimum=(i==j+1)?Math.Max(recovery,Math.Min(.27,1.65*recovery)):recovery;
            return dt+ClockTolerance<minimum && n[i].Lane!=n[j].Lane;
        }
        static bool Index(int key,int half){return key==half || key==half-1;}

        // A candidate must respect the actual groups on screen. Do not use
        // an apparent improvement from silently joining or splitting notes.
        static bool Valid(IList<Note> n,double[] t,int a,int[] keys,RelStep[] steps,
                          RelStep[] reference,int half,double one,double two){
            int[] last=new int[half*2];
            for(int k=0;k<keys.Length;k++){
                int i=a+k,key=keys[k];
                if(steps[k].Finger<1 || steps[k].Finger>half ||
                   steps[k].MergedWithPrev!=reference[k].MergedWithPrev)return false;
                if(TooSoon(n,t,i,last[key],one))return false;
                last[key]=i;
                if(steps[k].MergedWithPrev){
                    if(k==0 || steps[k].IsDom!=steps[k-1].IsDom ||
                       steps[k].Finger>2 || steps[k-1].Finger>2 ||
                       (reference[k].IsDom && !steps[k].IsDom))return false;
                }
                // The learned preference for shallower fingers cannot turn
                // a high speed roll into a two-index stream.
                if(k>=2 && t[i]-t[i-2]+2*ClockTolerance<2*two &&
                   Index(key,half) && Index(keys[k-1],half) && Index(keys[k-2],half))return false;
                if(i>2 && i+2<t.Length && steps[k].Finger>1 && reference[k].Finger==1){
                    double low=double.MaxValue,high=0;
                    for(int q=i-1;q<=i+2;q++){
                        double delta=t[q]-t[q-1];low=Math.Min(low,delta);high=Math.Max(high,delta);
                    }
                    if(low+ClockTolerance>=two && high<=one+.012 && high-low<=.012)return false;
                }
                // On isolated attacks and starts, keep the lead index.
                if((i==1 || t[i]-t[i-1]>.32) && reference[k].IsDom &&
                   reference[k].Finger==1 && key!=n[i].Lane)return false;
                if(k>0 && t[i]-t[i-1]<=.0165 && steps[k].IsDom!=steps[k-1].IsDom &&
                    reference[k].IsDom==reference[k-1].IsDom)return false;
            }
            return true;
        }

        // Viterbi state carries the last use of EVERY lane, even if the
        // finger last appeared two or more phrases ago.
        static Path Join(IList<Note> n,double[] t,int a,int[] keys,int half,
                         double one,double two,List<Path> prev,double score){
            int[] first=new int[2*half],last=new int[2*half];
            for(int k=0;k<keys.Length;k++){
                int key=keys[k];
                if(first[key]==0)first[key]=a+k;
                last[key]=a+k;
            }
            double best=double.NegativeInfinity;Path parent=null;
            foreach(Path path in prev){
                bool safe=true;
                for(int key=0;key<first.Length;key++){
                    if(first[key]>0 && TooSoon(n,t,first[key],path.Last[key],one)){safe=false;break;}
                }
                if(!safe)continue;
                double value=path.Score+score;
                if(a>1){
                    int previous=path.Keys[path.Keys.Length-1],next=keys[0];
                    double dt=t[a]-t[a-1];
                    if((previous>=half)==(next>=half)){
                        if(dt<one*.85)value+=LinearWeights[21];
                        if(dt<one*.88 && previous==next)value+=LinearWeights[22];
                    }
                    if(dt+ClockTolerance<two && Index(previous,half) && Index(next,half) &&
                       (previous!=n[a-1].Lane || next!=n[a].Lane) &&
                       ((path.Keys.Length>1 && Index(path.Keys[path.Keys.Length-2],half)) ||
                         (keys.Length>1 && Index(keys[1],half))))continue;
                    if(dt<=.0165 && (previous>=half)!=(next>=half) &&
                       (n[a-1].Lane>=half)==(n[a].Lane>=half))continue;
                }
                if(value>best+.0001){best=value;parent=path;}
            }
            if(parent==null)return null;
            for(int k=0;k<last.Length;k++)if(last[k]==0)last[k]=parent.Last[k];
            return new Path{Start=a,Keys=keys,Last=last,Score=best,Prev=parent};
        }

        public static string Refine(IList<Note> notes,double[] raw,int lanes,Settings cfg){
            int count=notes.Count,half=lanes/2;
            if(count<9 || !cfg.DownshiftLowKey || !cfg.BeatPriority || cfg.FingeringPreset==1 ||
               cfg.TripletStyle!=0 || cfg.GallopStyle!=0 || cfg.SingleTapMaxBpm<=0 ||
               cfg.TwoKeyAltMaxBpm<=0 || (lanes!=4 && lanes!=6 && lanes!=8))
                return "保留自选解法";
            double one=60.0/Math.Max(80,cfg.SingleTapMaxBpm);
            double two=60.0/Math.Max(80,cfg.TwoKeyAltMaxBpm);
            double chord=60.0/Math.Max(80,cfg.SingleHandChordMaxBpm);
            double four=60.0/Math.Max(80,cfg.FourKeyRollMaxBpm);
            double six=60.0/Math.Max(80,cfg.SixKeyRollMaxBpm);
            double merge=.001*Math.Min(16.0,Math.Max(0,cfg.MergeRollMs));
            bool[] locked=Protected(notes,raw,one);
            var cuts=SplitNaturalSubphrases(raw,1,count,one,two,28);
            for(int i=cuts.Count-2;i>0;i--){
                int j=cuts[i];
                if(notes[j].HitTime-notes[j-1].HitTime<=RowTolerance || raw[j]-raw[j-1]<=merge+ClockTolerance)
                    cuts.RemoveAt(i);
            }
            Path origin=new Path{Last=new int[lanes]};
            var paths=new List<Path>{origin};
            var buf=new double[32];
            int protectedCount=0;
            for(int w=0;w+1<cuts.Count;w++){
                int a=cuts[w],len=cuts[w+1]-a;
                bool keep=len<6 || len>72;
                var basis=new RelStep[len];
                var times=new double[len];var beats=new double[len];var original=new int[len];
                for(int k=0;k<len;k++){
                    int i=a+k;Note note=notes[i];
                    original[k]=note.Lane;
                    bool right=note.Lane>=half;
                    basis[k]=new RelStep(right==cfg.DominantRight,
                        right?note.Lane-half+1:half-note.Lane,
                        k>0 && note.HitTime-notes[i-1].HitTime<=RowTolerance);
                    times[k]=raw[i];beats[k]=note.BeatPos;
                    if(locked[i])keep=true;
                }
                if(keep)protectedCount++;
                List<Candidate> candidates=keep?null:GenerateCandidates(times,basis,half,merge,
                    one,chord,two,four,six,cfg.OuterRoll,out _);
                var next=new List<Path>();
                for(int ci=0;ci<(keep?1:candidates.Count);ci++){
                    RelStep[] steps=ci==0?basis:candidates[ci].Steps;
                    int[] keys=original;
                    if(ci!=0){
                        keys=new int[len];
                        for(int k=0;k<len;k++)keys[k]=KeyLayout.SlotToLane(
                            steps[k].IsDom==cfg.DominantRight,steps[k].Finger,lanes);
                        if(!Valid(notes,raw,a,keys,steps,basis,half,one,two))continue;
                    }
                    double score=0;
                    if(!keep){
                        ExtractFeatures(times,beats,steps,buf,merge,one,two,four,six,false,false,0,9.9);
                        for(int j=0;j<32;j++)score+=LinearWeights[j]*buf[j];
                        if(ci==0)score+=.12;
                    }
                    var link=Join(notes,raw,a,keys,half,one,two,paths,score);
                    if(link!=null)next.Add(link);
                }
                if(next.Count==0)return "衔接保护 · 沿用 3.8";
                paths=next;
            }
            var winner=paths[0];
            foreach(var p in paths)if(p.Score>winner.Score+.0001)winner=p;
            int[] chosen=new int[count];
            for(Path p=winner;p!=origin;p=p.Prev)Array.Copy(p.Keys,0,chosen,p.Start,p.Keys.Length);
            // Check the actual stitched sequence before writing any keys.
            int changed=0;
            EaseRepeatedKeys(notes,raw,chosen,locked,half,one,cfg.OuterRoll);
            for(int i=1;i<count;i++){
                if(chosen[i]==notes[i].Lane)continue;
                if(locked[i])return "指定解法保护 · 沿用 3.8";
                for(int d=-1;d<=1;d+=2)
                    for(int j=i+d;j>=1 && j<count;j+=d){
                        int first=Math.Min(i,j),last=Math.Max(i,j);
                        if(Math.Min(raw[last]-raw[first],notes[last].HitTime-notes[first].HitTime)>.27+one)break;
                        if(chosen[i]==chosen[j] && TooSoon(notes,raw,last,first,one))return "连击保护 · 沿用 3.8";
                    }
                changed++;
            }
            for(int i=1;i<count;i++){
                if(notes[i].Lane==chosen[i])continue;
                Note x=notes[i];x.Lane=chosen[i];notes[i]=x;
            }
            return "保留 "+protectedCount+" 段 | 调整 "+changed+" 键";
        }
    }
}
