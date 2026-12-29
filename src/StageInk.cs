using System;
using UnityEngine;

namespace LaneReaderV2
{
    public static partial class Plugin
    {
        // A single alpha-blended pass per layer. Keep the inversion material separate:
        // it samples the destination and cannot be reused for additive-looking accents.
        static Material stageInk;
        static bool inkFailed, stageActive;
        static Matrix4x4 inkMatrix;
        static GUIStyle numberStyle, captionStyle, padStyle;
        static Font stageFont;
        static bool fontTried;
        static bool PrepareInk()
        {
            if (inkFailed) return false;
            if (stageInk!=null) return true;
            try {
                var shader=Shader.Find("Hidden/Internal-Colored");
                if(shader==null || !shader.isSupported)throw new InvalidOperationException("no color shader");
                stageInk=new Material(shader){hideFlags=HideFlags.HideAndDontSave};
                stageInk.SetInt("_SrcBlend",(int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                stageInk.SetInt("_DstBlend",(int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                stageInk.SetInt("_Cull",0);
                stageInk.SetInt("_ZWrite",0);
                stageInk.SetInt("_ZTest",(int)UnityEngine.Rendering.CompareFunction.Always);
                return true;
            }catch(Exception e){ DisableInk(e.Message);return false; }
        }
        static void DisableInk(string reason)
        {
            inkFailed=true;
            stageActive=false;
            Logger.Log("Beatfall: using classic visuals: "+reason);
        }
        static void ReleaseInk()
        {
            if(stageInk!=null) UnityEngine.Object.Destroy(stageInk);
            if(stageFont!=null) UnityEngine.Object.Destroy(stageFont);
            stageInk=null;stageFont=null;
            inkFailed=fontTried=stageActive=false;
            padStyle=numberStyle=captionStyle=microStyle=percentStyle=null;
        }
        static bool StartInk(bool standalone=false)
        {
            if(!stageActive && !(standalone && PrepareInk()))return false;
            inkMatrix=GUI.matrix;
            GL.PushMatrix();
            try {
                GL.LoadPixelMatrix(0,Screen.width,Screen.height,0);
                if(!stageInk.SetPass(0))throw new InvalidOperationException("color pass unavailable");
                GL.Begin(GL.QUADS);
                return true;
            }catch(Exception e){GL.PopMatrix();DisableInk(e.Message);return false;}
        }
        static void EndInk()
        {
            try { GL.End(); } finally { GL.PopMatrix(); }
        }
        static void Point(float x,float y,Color c)
        {
            GL.Color(c);
            GL.Vertex(inkMatrix.MultiplyPoint3x4(new Vector3(x,y,0f)));
        }
        // Top span followed by bottom span, clockwise winding.
        static void Band(float x0,float x1,float y0,float x2,float x3,float y1,Color top,Color bottom)
        {
            if(y1<=y0 || (top.a<.001f && bottom.a<.001f))return;
            Point(x0,y0,top);Point(x1,y0,top);Point(x3,y1,bottom);Point(x2,y1,bottom);
        }
        static void Bar(float x,float y,float w,float h,Color c)
        {
            Band(x,x+w,y,x,x+w,y+h,c,c);
        }
        static void Sweep(float x,float y,float w,float h,Color left,Color right)
        {
            Point(x,y,left);Point(x+w,y,right);Point(x+w,y+h,right);Point(x,y+h,left);
        }
        static void Shard(float x,float y,float w,float h,Color c)
        {
            Point(x,y-h,c);Point(x+w,y,c);Point(x,y+h,c);Point(x-w,y,c);
        }
        static void CutBox(float x,float y,float w,float h,float cut,Color top,Color bottom)
        {
            cut=Mathf.Min(cut,Mathf.Min(h,w)*.45f);
            float r=x+w,b=y+h;
            Color a=Color.Lerp(top,bottom,cut/h),z=Color.Lerp(bottom,top,cut/h);
            Band(x+cut,r,y,x,r,y+cut,top,a);
            Band(x,r,y+cut,x,r,b-cut,a,z);
            Band(x,r,b-cut,x,r-cut,b,z,bottom);
        }
        static void Type(ref GUIStyle style,Rect area,string text,int size,Color color,FontStyle weight,bool latin=false)
        {
            if(style==null){
                style=new GUIStyle(GUI.skin.label) {alignment=TextAnchor.MiddleCenter,
                    padding=new RectOffset(0,0,0,0),margin=new RectOffset(0,0,0,0),
                    richText=false,wordWrap=false,clipping=TextClipping.Clip};
                if(latin){
                    if(!fontTried){
                        fontTried=true;
                        try {
                            stageFont=Font.CreateDynamicFontFromOSFont(new[]{"Segoe UI","Arial","Roboto"},36);
                            if(stageFont!=null)stageFont.hideFlags=HideFlags.HideAndDontSave;
                        }catch(Exception){stageFont=null;}
                    }
                    if(stageFont!=null)style.font=stageFont;
                }
            }
            style.fontSize=Mathf.Max(8,size);
            style.fontStyle=weight;
            style.normal.textColor=color;
            GUI.Label(area,text,style);
        }
    }
}
