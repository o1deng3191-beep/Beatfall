using System;
using System.Collections.Generic;
using UnityEngine;

namespace LaneReaderV2
{
    public static partial class Plugin
    {
        static readonly Color Ice = new Color(.26f,.88f,1f);
        static readonly Color Fire = new Color(1f,.57f,.23f);
        static readonly Color MissInk = new Color(1f,.28f,.36f);
        static readonly float[] impactAt=new float[8];
        static readonly float[] impactSpan=new float[8];
        static readonly string[] padLabels=new string[8];
        static string oldPadText;
        static int oldPadCount;
        static float breakTime=-100f, milestoneTime=-100f;
        static bool impactWarning;

        static void ClearVisualHits()
        {
            Array.Clear(impactSpan,0,impactSpan.Length);
            breakTime=milestoneTime=-100f;
        }

        // AddHit reports the margin only. Resolve the closest planned row using
        // the unshifted music clock. Never infer a hit from the falling sprite.
        internal static int FindHitRow(IList<Note> notes,double now,int seq)
        {
            if(notes==null || notes.Count<2 || double.IsNaN(now))return -1;
            int lo=1,hi=notes.Count;
            while(lo<hi){
                int m=(lo+hi)>>1;
                if(notes[m].HitTime<now)lo=m+1;else hi=m;
            }
            int k=lo;
            if(k==notes.Count || (k>1 && now-notes[k-1].HitTime<=notes[k].HitTime-now))k--;
            double dt=Math.Abs(notes[k].HitTime-now);
            if(dt>.14)return -1;
            // In a near tie let the game's floor break it. Midspins skip IDs.
            for(int j=Math.Max(1,k-2);j<Math.Min(notes.Count,k+3);j++)
                if(notes[j].SeqId==seq && Math.Abs(notes[j].HitTime-now)<=dt+.003){k=j;break;}
            while(k>1 && Math.Abs(notes[k-1].HitTime-notes[k].HitTime)<=.0004)k--;
            return k;
        }
        static void StampVisualHit()
        {
            if(Cfg==null || !Cfg.Enabled || !Cfg.StageVisuals)return;
            if(combo>0 && combo%50==0)milestoneTime=pulseTime;
            if(!Cfg.ShowHitEffects || Cfg.ImpactStrength<=0 || !Chart.Ready || _hidden)return;
            try{
                var n=Chart.Notes;
                int first=FindHitRow(n,Chart.RenderTime(),Chart.CurrentSeqId());
                if(first<0)return;
                int end=first+1;
                while(end<n.Count && Math.Abs(n[end].HitTime-n[first].HitTime)<=.0004)end++;
                float span=end<n.Count ? Mathf.Clamp((float)(n[end].HitTime-n[first].HitTime)*.84f,.018f,.126f):.126f;
                for(int j=first;j<end;j++){
                    int lane=n[j].Lane;
                    if(lane<0||lane>=8)continue;
                    impactAt[lane]=pulseTime;
                    impactSpan[lane]=span;
                }
            }catch(Exception ex){
                if(!impactWarning){impactWarning=true;Logger.Log("Beatfall impact unavailable: "+ex.Message);}
            }
        }
        static float Contact(int lane,float now)
        {
            float span=impactSpan[lane],age=now-impactAt[lane];
            if(!Cfg.ShowHitEffects || span<=0 || age<0 || age>=span)return 0;
            float a=1f-age/span;
            return a*a*Mathf.Clamp(Cfg.ImpactStrength,0f,1.4f);
        }
        static Color HandTint(int lane,int lanes)
        {
            Color body=NoteBodyColour(lane,lanes);
            body.a=1;
            return Color.Lerp(body,lane<lanes/2?Ice:Fire,.65f);
        }
        static void Rail(float x,float y,float xTop,float top,float thickness,Color edge,Color tint,float s)
        {
            // Fade the distant end, retaining a fine shadow on bright charts.
            float h=thickness*.5f;
            Color shadow=new Color(.01f,.035f,.10f,edge.a*.75f);
            Band(xTop-h-s,xTop+h+s,top,x-h-s,x+h+s,y,Fade(shadow,.12f),shadow);
            Color lit=Color.Lerp(edge,tint,.6f);
            lit.a=Mathf.Clamp01(edge.a*1.85f);
            Band(xTop-h*.58f,xTop+h*.58f,top,x-h,x+h,y,Fade(edge,.12f),lit);
            float f=Mathf.Min(.32f,122*s/Mathf.Max(y-top,1));
            float t=Mathf.Lerp(x,xTop,f);
            Band(t-h,t+h,Mathf.Lerp(y,top,f),x-h,x+h,y,Fade(tint,0),Fade(tint,edge.a));
        }
        static void StageTracks(Field field,float edge,float s)
        {
            if(Wash){PaperTracks(field,edge,s);return;}
            if(!StartInk())return;
            try {
                float half=field.Width*.5f,h=field.JudgeY-field.Top;
                float thick=Mathf.Max(1f,edge*.55f);
                for(int i=0;i<field.Lanes;i++){
                    float dx=LaneWanderX(i),dy=LaneWanderY(i);
                    float x=field.SlotCentre(i)+dx,y=field.JudgeY+dy;
                    float topX=field.View.Flat?x:field.Cx+dx,topW=field.View.Flat?half:0;
                    var tint=HandTint(i,field.Lanes);
                    var body=Fade(LaneBodyColour(i,field.Lanes),Cfg.LaneOpacity);
                    var col=LaneEdgeColour(i,field.Lanes);
                    Band(topX-topW,topX+topW,y-h,x-half,x+half,y,Fade(body,.18f),body);
                    Rail(x-half,y,topX-topW,y-h,thick,col,tint,s);
                    Rail(x+half,y,topX+topW,y-h,thick,col,tint,s);
                }
            } finally { EndInk(); }
        }

        // Only the narrow strike zone lights up. All alpha falls to zero
        // before the next row, including both members of a chord.
        static void StageBurst(float x,float y,float half,float s,float a,float age,Color tint)
        {
            float w=half*.92f;
            float high=(46+age*52)*s;
            Band(x-w*.84f,x+w*.84f,y-high,x-w,x+w,y,Fade(tint,0),Fade(tint,.52f*a));
            Band(x-w*.12f,x+w*.12f,y-high*.76f,x-w*.54f,x+w*.54f,y,Fade(tint,0),Fade(tint,.54f*a));
            float core=Mathf.Min(2*s,w*.12f);
            for(int sign=-1;sign<=1;sign+=2){
                float u=x+sign*w*.87f,v=x+sign*w;
                Band(u-core,u+core,y-high,v-1.6f*core,v+1.6f*core,y,Fade(tint,0),Fade(tint,.9f*a));
                Band(x+sign*w*.6f-core,x+sign*w*.6f+core,y-high*.50f,
                    x+sign*w*.28f-core,x+sign*w*.28f+core,y,Fade(tint,0),Fade(Color.white,.46f*a));
            }
            float spread=w*(.55f+.44f*age);
            var bright=Color.Lerp(tint,Color.white,.70f);
            Sweep(x-spread,y-2*s,spread,4*s,Fade(tint,0),Fade(bright,a));
            Sweep(x,y-2*s,spread,4*s,Fade(bright,a),Fade(tint,0));
            for(int j=0;j<3;j++){
                float side=j==0?-1:j==1?1:0;
                float px=x+w*side*(.46f+.27f*age);
                float py=y-(10+age*(34+j*12))*s;
                float r=(j==2?2.8f:1.6f)*s;
                Shard(px,py,r*1.9f,r*2.8f,Fade(tint,.44f*a));
                Shard(px,py,r,r*2.15f,Fade(bright,1.24f*a));
                if(j==2)Shard(px,py,5*r,r*.39f,Fade(bright,1.1f*a));
            }
        }

        static void StagePads(Field field,float s)
        {
            if(Wash){WashPads(field,s);return;}
            int lanes=field.Lanes;
            float w=field.Width,now=Time.unscaledTime;
            if(!StartInk())return;
            try{
                for(int i=0;i<lanes;i++){
                    float x=field.SlotCentre(i)+LaneWanderX(i);
                    float y=field.JudgeY+LaneWanderY(i);
                    Color tint=HandTint(i,lanes);
                    float a=Contact(i,now);
                    if(a>.004f)StageBurst(x,y,w*.5f,s,a,(now-impactAt[i])/impactSpan[i],tint);
                    if(!Cfg.ShowJudgeBoxes)continue;
                    float visibility=Mathf.Clamp01(Cfg.JudgeBoxColour.a/.22f);
                    if(visibility<.002f)continue;
                    float keyW=Mathf.Max(3f,w-4*s),left=x-keyW*.5f;
                    float padTop=y+6*s,h=(Cfg.ShowKeyLabels?35:9)*s;
                    float cut=Mathf.Min(6*s,keyW*.18f);
                    var rim=Color.Lerp(tint,Cfg.JudgeBoxColour,.21f);
                    rim.a=(.52f+.34f*a)*visibility;
                    CutBox(left,padTop+s,keyW,h,cut,new Color(.01f,.03f,.05f,.46f*visibility),Fade(rim,.90f));
                    var face=Color.Lerp(new Color(.028f,.057f,.108f),tint,.14f+.45f*a);
                    face.a=.91f*visibility;
                    float inset=Mathf.Min(s,keyW*.08f);
                    CutBox(left+inset,padTop+s,keyW-2*inset,h-inset,cut,face,new Color(.025f,.046f,.09f,.94f*visibility));
                    float strip=keyW*.405f;
                    Sweep(x-strip,padTop,strip,2*s,Fade(tint,0),Fade(tint,.95f*visibility));
                    Sweep(x,padTop,strip,2*s,Fade(tint,.95f*visibility),Fade(tint,0));
                    if(Cfg.ShowKeyLabels && keyW>50*s){
                        float sign=i<lanes/2?-1f:1f;
                        float d=x+sign*keyW*.355f;
                        int depth=i<lanes/2?lanes/2-i:i-lanes/2+1;
                        for(int b=0;b<depth;b++){
                            float bx=d+sign*(b-(depth-1)*.5f)*3.4f*s;
                            Band(bx+s,bx+2.5f*s,padTop+15*s,bx-s,bx+.5f*s,padTop+21*s,
                                Fade(tint,.86f*visibility),Fade(tint,.4f*visibility));
                        }
                    }
                }
            }finally{EndInk();}
            if(!Cfg.ShowKeyLabels)return;
            string custom=Cfg.GetCustomLabels(lanes);
            if(oldPadText!=custom || oldPadCount!=lanes){
                oldPadText=custom;oldPadCount=lanes;
                for(int i=0;i<lanes;i++)padLabels[i]=KeyLayout.KeyLabel(i,lanes,Cfg);
            }
            for(int i=0;i<lanes;i++){
                float a=Contact(i,now);
                float x=field.SlotCentre(i)+LaneWanderX(i);
                float y=field.JudgeY+LaneWanderY(i)+(6+1.4f*a)*s;
                var color=Color.Lerp(Cfg.LabelColour,Color.white,.4f+.48f*a);
                color.a=Mathf.Clamp01(Cfg.LabelColour.a*1.29f);
                string name=padLabels[i];
                int font=Mathf.RoundToInt(Mathf.Min((name.Length>=4?15:18)*s,.91f*w/Mathf.Max(1f,name.Length*.84f)));
                var r=new Rect(x-w*.5f,y,w,35*s);
                if(!Cfg.ShowJudgeBoxes){
                    r.y+=s;Type(ref padStyle,r,name,font,new Color(0,0,0,color.a*.78f),FontStyle.Bold);r.y-=s;
                }
                Type(ref padStyle,r,name,font,color,FontStyle.Bold);
            }
        }
    }
}
