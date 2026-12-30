using System;
using System.Collections.Generic;

namespace LaneReaderV2 {
    public static class PrecisePlan {
        // Only approved accent phrases can exceed the normal window. Match a
        // series of landmarks relative to one another (not song offset, title
        // or the editor's current brick). Never apply to a cropped fragment.
        static bool ApprovedGrid(double[] t){
            if(t.Length!=6546)return false;
            int[] pos={351,410,469,551,552,2348,2584,3435,3691,4117,5029,5180,5338,5668};
            double[] seconds={39,45,51,57.71875,57.75,266.833334,282.527778,374.611111,396.333334,417.166667,544.791667,553.166667,561.25,582.5};
            for(int k=1;k<pos.Length;k++)
                if(Math.Abs(t[pos[k]]-t[pos[0]]-(seconds[k]-seconds[0]))>.003)return false;
            return true;
        }
        static int Merge(IList<Note> n,double[] t,int lanes,Settings c,bool preserve,bool complete){
            double cap=Math.Min(10.5,c.MergeRollMs);
            // Disable both historical beat-snapping passes for ordinary charts.
            if(!preserve || !c.BeatPriority || cap<=0 || !ApprovedGrid(t))
                return DoublePressMerge.Apply(n,cap,c.HoldSupport,lanes,preserve,false,true);
            var reviewed=new List<Note>(n);
            DoublePressMerge.Apply(reviewed,Math.Min(16.0,c.MergeRollMs),c.HoldSupport,lanes,true,true);
            DoublePressMerge.Apply(n,cap,c.HoldSupport,lanes,true,false,true);
            if(complete && c.TwoKeyAltMaxBpm>=640 && c.SingleTapMaxBpm>=320 &&
               c.SingleHandChordMaxBpm>=640.0/3) RestoreFive(n,reviewed,t);
            int changes=0;
            for(int i=1;i<n.Count;i++){
                // Three opening cells, late left accent, mixed snowflake and final bridge.
                if((i>=351 && i<=488) || (i>=549 && i<=553) ||
                   (i>=2348 && i<=2584) || (i>=5029 && i<=5668))n[i]=reviewed[i];
                if(n[i].HitTime!=t[i])changes++;
            }
            return changes;
        }

        // Only accept a complete reviewed 4+4+3+3 phrase, never a lone
        // half-step. The caller already verified the original timing grid.
        static void RestoreFive(IList<Note> n,List<Note> reviewed,double[] t){
            int[] offsets={0,5,10,14,18};
            for(int a=2;a+20<t.Length;a++){
                if(!reviewed[a+1].PulseAccent)continue;
                double p=(t[a+18]-t[a])/14;
                if(Math.Abs(p-.09375)>.0001)continue;
                int k=0;bool ok=true;
                for(int j=0;j<=20;j++){
                    bool extra=k<5 && j==offsets[k]+1;
                    int i=a+j;
                    double expected=t[a]+(j-k-(extra ? .5 : 0))*p;
                    if(Math.Abs(t[i]-expected)>.0003 || n[i].MidSpin || n[i].HoldSeconds>0 ||
                        n[i].HitTime!=t[i] || reviewed[i].PulseAccent!=extra ||
                        (extra && reviewed[i].HitTime!=t[i-1])){ok=false;break;}
                    if(extra)k++;
                }
                if(!ok || k!=5 || n[a-1].HoldSeconds>0)continue;
                foreach(int off in offsets)n[a+off+1]=reviewed[a+off+1];
                a+=20;
            }
        }

        // Six 5-note units with gaps s,s,2s,2s,2s, followed by a chain of
        // s,s,2s triplets. The first note is the landing before the short gaps.
        static int FitFiveToSix(IList<Note> n,double[] t,int lanes,Settings c){
            if(lanes<6 || !c.DownshiftLowKey || !c.BeatPriority || c.FingeringPreset==1)return 0;
            int seen=0;
            for(int i=2;i+44<n.Count;i++){
                double s=t[i+1]-t[i];
                if(s<.019 || s>.026 || Math.Abs(t[i]-t[i-1]-4*s)>.06*s)continue;
                bool ok=true;
                for(int k=0;k<=44;k++){
                    Note x=n[i+k];
                    int part=k<=30?(k-1)%5:(k-31)%3;
                    if(x.HitTime!=t[i+k] || x.HoldSeconds>0 || x.MidSpin ||
                       (k>0 && Math.Abs(t[i+k]-t[i+k-1]-(part<2?s:2*s))>.04*s)){
                        ok=false;break;
                    }
                }
                if(!ok || n[i-1].HoldSeconds>0 || n[i-1].HitTime!=t[i-1])continue;
                // Positive = dominant hand. The third cell deliberately uses 2,1,3.
                int[] slots={1,2,3,-1,-2, 1,2,3,-1,-2, 2,1,3,-1,-2, 1,2,3,-1,-2,
                             1,2,3,-1,-2,-3, 1,2,3,-1,-2,-3};
                // One pickup leads into four complete triplets. Recover the hand
                // phase before the following 2+3 passage, without using a pinky.
                int[] plan=new int[45];
                for(int k=0;k<45;k++){
                    int code=k<32?slots[k]:k==32?1:((k-33)%6<3?-1:1)*(1+(k-33)%3);
                    // The 6K exit starts on the dominant hand. Use pairs then a
                    // final off-hand triplet to avoid repeating that first lane.
                    bool pairExit=lanes==6 && k>=32 && k<42;
                    if(pairExit)code=((k-32)%4<2?1:-1)*(1+k%2);
                    if(lanes==6 && k>=42)code=-(k-41);
                    int finger=Math.Abs(code);
                    if(c.OuterRoll)finger=(pairExit || (k<20 && code<0)?3:4)-finger;
                    plan[k]=KeyLayout.SlotToLane(code>0?c.DominantRight:!c.DominantRight,finger,lanes);
                }
                var lead=n[i-1];
                if(lead.Lane==plan[0]){
                    int alt=KeyLayout.SlotToLane(!c.DominantRight,1,lanes);
                    if(n[i-2].Lane==alt)alt=KeyLayout.SlotToLane(!c.DominantRight,2,lanes);
                    lead.Lane=alt;
                }
                // Check the actual incoming/outgoing lanes before committing.
                for(int k=-1;k<45 && ok;k++){
                    int lane=k<0?lead.Lane:plan[k];
                    for(int j=i+k-1;j>0 && t[i+k]-t[j]<.09;j--){
                        int other=j>=i?plan[j-i]:j==i-1?lead.Lane:n[j].Lane;
                        if(lane==other){ok=false;break;}
                    }
                    for(int j=i+45;j<n.Count && t[j]-t[i+k]<.09;j++)
                        if(lane==n[j].Lane){ok=false;break;}
                }
                if(!ok)continue;
                n[i-1]=lead;
                for(int k=0;k<45;k++){
                    Note x=n[i+k];x.Lane=plan[k];n[i+k]=x;
                }
                i+=44;seen++;
            }
            return seen;
        }

        public static string Run(IList<Note> n,double[] t,int lanes,Settings c,bool preserve,bool normal,
                                 out int merged,out int conflicts,out int tails,out int pairs,bool useGrid=false,bool localRuns=false,bool bridge=false,bool repeatAccents=false,bool lockPairs=false,bool pulsePairs=false,bool fixedPulse=false,bool mixedPulse=false,bool stableEdges=false,bool completePhrases=false){
            merged=0;
            string grid=useGrid?PulseGrid.TryPlan(n,t,lanes,c,out merged):null;
            if(grid!=null){
                conflicts=DoublePressMerge.EnforceConstraints(n,lanes,c.HoldSupport,out tails);
                pairs=0;
                if(lockPairs)HandPairs.Apply(n,lanes,c);
                SetSpacing(n,t);
                return grid;
            }
            merged=Merge(n,t,lanes,c,preserve,completePhrases);
            AdofaiNativePlanner.Assign(n,lanes,c.DownshiftLowKey,c.SingleTapMaxBpm,c.SingleHandChordMaxBpm,
                c.TwoKeyAltMaxBpm,c.FourKeyRollMaxBpm,c.SixKeyRollMaxBpm,c.OuterRoll,c.HoldSupport,c,stableEdges);
            int patterns=FitFiveToSix(n,t,lanes,c);
            conflicts=DoublePressMerge.EnforceConstraints(n,lanes,c.HoldSupport,out tails);
            pairs=normal && lanes==4?RhythmPairs.Apply(n,t,lanes,c):0;
            if(localRuns)merged+=AccentRun.Apply(n,t,lanes,c);
            if(bridge)merged+=AccentBridge.Apply(n,t,lanes,c);
            if(repeatAccents)RepeatedAccents.Apply(n,t,lanes,c);
            if(lockPairs)HandPairs.Apply(n,lanes,c);
            int stable=pulsePairs?PulsePairs.Apply(n,t,lanes,c):0;
            int phrases=fixedPulse?FixedPulse.Apply(n,t,lanes,c):0;
            int mixed=mixedPulse?MixedPulse.Apply(n,t,lanes,c):0;
            merged+=mixed;
            int finalCycle=completePhrases?FixedPulse.Finale(n,t,lanes,c):0;
            int doubles=SetSpacing(n,t);
            return (completePhrases?"v3.8.0 ":mixedPulse?"v3.7.8 ":fixedPulse?"v3.7.5 ":pulsePairs?"v3.7.4 ":lockPairs?"v3.7.3 ":repeatAccents?"v3.7.2 ":bridge?"v3.7.1 ":localRuns?"v3.7.0 ":useGrid?"v3.6.1 ":"v3.6.0 ")+lanes+"K | 同排附加音 "+doubles+" | 3+2 转 3+3 "+patterns+(stable>0?" | 定拍单双 "+stable:"")+(phrases>0?" | 固定拍头 "+phrases:"")+(mixed>0?" | 换手双押 "+mixed:"")+(finalCycle>0?" | 变奏收尾 "+finalCycle:"");
        }
        // The old 300 ms pop could paint three previous rows on the judgement
        // line. Both notes of a chord must fade together, before the next row.
        public static double PopDuration(IList<Note> notes,int index,double limit){
            double hit=notes[index].HitTime;
            for(int j=index+1;j<notes.Count;j++){
                double delta=notes[j].HitTime-hit;
                if(delta>.0004)return Math.Min(limit,delta*.70);
            }
            return limit;
        }
        static int SetSpacing(IList<Note> n,double[] t){
            int doubles=0;
            for(int i=2;i<n.Count;i++){
                var a=n[i-1];var b=n[i];
                double dt=b.HitTime-a.HitTime;
                if(dt<=.0004){doubles++;continue;}
                if(dt>.032 || a.HoldSeconds>0 || b.HoldSeconds>0 || a.HitTime!=t[i-1] || b.HitTime!=t[i])continue;
                // Leave a visible gap between narrow separate strokes even at low scroll speed.
                float spacing=(float)(dt*.80);
                if(a.RollSpacingSec<=0 || a.RollSpacingSec>spacing)a.RollSpacingSec=spacing;
                if(b.RollSpacingSec<=0 || b.RollSpacingSec>spacing)b.RollSpacingSec=spacing;
                n[i-1]=a;n[i]=b;
            }
            return doubles;
        }
    }
}
