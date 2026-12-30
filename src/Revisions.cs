using System;
using UnityEngine;
namespace LaneReaderV2 {
 public static partial class Plugin {
    static readonly int[] Revisions={260,270,280,281,290,291,300,310,320,321,322,330,341,342,343,344,360,361,370,371,372,373,374,375,378,380};
    static readonly string[] Descriptions={
        "惯用手双押与副手垫拍","固定单双押循环","长串双食指保护","轮指与双押衔接",
        "Fallen Symphony 长串优化","2.9.1 手序，测试时仍使用当前键位","复杂转接与换手","3.1.0 / 3.1.1  保留短轮指间隔",
        "双押夹单点循环","拆拍与换手","长短拍入口与收尾","雪花分组与重音",
        "3.4.0 / 3.4.1  双指上限与轮指衔接","中点伪双押，可能降低准度","全轨短二连换手，保留落点","4K 用 3.4.3，6K / 8K 用 3.4.1",
        "保留落点 · 默认合并上限 10.5 ms，已确认的特殊重音除外",
        "节拍分组 · 短补音主手双押，3+2 与 3+3 连续换手",
        "整段交互保护 · 四拍、六拍的同型补音用主手双押",
        "双押间的换手 · 隔拍单点回惯用手，下一组双押交给副手",
        "重复重音 · 短补音随主音换手，后续单点保持双食指交替",
        "同手双押 · 独立短二连留在同一只手，保留各自判定时间",
        "定拍单双交替 · 主手带补音，副手食指接拍，直道收尾不换相",
        "试用 · 三指短轮接双指交替，连续正拍双押固定主手",
        "定拍混合换手 · 连续双押转单点按拍换手，双押不占下一拍",
        "3.8 · 五组伪双押、三指轮指与直道衔接"};
    static string RevisionName(int v){
        if(v==400)return L10n.Tr("重力指法（开发中）");
        if(v==390)return L10n.Tr("3.9 实验指法");
        if(v==380)return "3.8";
        return (v/100)+"."+(v/10%10)+"."+(v%10);
    }
    static void SelectRevision(int id){
        Cfg.PlannerRevision=id;
        _planFingerprint="";
        ShowToast(id==390 || id==400 ? RevisionName(id) : L10n.Tr("指法")+" "+RevisionName(id));
    }
    // Experimental planners stay outside the version carousel.
    static void DrawTrial(int id,string title,string description){
        GUILayout.BeginHorizontal();
        if(Btn((Cfg.PlannerRevision==id?"● ":"")+L10n.Tr(title),GUILayout.Width(160f)))SelectRevision(id);
        L(description);
        GUILayout.EndHorizontal();
    }
    static void DrawRevisions(){
        bool experimental=Cfg.PlannerRevision==390 || Cfg.PlannerRevision==400;
        int ix=Array.IndexOf(Revisions,Cfg.PlannerRevision);
        if(ix<0 && !experimental){ix=Revisions.Length-1;Cfg.PlannerRevision=Revisions[ix];}
        GUILayout.BeginHorizontal();
        L("指法版本迭代",GUILayout.Width(155f));
        if(experimental){
            if(Btn("返回稳定版 3.8",GUILayout.Width(180f)))SelectRevision(380);
        }else{
            if(Btn("上一个",GUILayout.Width(95f)))SelectRevision(Revisions[(ix+Revisions.Length-1)%Revisions.Length]);
            if(Btn("下一个",GUILayout.Width(95f)))SelectRevision(Revisions[(ix+1)%Revisions.Length]);
        }
        GUILayout.EndHorizontal();
        for(int i=0;i<Revisions.Length;i++){
            if(i%4==0)GUILayout.BeginHorizontal();
            int id=Revisions[i];
            if(Btn((Cfg.PlannerRevision==id?"● ":"")+RevisionName(id),GUILayout.Width(105f)))SelectRevision(id);
            if(i%4==3 || i==Revisions.Length-1)GUILayout.EndHorizontal();
        }
        DrawTrial(390,"3.9 实验指法","按节奏挑选手序，优先保留指定解法");
        DrawTrial(400,"重力指法","开发中的指法，在4k中比较稳定");
        if(Cfg.PlannerRevision==390)L("3.9 · 参考高手指法，检查跨段同指连击");
        else if(Cfg.PlannerRevision==400)L("重力指法 · 实验模式，单点优先食指，轮指整组靠拢");
        else L(Descriptions[Array.IndexOf(Revisions,Cfg.PlannerRevision)]);
    }
 }
}
