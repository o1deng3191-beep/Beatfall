using System;
using System.Reflection;
using System.Collections.Generic;
using System.IO;
namespace LaneReaderV2 {
 public static partial class History {
    // Only call the three planning methods. Never register the old mod with UMM.
    static Assembly legacy;
    static Type Old(string name){return legacy.GetType("BeatfallLegacy260."+name,true);}
    static string Legacy(IList<Note> notes,int lanes,Settings c,out int merged,out int conflicts,out int tails){
        if(legacy==null){
            using(var s=typeof(History).Assembly.GetManifestResourceStream("Beatfall260"))
            using(var reader=new BinaryReader(s))legacy=Assembly.Load(reader.ReadBytes((int)s.Length));
        }
        var settings=Activator.CreateInstance(Old("Settings"));
        foreach(var field in settings.GetType().GetFields(BindingFlags.Public|BindingFlags.Instance)){
            var src=typeof(Settings).GetField(field.Name);
            if(src!=null && src.FieldType==field.FieldType && !field.IsInitOnly)field.SetValue(settings,src.GetValue(c));
        }
        var nt=Old("Note");
        var data=Array.CreateInstance(nt,notes.Count);
        var fields=nt.GetFields(BindingFlags.Public|BindingFlags.Instance);
        var srcFields=Array.ConvertAll(fields,f=>typeof(Note).GetField(f.Name));
        for(int i=0;i<notes.Count;i++){
            object source=notes[i],dest=Activator.CreateInstance(nt);
            for(int k=0;k<fields.Length;k++)fields[k].SetValue(dest,srcFields[k].GetValue(source));
            data.SetValue(dest,i);
        }
        var dm=Old("DoublePressMerge");
        merged=(int)dm.GetMethod("Apply").Invoke(null,new object[]{data,(double)c.MergeRollMs,c.HoldSupport,lanes});
        var res=Old("AdofaiNativePlanner").GetMethod("Assign").Invoke(null,new object[]{data,lanes,c.DownshiftLowKey,
            (double)c.SingleTapMaxBpm,(double)c.SingleHandChordMaxBpm,(double)c.TwoKeyAltMaxBpm,
            (double)c.FourKeyRollMaxBpm,(double)c.SixKeyRollMaxBpm,c.OuterRoll,c.HoldSupport,settings});
        var args=new object[]{data,lanes,c.HoldSupport,0};
        conflicts=(int)dm.GetMethod("EnforceConstraints").Invoke(null,args);
        tails=(int)args[3];
        var time=nt.GetField("HitTime");var lane=nt.GetField("Lane");
        for(int i=0;i<notes.Count;i++){
            var x=notes[i];var old=data.GetValue(i);
            x.HitTime=(double)time.GetValue(old);x.Lane=(int)lane.GetValue(old);notes[i]=x;
        }
        return (string)res.GetType().GetField("Summary").GetValue(res);
    }
 }
}
