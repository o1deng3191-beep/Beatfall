using System;
using System.Collections.Generic;
namespace LaneReaderV2 {
    // P/6 pickup on top of an otherwise regular train. Group the pickup with
    // its head only after validating a complete phrase. The extra tile must
    // not flip the hands on the next beat. No map IDs or floor numbers.
    internal static class AccentRun {
        static bool Near(double delta, double expected) => Math.Abs(delta-expected)<.00038;
        public static int Apply(IList<Note> n,double[] t,int lanes,Settings c){
            if(!c.BeatPriority || !c.DownshiftLowKey || c.FingeringPreset==1 || c.MergeRollMs<=0)return 0;
            int count=0;
            for(int start=1;start+20<n.Count;start++){
                double p=t[start+2]-t[start];
                if(p<.08325 || p>.1001 || p+.0001<60.0/c.TwoKeyAltMaxBpm ||
                   !Near(t[start+1]-t[start],p/6) || (start>1 && t[start]-t[start-1]<1.5*p))continue;
                int head=start,groups=0;
                while(head+2<n.Count && Near(t[head+1]-t[head],p/6) &&
                      (t[head+1]-t[head])*1000<=c.MergeRollMs+.02){
                    int next=head+2;
                    while(next<n.Count && next-head<=7 && Near(t[next]-t[head],(next-head-1)*p))next++;
                    int pulses=next-head-2;
                    if(pulses!=4 && pulses!=6)break;
                    groups++;
                    head=next-1;
                }
                if(groups<4 || (head+1<n.Count && t[head+1]-t[head]<1.5*p))continue;
                bool clean=true;
                for(int i=start;i<=head;i++)
                    if(n[i].HitTime!=t[i] || n[i].HoldSeconds>0 || n[i].MidSpin ||
                       n[i].PulseAccent || n[i].LateAccent){clean=false;break;}
                if(!clean || (start>1 && n[start-1].HoldSeconds>0))continue;
                int right=KeyLayout.SlotToLane(c.DominantRight,1,lanes);
                int second=KeyLayout.SlotToLane(c.DominantRight,2,lanes);
                int left=KeyLayout.SlotToLane(!c.DominantRight,1,lanes);
                bool main=true;
                for(int i=start;i<=head;i++){
                    var x=n[i];
                    x.Lane=main?right:left;
                    x.RollSpacingSec=0;n[i]=x;
                    if(i<head && Near(t[i+1]-t[i],p/6)){
                        var tap=n[++i];tap.HitTime=x.HitTime;tap.Lane=second;tap.RollSpacingSec=0;
                        n[i]=tap;count++;
                    }
                    main=!main;
                }
                start=head;
            }
            return count;
        }
    }
}
