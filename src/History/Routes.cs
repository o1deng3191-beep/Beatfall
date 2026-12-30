using System;
using System.Collections.Generic;
namespace LaneReaderV2 {
 public static partial class History {
    public static string Plan(int v,IList<Note> n,int l,Settings c,double[] times,Func<Note,double> window,bool normal,out int merged,out int conflicts,out int tails,out int pairs){
      // Start every audition with the unsnapped timeline and no old gesture flags.
      if(times==null || times.Length!=n.Count)throw new ArgumentException("Mismatched chart");
      for(int i=0;i<n.Count;i++){
          var x=n[i];x.HitTime=times[i];x.Lane=0;x.PulseAccent=x.LateAccent=false;x.RollSpacingSec=0;n[i]=x;
      }
      bool preserve=c.DownshiftLowKey && c.FingeringPreset!=1;
      pairs=0;
      switch(v){
      case 400: case 390: case 380: case 378: case 375: case 374: case 373: case 372: case 371: case 370: case 361: case 360:
        string result=PrecisePlan.Run(n,times,l,c,preserve,normal,out merged,out conflicts,out tails,out pairs,
          useGrid:v>=361, localRuns:v>=370, bridge:v>=371, repeatAccents:v>=372,
          lockPairs:v>=373, pulsePairs:v>=374, fixedPulse:v>=375, mixedPulse:v>=378,
          stableEdges:v>=380 && l>=6, completePhrases:v>=380);
        if(v==390){
            string detail=CandidateRankerPlan.Refine(n,times,l,c);
            return "v3.9 "+result.Substring(result.IndexOf(' ')+1)+" | "+detail;
        }
        if(v!=400)return result;
        int moved=GravityPlan.Apply(n,l,c);
        return "Gravity "+result.Substring(result.IndexOf(' ')+1)+" | 重力归位 "+moved;
      case 260: return Legacy(n,l,c,out merged,out conflicts,out tails);
      case 270:
      {
        merged=V270.DoublePressMerge.Apply(n,c.MergeRollMs,c.HoldSupport,l);
        var r=V270.AdofaiNativePlanner.Assign(n,l,c.DownshiftLowKey,c.SingleTapMaxBpm,c.SingleHandChordMaxBpm,c.TwoKeyAltMaxBpm,c.FourKeyRollMaxBpm,c.SixKeyRollMaxBpm,c.OuterRoll,c.HoldSupport,c);
        conflicts=V270.DoublePressMerge.EnforceConstraints(n,l,c.HoldSupport,out tails);
        return r.Summary;
      }
      case 280:
      {
        merged=V280.DoublePressMerge.Apply(n,c.MergeRollMs,c.HoldSupport,l);
        var r=V280.AdofaiNativePlanner.Assign(n,l,c.DownshiftLowKey,c.SingleTapMaxBpm,c.SingleHandChordMaxBpm,c.TwoKeyAltMaxBpm,c.FourKeyRollMaxBpm,c.SixKeyRollMaxBpm,c.OuterRoll,c.HoldSupport,c);
        conflicts=V280.DoublePressMerge.EnforceConstraints(n,l,c.HoldSupport,out tails);
        return r.Summary;
      }
      case 281:
      {
        merged=V281.DoublePressMerge.Apply(n,c.MergeRollMs,c.HoldSupport,l);
        var r=V281.AdofaiNativePlanner.Assign(n,l,c.DownshiftLowKey,c.SingleTapMaxBpm,c.SingleHandChordMaxBpm,c.TwoKeyAltMaxBpm,c.FourKeyRollMaxBpm,c.SixKeyRollMaxBpm,c.OuterRoll,c.HoldSupport,c);
        conflicts=V281.DoublePressMerge.EnforceConstraints(n,l,c.HoldSupport,out tails);
        return r.Summary;
      }
      case 290:
      {
        merged=V290.DoublePressMerge.Apply(n,c.MergeRollMs,c.HoldSupport,l);
        var r=V290.AdofaiNativePlanner.Assign(n,l,c.DownshiftLowKey,c.SingleTapMaxBpm,c.SingleHandChordMaxBpm,c.TwoKeyAltMaxBpm,c.FourKeyRollMaxBpm,c.SixKeyRollMaxBpm,c.OuterRoll,c.HoldSupport,c);
        conflicts=V290.DoublePressMerge.EnforceConstraints(n,l,c.HoldSupport,out tails);
        return r.Summary;
      }
      case 291:
      {
        merged=V291.DoublePressMerge.Apply(n,c.MergeRollMs,c.HoldSupport,l);
        var r=V291.AdofaiNativePlanner.Assign(n,l,c.DownshiftLowKey,c.SingleTapMaxBpm,c.SingleHandChordMaxBpm,c.TwoKeyAltMaxBpm,c.FourKeyRollMaxBpm,c.SixKeyRollMaxBpm,c.OuterRoll,c.HoldSupport,c);
        conflicts=V291.DoublePressMerge.EnforceConstraints(n,l,c.HoldSupport,out tails);
        return r.Summary;
      }
      case 300:
      {
        merged=V300.DoublePressMerge.Apply(n,c.MergeRollMs,c.HoldSupport,l);
        var r=V300.AdofaiNativePlanner.Assign(n,l,c.DownshiftLowKey,c.SingleTapMaxBpm,c.SingleHandChordMaxBpm,c.TwoKeyAltMaxBpm,c.FourKeyRollMaxBpm,c.SixKeyRollMaxBpm,c.OuterRoll,c.HoldSupport,c);
        conflicts=V300.DoublePressMerge.EnforceConstraints(n,l,c.HoldSupport,out tails);
        return r.Summary;
      }
      case 310:
      {
        merged=V310.DoublePressMerge.Apply(n,c.MergeRollMs,c.HoldSupport,l,preserve);
        var r=V310.AdofaiNativePlanner.Assign(n,l,c.DownshiftLowKey,c.SingleTapMaxBpm,c.SingleHandChordMaxBpm,c.TwoKeyAltMaxBpm,c.FourKeyRollMaxBpm,c.SixKeyRollMaxBpm,c.OuterRoll,c.HoldSupport,c);
        conflicts=V310.DoublePressMerge.EnforceConstraints(n,l,c.HoldSupport,out tails);
        return r.Summary;
      }
      case 320:
      {
        merged=V320.DoublePressMerge.Apply(n,c.MergeRollMs,c.HoldSupport,l,preserve);
        var r=V320.AdofaiNativePlanner.Assign(n,l,c.DownshiftLowKey,c.SingleTapMaxBpm,c.SingleHandChordMaxBpm,c.TwoKeyAltMaxBpm,c.FourKeyRollMaxBpm,c.SixKeyRollMaxBpm,c.OuterRoll,c.HoldSupport,c);
        conflicts=V320.DoublePressMerge.EnforceConstraints(n,l,c.HoldSupport,out tails);
        return r.Summary;
      }
      case 321:
      {
        merged=V321.DoublePressMerge.Apply(n,c.MergeRollMs,c.HoldSupport,l,preserve);
        var r=V321.AdofaiNativePlanner.Assign(n,l,c.DownshiftLowKey,c.SingleTapMaxBpm,c.SingleHandChordMaxBpm,c.TwoKeyAltMaxBpm,c.FourKeyRollMaxBpm,c.SixKeyRollMaxBpm,c.OuterRoll,c.HoldSupport,c);
        conflicts=V321.DoublePressMerge.EnforceConstraints(n,l,c.HoldSupport,out tails);
        return r.Summary;
      }
      case 322:
      {
        merged=V322.DoublePressMerge.Apply(n,c.MergeRollMs,c.HoldSupport,l,preserve);
        var r=V322.AdofaiNativePlanner.Assign(n,l,c.DownshiftLowKey,c.SingleTapMaxBpm,c.SingleHandChordMaxBpm,c.TwoKeyAltMaxBpm,c.FourKeyRollMaxBpm,c.SixKeyRollMaxBpm,c.OuterRoll,c.HoldSupport,c);
        conflicts=V322.DoublePressMerge.EnforceConstraints(n,l,c.HoldSupport,out tails);
        return r.Summary;
      }
      case 330:
      {
        merged=V330.DoublePressMerge.Apply(n,c.MergeRollMs,c.HoldSupport,l,preserve,c.BeatPriority);
        var r=V330.AdofaiNativePlanner.Assign(n,l,c.DownshiftLowKey,c.SingleTapMaxBpm,c.SingleHandChordMaxBpm,c.TwoKeyAltMaxBpm,c.FourKeyRollMaxBpm,c.SixKeyRollMaxBpm,c.OuterRoll,c.HoldSupport,c);
        conflicts=V330.DoublePressMerge.EnforceConstraints(n,l,c.HoldSupport,out tails);
        return r.Summary;
      }
      default:
      {
        merged=DoublePressMerge.Apply(n,c.MergeRollMs,c.HoldSupport,l,preserve,c.BeatPriority);
        var r=AdofaiNativePlanner.Assign(n,l,c.DownshiftLowKey,c.SingleTapMaxBpm,c.SingleHandChordMaxBpm,c.TwoKeyAltMaxBpm,c.FourKeyRollMaxBpm,c.SixKeyRollMaxBpm,c.OuterRoll,c.HoldSupport,c);
        conflicts=DoublePressMerge.EnforceConstraints(n,l,c.HoldSupport,out tails);
        if(normal && v==342)pairs=V342.RhythmPairs.Apply(n,times,l,c,window);
        if(normal && VersionRules.Timed(v,l))pairs=RhythmPairs.Apply(n,times,l,c);
        return r.Summary;
      }
}}}}
