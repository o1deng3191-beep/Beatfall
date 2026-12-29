using System;
using UnityEngine;
namespace LaneReaderV2
{
    public static partial class Plugin
    {
        // The displayed layout is the binding. These clocks are never read by
        // the score or the planner and are deliberately independent of AddHit.
        static readonly KeyCode[] flashBinding = new KeyCode[8];
        static readonly float[] flashStart = new float[8];
        static string flashLabels;
        static int flashLanes, lastFlashFrame=-1;
        static KeyCode ParseFlashKey(string label)
        {
            if(String.IsNullOrWhiteSpace(label))return KeyCode.None;
            string v=label.Trim().ToLowerInvariant();
            if(v.Length==1){
                char c=v[0];
                if(c>='0' && c<='9')return (KeyCode)((int)KeyCode.Alpha0+c-'0');
                if(c>='a' && c<='z')return (KeyCode)((int)KeyCode.A+c-'a');
            }
            switch(v){
                case "back":case "bksp":case "backspace":case "退格":case "←":case "⌫":return KeyCode.Backspace;
                case "-":case "_":return KeyCode.Minus;
                case "=":case "+":return KeyCode.Equals;
                case "[":return KeyCode.LeftBracket;
                case "]":return KeyCode.RightBracket;
                case ";":return KeyCode.Semicolon;
                case "'":return KeyCode.Quote;
                case ",":return KeyCode.Comma;
                case ".":return KeyCode.Period;
                case "/":return KeyCode.Slash;
                case @"\":return KeyCode.Backslash;
                case "`":return KeyCode.BackQuote;
                case "空格":return KeyCode.Space;
                case "enter":return KeyCode.Return;
            }
            KeyCode code;
            return Enum.TryParse<KeyCode>(v,true,out code) && Enum.IsDefined(typeof(KeyCode),code) ? code : KeyCode.None;
        }
        static void ResetFlash()
        {
            for(int i=0;i<8;i++)flashStart[i]=float.NegativeInfinity;
        }
        static void BindFlashes(int lanes)
        {
            string custom=Cfg.GetCustomLabels(lanes);
            if(lanes==flashLanes && custom==flashLabels)return;
            flashLanes=lanes;flashLabels=custom;ResetFlash();
            for(int i=0;i<lanes;i++)flashBinding[i]=ParseFlashKey(KeyLayout.KeyLabel(i,lanes,Cfg));
        }
        static void PollLaneKeys(int lanes)
        {
            if(lastFlashFrame==Time.frameCount)return;
            lastFlashFrame=Time.frameCount;
            if(!Cfg.LaneKeyFlash || !Application.isFocused){ResetFlash();return;}
            BindFlashes(lanes);
            float now=Time.unscaledTime;
            for(int i=0;i<lanes;i++){
                var code=flashBinding[i];
                if(code!=KeyCode.None && Input.GetKeyDown(code))flashStart[i]=now;
            }
        }
        static float FlashOpacity(int i,float now)
        {
            if(!Cfg.LaneKeyFlash || i>=flashLanes)return 0;
            float t=(now-flashStart[i])*1000f/Mathf.Clamp(Cfg.LaneFlashMs,40,240);
            if(t<0 || t>=1)return 0;
            return (1-t)*(1-t)*Mathf.Clamp01(Cfg.LaneFlashAmount);
        }
        static void LaneWash(Field field,int i,float amount)
        {
            float x=field.SlotCentre(i)+LaneWanderX(i),y=field.JudgeY+LaneWanderY(i);
            float h=Mathf.Min(field.JudgeY-field.Top,Mathf.Max(0,y));
            if(h<1)return;
            float w=field.Width*.5f;
            float p=field.View.Flat?1f:Mathf.Clamp01(1-h/field.View.LineLen);
            float centre=field.Centre(i,p)+LaneWanderX(i);
            // Two translucent sweeps keep the response visible on either a
            // white or a black scene. The fill never goes beyond either rail.
            // Keep the centre below mid-grey on dark charts: an inverted
            // note would disappear over a 50% grey destination.
            float mix=amount*.45f;
            Color shade=new Color(0,0,0,mix/(1f-mix)),light=new Color(1,1,1,mix);
            Band(centre-w*p,centre+w*p,y-h,x-w,x+w,y,Fade(shade,0),shade);
            Band(centre-w*p,centre+w*p,y-h,x-w,x+w,y,Fade(light,0),light);
            float edge=Mathf.Min(w*.15f,2f*RefScale());
            for(int j=-1;j<=1;j+=2){
                float l=j<0?-w:w-edge;
                Band(centre+l*p,centre+(l+edge)*p,y-h,x+l,x+l+edge,y,Fade(light,0),Fade(light,3.0f));
            }
        }
        static void DrawKeyFlashes(Field field)
        {
            if(!Cfg.LaneKeyFlash)return;
            float now=Time.unscaledTime;
            for(int i=0;i<field.Lanes;i++){
                float amount=FlashOpacity(i,now);
                if(amount<.003f)continue;
                var old=GUI.matrix;
                try{
                    if(Cfg.FunPetals)GUIUtility.RotateAroundPivot(i*(360f/field.Lanes),PetalRoot(field.Cx,field.JudgeY));
                    if(!StartInk(true))return;
                    try{LaneWash(field,i,amount);}finally{ EndInk(); }
                }finally{GUI.matrix=old;}
            }
        }
    }
}

