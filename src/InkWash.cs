using System;
using UnityEngine;

namespace LaneReaderV2
{
    public static partial class Plugin
    {
        static bool Wash => stageActive && Cfg.InkWash;
        static Color Soot(float a) => new Color(.026f,.026f,.026f,a);
        static Color Paper(float a) => new Color(.975f,.975f,.975f,a);
        // The source's opaque core is 70px tall within a 174px sample.
        static void Stroke(float left,float centre,float width,float weight,float u0,float u1,Color tint)
        {
            float extent=weight*2.48f;
            PrintMask(false,new Rect(left,centre-extent*.5f,width,extent),new Rect(u0,0,u1-u0,1),tint);
        }
        static void PaperTracks(Field field,float edge,float s)
        {
            if(!StartInk())return;
            try {
                float half=field.Width*.5f,h=field.JudgeY-field.Top;
                float fine=Mathf.Max(1f,edge*.40f);
                for(int i=0;i<field.Lanes;i++){
                    float dx=LaneWanderX(i),dy=LaneWanderY(i);
                    float x=field.SlotCentre(i)+dx,y=field.JudgeY+dy;
                    float tx=field.View.Flat?x:field.Cx+dx,tw=field.View.Flat?half:0;
                    float opacity=LaneEdgeColour(i,field.Lanes).a;
                    float body=LaneBodyColour(i,field.Lanes).a*Cfg.LaneOpacity;
                    Band(tx-tw,tx+tw,y-h,x-half,x+half,y,Soot(body*.22f),Soot(body));
                    for(int d=-1;d<=1;d+=2){
                        bool rim=(i==0 && d<0)||(i==field.Lanes-1 && d>0);
                        float u=tx+d*tw,v=x+d*half;
                        float w=fine*(rim?.89f:.54f);
                        Band(u-w*.5f-s,u+w*.5f+s,y-h,v-w-s,v+w+s,y,Soot(.18f*opacity),Soot(1.12f*opacity));
                        Band(u-w*.56f,u+w*.56f,y-h,v-w,v+w,y,Paper(.12f*opacity),Paper(opacity*(rim?2.45f:1.38f)));
                    }
                }
            }finally{EndInk();}
        }
        static void InkImpact(float x,float y,float width,float s,float a,float progress)
        {
            // The long droplet fades before it reaches the oncoming note.
            float w=Mathf.Min(width*.46f,40*s)*(.75f+progress*.54f);
            float h=w*2.04f;
            Rect box=new Rect(x-w*.5f,y-.78f*h,w,h);
            Rect uv=new Rect(0,0,1,1);
            PrintMask(true,box,uv,Soot(.90f*a));
            box.x+=s;box.y-=1.6f*s;
            PrintMask(true,box,uv,Paper(a));
            float run=width*(.6f+progress*.34f);
            Stroke(x-run*.50f,y,run,5*s,0,1,Soot(.84f*a));
            Stroke(x-run*.52f,y-1.1f*s,run,3*s,.99f,0,Paper(a));
        }
        static void WashPads(Field f,float s)
        {
            int n=f.Lanes;float w=f.Width,now=Time.unscaledTime;
            float opacity=Mathf.Clamp01(Cfg.JudgeBoxColour.a/.22f);
            if(Cfg.ShowJudgeBoxes && opacity>.002f){
                // A shared, unboxed brush bed. Leave the hit line unpainted.
                float half=(n*(w+f.Gap)+f.CenterExtra-f.Gap)*.5f;
                float h=(Cfg.ShowKeyLabels?34:4)*s;
                float yy=f.JudgeY+(Cfg.ShowKeyLabels?25:9)*s;
                float side=half*1.18f;
                Stroke(f.Cx-side,yy,side,h,.884f,.092f,Soot(.91f*opacity));
                Stroke(f.Cx-.5f*s,yy,side,h,.09f,.985f,Soot(.91f*opacity));
            }
            if(oldPadText!=Cfg.GetCustomLabels(n) || oldPadCount!=n){
                oldPadText=Cfg.GetCustomLabels(n);oldPadCount=n;
                for(int i=0;i<n;i++)padLabels[i]=KeyLayout.KeyLabel(i,n,Cfg);
            }
            for(int i=0;i<n;i++){
                float x=f.SlotCentre(i)+LaneWanderX(i),y=f.JudgeY+LaneWanderY(i);
                float amount=Contact(i,now);
                if(amount>.005f)InkImpact(x,y,w,s,amount,(now-impactAt[i])/impactSpan[i]);
                if(!Cfg.ShowKeyLabels)continue;
                string key=padLabels[i];
                float font=Mathf.Min(s*(key.Length>2?17:21),w*.85f/Mathf.Max(1,key.Length*.74f));
                var r=new Rect(x-w*.5f,y+6*s,w,36*s);
                float alpha=Cfg.LabelColour.a;
                if(alpha<=0f)continue;
                // Keep the glyph legible even with the backing switched off.
                if(!Cfg.ShowJudgeBoxes || opacity<.6f || i==0 || i==n-1){
                    r.y+=s;InkText(ref brushKeys,r,key,font,Soot(alpha),true);r.y-=s;
                }
                InkText(ref brushKeys,r,key,font,Paper(Mathf.Clamp01(alpha*1.3f)),true);
                if(amount>.01f)Stroke(x-w*.17f,y+39*s,w*.36f,2.4f*s,0,1,Paper(amount));
            }
        }

        static void BrushMetric(float x,float y,float w,float s,string label,string number,bool isAcc,float lift)
        {
            float size=isAcc?31:38;
            if(number.Length>4 && !isAcc)size=Mathf.Min(size,154f/number.Length);
            if(number.Length>7 && isAcc)size=26f;
            if(Cfg.Language=="zh"){
                InkText(ref brushCaption,new Rect(x,y-18*s,18*s,19*s),isAcc?"准":"连",15*s,Paper(.91f),false);
                InkText(ref brushCaption,new Rect(x,y-s,18*s,19*s),isAcc?"度":"击",15*s,Paper(.91f),false);
                x+=20*s;w-=20*s;
            }else{
                InkText(ref brushCaption,new Rect(x,y-24*s,w,18*s),label,12*s,Paper(.88f),false);
                y+=6*s;size*=.87f;
            }
            var place=new Rect(x,y-(29+lift)*s,w,55*s);
            InkText(ref brushFigures,place,number,size*s,Paper(1),true);
        }
        static bool BrushScore()
        {
            bool both=Cfg.ShowHitCombo && Cfg.ShowHitAccuracy;
            float baseW=both?378:(Cfg.ShowHitAccuracy?222:185);
            float s=Mathf.Min(Mathf.Max(.57f,RefScale()*Mathf.Clamp(Cfg.ScoreZoom,.7f,1.45f)),(Screen.width-6)/baseW);
            float w=baseW*s;
            float cx=Mathf.Clamp(Screen.width*Mathf.Clamp01(Cfg.HitPanelX),w*.5f+2,Screen.width-w*.5f-2);
            float cy=Mathf.Clamp(Screen.height*Mathf.Clamp01(Cfg.HitPanelY),56*s,Screen.height-56*s);
            float left=cx-w*.5f,now=Time.unscaledTime;
            float amp=Cfg.ShowHitEffects?Mathf.Clamp01(Cfg.ImpactStrength):0;
            float lost=Mathf.Clamp01(1-(now-breakTime)/.29f)*amp;
            float mark=Mathf.Clamp01(1-(now-milestoneTime)/.36f)*amp;
            float hit=combo>0?Mathf.Clamp01(1-(now-pulseTime)/.12f):0;
            float ink=.96f-lost*.22f;
            float mid=left+w*.56f;
            // Stagger the two passes so the ends taper like a single brush pull.
            Stroke(left,cy+.7f*s,mid-left,62*s,.884f,.13f,Soot(ink));
            Stroke(mid-3*s,cy-.6f*s,w*.44f+3*s,62*s,.13f,.875f,Soot(ink));

            if(Cfg.ShowHitCombo){
                if(numberCache!=combo || comboText==null){numberCache=combo;comboText=combo.ToString(System.Globalization.CultureInfo.InvariantCulture);}
                float x=left+(both?52:25)*s;
                BrushMetric(x,cy,(both?123:129)*s,s,"COMBO",comboText,false,hit*hit*amp*1.6f);
                if(mark>.01f)Stroke(x+18*s,cy+21*s,99*s,2.5f*s,0,1,Paper(mark));
            }
            if(Cfg.ShowHitAccuracy){
                float fraction=currentTracker==null?1f:currentTracker.percentAcc;
                if(!percentCache.Equals(fraction) || percentText==null){
                    percentCache=fraction;
                    percentText=float.IsNaN(fraction)||float.IsInfinity(fraction)?"--":(100f*fraction).ToString("F2",System.Globalization.CultureInfo.InvariantCulture);
                    brushPercent=null;
                }
                if(brushPercent==null || brushPrevious!=percentText){
                    brushPrevious=percentText;brushPercent=percentText+"%";
                }
                BrushMetric(left+(both?184:32)*s,cy,156*s,s,"ACCURACY",brushPercent,true,0);
            }
            return true;
        }
        static string brushPercent,brushPrevious;
    }
}
