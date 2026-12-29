using HarmonyLib;
using UnityEngine;
using System;

namespace LaneReaderV2
{
    public static partial class Plugin
    {
        private static int combo, savedCombo;
        private static float pulseTime = -100f;
        private static scrMarginTracker currentTracker;
        private static GUIStyle counterStyle;
        private static bool FirstPlayer(scrMarginTracker tracker)
        {
            var trackers = scrMistakesManager.marginTrackers;
            return trackers == null || trackers.Length == 0 || ReferenceEquals(trackers[0],tracker);
        }

        [HarmonyPatch(typeof(scrMarginTracker), "AddHit")]
        private static class TapFeedback
        {
            [HarmonyPostfix]
            private static void Postfix(scrMarginTracker __instance, HitMargin __0)
            {
                if (__0 == HitMargin.Midspin || !FirstPlayer(__instance)) return;
                currentTracker = __instance;
                switch (__0)
                {
                    case HitMargin.XPerfect:
                    case HitMargin.PerfectPlus:
                    case HitMargin.PerfectMinus:
                    case HitMargin.EarlyPerfect:
                    case HitMargin.LatePerfect:
                    case HitMargin.Auto:
                        combo++;
                        pulseTime = Time.unscaledTime;
                        StampVisualHit();
                        break;
                    default:
                        if(combo>0){
                            ClearVisualHits();
                            breakTime=Time.unscaledTime;
                        }
                        combo = 0;
                        break;
                }
            }
        }
        [HarmonyPatch(typeof(scrMarginTracker), "Reset")]
        private static class ResetFeedback
        {
            [HarmonyPostfix] static void Postfix()
            {
                combo = savedCombo = 0;
                currentTracker = null;
                pulseTime = -100f;
                ClearVisualHits();
            }
        }
        [HarmonyPatch(typeof(scrMarginTracker), "MarkCheckpoint")]
        private static class StoreCombo
        {
            [HarmonyPostfix] static void Postfix(scrMarginTracker __instance)
            {
                if (FirstPlayer(__instance)) savedCombo = combo;
            }
        }
        [HarmonyPatch(typeof(scrMarginTracker), "RevertToLastCheckpoint")]
        private static class RestoreCombo
        {
            [HarmonyPostfix] static void Postfix(scrMarginTracker __instance)
            {
                if (!FirstPlayer(__instance)) return;
                currentTracker = __instance;
                combo = savedCombo;
                pulseTime = -100f;
                ClearVisualHits();
            }
        }

        private static Material inverseLine;
        private static bool noBlend;
        private static int inverseFrame=-1, noteRepaint=-1;
        private static void ReleaseLineMaterial()
        {
            if (inverseLine != null) UnityEngine.Object.Destroy(inverseLine);
            inverseLine=null;
            noBlend=false;
            inverseFrame=noteRepaint=-1;
        }

        private static bool InvertUnderLine(Rect r)
        {
            if(inverseFrame==Time.frameCount)return true;
            if(!InverseQuad(r.xMin,r.xMax,r.yMin,r.xMin,r.xMax,r.yMax,1f))return false;
            inverseFrame=Time.frameCount;
            return true;
        }

        // The quad projects the actual near and far widths of the note. No
        // readback, capture camera, full-screen tint or per-note material.
        private static bool InvertPlate(Field field,int lane,float near,float far,float width,float alpha)
        {
            float wx=LaneWanderX(lane), wy=LaneWanderY(lane);
            float bottom=field.View.JudgeY-field.View.Rise(near)+wy;
            float top=field.View.JudgeY-field.View.Rise(far)+wy;
            if(bottom<=top || width<=0f)return false;
            float n=field.View.Scale(near), f=field.View.Scale(far);
            float cxTop=field.Centre(lane,f)+wx, cxBottom=field.Centre(lane,n)+wx;
            float ht=width*f*.5f, hb=width*n*.5f;
            return InverseQuad(cxTop-ht,cxTop+ht,top,cxBottom-hb,cxBottom+hb,bottom,alpha);
        }

        // With grayscale source a the blend is a*(1-dst)+(1-a)*dst per channel.
        // At a=1 the result is exactly the original judgment-line inversion.
        private static bool InverseQuad(float x0,float x1,float y0,float x2,float x3,float y1,float strength)
        {
            if(strength<=0f)return true;
            if(noBlend)return false;
            try{
                if(inverseLine==null){
                    var shader=Shader.Find("Hidden/Internal-Colored");
                    if(shader==null || !shader.isSupported)throw new InvalidOperationException("no colored shader");
                    inverseLine=new Material(shader){hideFlags=HideFlags.HideAndDontSave};
                    if(!inverseLine.HasProperty("_SrcBlend") || !inverseLine.HasProperty("_DstBlend"))
                        throw new InvalidOperationException("missing blend state");
                    inverseLine.SetInt("_SrcBlend",(int)UnityEngine.Rendering.BlendMode.OneMinusDstColor);
                    inverseLine.SetInt("_DstBlend",(int)UnityEngine.Rendering.BlendMode.OneMinusSrcColor);
                    inverseLine.SetInt("_Cull",0);
                    inverseLine.SetInt("_ZWrite",0);
                    inverseLine.SetInt("_ZTest",(int)UnityEngine.Rendering.CompareFunction.Always);
                }
                Matrix4x4 m=GUI.matrix;
                float a=Mathf.Clamp01(strength);
                GL.PushMatrix();
                try{
                    GL.LoadPixelMatrix(0,Screen.width,Screen.height,0);
                    if(!inverseLine.SetPass(0))throw new InvalidOperationException("inverse pass unavailable");
                    GL.Begin(GL.QUADS);
                    try{
                        GL.Color(new Color(a,a,a,1f));
                        GL.Vertex(m.MultiplyPoint3x4(new Vector3(x0,y0,0)));
                        GL.Vertex(m.MultiplyPoint3x4(new Vector3(x1,y0,0)));
                        GL.Vertex(m.MultiplyPoint3x4(new Vector3(x3,y1,0)));
                        GL.Vertex(m.MultiplyPoint3x4(new Vector3(x2,y1,0)));
                    }finally{GL.End();}
                }finally{GL.PopMatrix();}
                return true;
            }catch(Exception ex){
                noBlend=true;
                Logger.Log("inverse overlay unavailable, using normal colors: "+ex.Message);
                return false;
            }
        }
        private static void DrawPulseLine(float x,float y,float width,float scale)
        {
            Color line = Cfg.JudgeLineColour;
            float pulse = Cfg.FlashJudgeOnHit ?
                Mathf.Clamp01(1f - (Time.unscaledTime-pulseTime)*1000f / Mathf.Clamp(Cfg.JudgePulseMs,35f,180f)) : 0f;
            pulse *= pulse;
            float h = Mathf.Max(2f,3f*scale);
            Color accent = Cfg.SwapJudgeBackground ? new Color(.08f,.30f,.78f) : new Color(.22f,.88f,1f);
            if(Wash){accent=Paper(1);line=Paper(line.a);}
            if (Cfg.SwapJudgeBackground)
            {
                float pad = 3.5f*scale*pulse;
                if (InvertUnderLine(new Rect(x,y-pad,width,h+2*pad))) return;
            }
            if (pulse > .001f)
            {
                Color glow = accent;
                for(int n=3;n>0;n--)
                {
                    glow.a = pulse * (4-n) * .085f;
                    float r = scale*n*3;
                    Fill(new Rect(x,y-r,width,h+2*r),glow);
                }
            }
            float swell = scale*2.5f*pulse;
            Fill(new Rect(x,y-swell,width,h+2*swell),Color.Lerp(line,accent,pulse));
        }

        private static void DrawHitPanel()
        {
            if (!Cfg.ShowHitCombo && !Cfg.ShowHitAccuracy) return;
            if (stageActive && StageScore()) return;
            float s = Mathf.Max(.55f,RefScale());
            float center = Screen.width*Mathf.Clamp01(Cfg.HitPanelX);
            float h=42*s;
            float y=Mathf.Clamp(Screen.height*Mathf.Clamp01(Cfg.HitPanelY)-h*.5f,0,Mathf.Max(0,Screen.height-h));
            float w=(Cfg.ShowHitCombo && Cfg.ShowHitAccuracy ? 324 : 172)*s;
            float x=Mathf.Clamp(center-w*.5f,0,Mathf.Max(0,Screen.width-w));
            Fill(new Rect(x,y,w,h),new Color(.028f,.044f,.075f,.82f));
            if (counterStyle==null) counterStyle=new GUIStyle(GUI.skin.label) {alignment=TextAnchor.MiddleCenter,fontStyle=FontStyle.Bold};
            counterStyle.fontSize = Mathf.RoundToInt(18*s);
            float col=Cfg.ShowHitCombo && Cfg.ShowHitAccuracy ? w/2 : w;
            if(Cfg.ShowHitCombo)
            {
                counterStyle.normal.textColor=new Color(.50f,.85f,1f);
                GUI.Label(new Rect(x,y,col,h),combo+(Cfg.Language=="zh"?"  连击":"  COMBO"),counterStyle);
                x+=col;
            }
            if(Cfg.ShowHitAccuracy)
            {
                if(Cfg.ShowHitCombo) Fill(new Rect(x,y+9*s,1,24*s),new Color(1,1,1,.28f));
                counterStyle.normal.textColor=new Color(1f,.82f,.49f);
                float acc=currentTracker==null ? 1f : currentTracker.percentAcc;
                string value=float.IsNaN(acc)||float.IsInfinity(acc) ? "--" : (100f*acc).ToString("F2",System.Globalization.CultureInfo.InvariantCulture);
                GUI.Label(new Rect(x,y,col,h),value+(Cfg.Language=="zh"?"%  准度":"%  ACC"),counterStyle);
            }
        }

        private static void AuditIndexStreams()
        {
            int n=0, outside=0, first=-1, half=_activeLanes/2;
            for(int i=4;i+3<Chart.Count;i++)
            {
                bool steady=true;
                for(int k=i-2;k<=i+3;k++)
                {
                    double dt=Chart.Notes[k].HitTime-Chart.Notes[k-1].HitTime;
                    if(dt<60.0/Cfg.TwoKeyAltMaxBpm-.0015 || dt>.165 || Chart.Notes[k].HoldSeconds>0)
                    { steady=false; break; }
                }
                if(!steady)continue;
                n++;
                int l=Chart.Notes[i].Lane;
                if(l!=half && l!=half-1){outside++;if(first<0)first=Chart.Notes[i].SeqId;}
            }
            Logger.Log("index stream audit: checked="+n+" extra="+outside+" firstFloor="+first);
        }
    }
}





