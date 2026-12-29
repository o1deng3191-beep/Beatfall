using System;
using System.Globalization;
using UnityEngine;

namespace LaneReaderV2
{
    public static partial class Plugin
    {
        static GUIStyle microStyle,percentStyle;
        static int numberCache=-1;
        static float percentCache;
        static string comboText,percentText;

        static Rect ScoreBounds(float width,float height,float s,bool both)
        {
            float w=both?316:(Cfg.ShowHitAccuracy?176:148);
            s=Mathf.Min(s,Mathf.Max(1,width-4)/w);
            float h=78*s;
            w*=s;
            float x=Mathf.Clamp(width*Mathf.Clamp01(Cfg.HitPanelX)-w*.5f,2f,Mathf.Max(2,width-w-2f));
            float y=Mathf.Clamp(height*Mathf.Clamp01(Cfg.HitPanelY)-h*.5f,2f,Mathf.Max(2,height-h-2f));
            return new Rect(Mathf.Round(x),Mathf.Round(y),w,h);
        }
        static void ScoreBadge(float x,float y,float s,bool accuracy,Color tint)
        {
            if(accuracy){
                // A four-point sight with a punched centre.
                Shard(x,y,7.1f*s,7.1f*s,tint);
                Shard(x,y,4.7f*s,4.7f*s,new Color(.07f,.08f,.12f));
                Shard(x,y,2.3f*s,2.3f*s,tint);
            }else{
                for(int j=0;j<3;j++){
                    float a=x+(j*4.3f-4)*s;
                    Color c=Fade(tint,.45f+.27f*j);
                    Band(a+s,a+3.8f*s,y-4.6f*s,a-3.3f*s,a-.5f*s,y+4.6f*s,c,c);
                }
            }
        }
        static void ScorePlate(Rect b,float s,bool both,float split,float pulse,float shine,Color ice,Color fire)
        {
            var x=b.x;var y=b.y;var h=b.height;var w=b.width;
            var left=Cfg.ShowHitCombo?ice:fire;var right=Cfg.ShowHitAccuracy?fire:ice;
            float cut=13*s;
            var shadow=new Color(.002f,.008f,.022f,.26f);
            CutBox(x,y+3*s,w,h,cut,shadow,shadow);
            CutBox(x,y,w,h,cut,new Color(.69f,.81f,.96f,.53f),new Color(.08f,.15f,.24f,.90f));
            CutBox(x+s,y+s,w-2*s,h-2*s,cut-.5f*s,new Color(.065f,.092f,.148f,.988f),new Color(.016f,.029f,.064f,.982f));
            float a=(both?split:w)*.65f;
            Sweep(x+2*s,y+cut,a,h-cut-2*s,Fade(left,.068f+pulse*.075f),Fade(left,0));
            Sweep(x+w-2*s-a,y+2*s,a,h-cut-2*s,Fade(right,0),Fade(right,.055f));
            Band(x+cut,x+cut+2.3f*s,y,x,x+2.3f*s,y+cut,left,left);
            Sweep(x+cut,y,w*.35f,2.4f*s,left,Fade(left,0));
            Sweep(x+w-w*.35f-cut,y+h-2.4f*s,w*.35f,2.4f*s,Fade(right,0),right);
            Band(x+w-2.3f*s,x+w,y+h-cut,x+w-cut-2.3f*s,x+w-cut,y+h,right,right);
            if(both){
                float d=x+split;
                Color faint=new Color(.57f,.77f,1f,.24f);
                Band(d+7*s,d+8*s,y+11*s,d-7*s,d-6*s,y+h-11*s,faint,faint);
                Shard(d+.5f*s,y+h*.5f,2*s,3.4f*s,new Color(.75f,.89f,1f,.76f));
            }
            if(Cfg.ShowHitCombo){
                ScoreBadge(x+23*s,y+18*s,s,false,ice);
                if(shine>0){
                    float length=(both?split:w)-36*s;
                    float px=x+17*s+(1f-shine)*length;
                    var star=Fade(Color.white,Mathf.Sin(shine*Mathf.PI));
                    Shard(px,y+2*s,10*s,1.5f*s,star);
                    Shard(px,y+2*s,1.4f*s,5*s,star);
                }
            }
            if(Cfg.ShowHitAccuracy)ScoreBadge(x+(both?split:0)+24*s,y+18*s,s,true,fire);
        }
        static void MetricText(float x,float y,float w,float s,bool accuracy,string val,Color accent,float lift)
        {
            bool zh=Cfg.Language=="zh";
            string english=accuracy?"A C C":"C O M B O";
            if(zh)
                Type(ref captionStyle,new Rect(x+33*s,y+4*s,Mathf.Max(20,31*s),27*s),accuracy?"准度":"连击",
                    Mathf.RoundToInt(13*s),accent,FontStyle.Bold);
            if(!zh || s>=.79f){
                float microW=(accuracy?44:66)*s;
                if(s<.79f)english=accuracy?"ACC":"COMBO";
                Type(ref microStyle,new Rect(x+(zh?65:33)*s,y+5*s,microW,26*s),english,
                    Mathf.RoundToInt((zh?10:12)*s),zh?new Color(.72f,.79f,.90f,.91f):accent,FontStyle.Bold,true);
            }
            float percentW=accuracy?26*s:0;
            float font=accuracy?33:36;
            if(!accuracy && val.Length>5)font=Mathf.Min(font,182f/val.Length);
            if(accuracy && val.Length>6)font=28;
            float lineY=y+(24-lift)*s;
            var r=new Rect(x+4*s,lineY,w-8*s-percentW,48*s);
            var bright=Color.Lerp(Color.white,accent,accuracy?.09f:.15f);
            Type(ref numberStyle,r,val,Mathf.RoundToInt(font*s),bright,FontStyle.BoldAndItalic,true);
            if(accuracy)
                Type(ref percentStyle,new Rect(x+w-(val.Length>=6?43:51)*s,y+33*s,29*s,37*s),"%",Mathf.RoundToInt(20*s),accent,FontStyle.BoldAndItalic,true);
        }
        static bool StageScore()
        {
            if(Wash)return BrushScore();
            bool both=Cfg.ShowHitCombo && Cfg.ShowHitAccuracy;
            Rect box=ScoreBounds(Screen.width,Screen.height,Mathf.Max(.55f,RefScale()*Mathf.Clamp(Cfg.ScoreZoom,.7f,1.45f)),both);
            float s=box.height/78f,split=141*s;
            float time=Time.unscaledTime;
            float weight=Cfg.ShowHitEffects?Mathf.Clamp01(Cfg.ImpactStrength):0f;
            float bounce=combo==0?0:Mathf.Clamp01(1f-(time-pulseTime)/.124f);
            float pulse=bounce*bounce*weight;
            float shine=Mathf.Clamp01(1f-(time-milestoneTime)/.42f);
            float lost=Mathf.Clamp01(1f-(time-breakTime)/.28f)*weight;
            var ice=Color.Lerp(Color.Lerp(Ice,Color.white,pulse*.32f),MissInk,lost);
            var fire=Color.Lerp(Fire,MissInk,lost);
            if(!StartInk())return false;
            try{ ScorePlate(box,s,both,split,pulse,weight>0?shine:0,ice,fire); }
            finally{EndInk();}
            if(Cfg.ShowHitCombo){
                if(numberCache!=combo || comboText==null){
                    numberCache=combo;comboText=combo.ToString(CultureInfo.InvariantCulture);
                }
                MetricText(box.x,box.y,both?split:box.width,s,false,comboText,ice,pulse*2.3f);
            }
            if(Cfg.ShowHitAccuracy){
                float fraction=currentTracker==null?1f:currentTracker.percentAcc;
                bool invalid=float.IsNaN(fraction) || float.IsInfinity(fraction);
                if(!percentCache.Equals(fraction) || percentText==null){
                    percentCache=fraction;
                    percentText=invalid?"--":(100f*fraction).ToString("F2",CultureInfo.InvariantCulture);
                }
                float off=both?split:0;
                MetricText(box.x+off,box.y,box.width-off,s,true,percentText,fire,0);
            }
            return true;
        }
    }
}
