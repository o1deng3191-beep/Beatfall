using System;
using UnityEngine;
using System.IO;
namespace LaneReaderV2
{
    public static partial class Plugin
    {
        static Texture2D feibai,scatter;
        static bool brushAttempted;
        static Texture2D LoadMask(string name)
        {
            using(var s=typeof(Plugin).Assembly.GetManifestResourceStream("Beatfall."+name))
            using(var r=new BinaryReader(s)){
                int width=r.ReadInt32(),height=r.ReadInt32();
                if(width<1 || height<1 || width>2048 || height>1024)throw new InvalidDataException(name);
                var pixels=new Color32[width*height];
                for(int i=0;i<pixels.Length;i++)pixels[i]=new Color32(255,255,255,r.ReadByte());
                var tex=new Texture2D(width,height,TextureFormat.RGBA32,true){
                    wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Trilinear,
                    hideFlags=HideFlags.HideAndDontSave};
                tex.SetPixels32(pixels);
                tex.Apply(true,true);
                return tex;
            }
        }
        static void PrepareBrush()
        {
            if(brushAttempted)return;
            brushAttempted=true;
            try {
                feibai=LoadMask("feibai");
                scatter=LoadMask("drop");
            }catch(Exception ex){Logger.Log("Brush mask unavailable: "+ex.Message);}
        }
        static void ReleaseBrush()
        {
            if(feibai!=null)UnityEngine.Object.Destroy(feibai);
            if(scatter!=null)UnityEngine.Object.Destroy(scatter);
            feibai=scatter=null;
            brushAttempted=false;
            if(washNumbers!=null)UnityEngine.Object.Destroy(washNumbers);
            if(washGlyphs!=null)UnityEngine.Object.Destroy(washGlyphs);
            washNumbers=washGlyphs=null;
            brushCaption=brushFigures=brushKeys=null;
        }
        static void PrintMask(bool drop,Rect dest,Rect uv,Color ink)
        {
            var tex=drop?scatter:feibai;
            if(ink.a<.003f || dest.width<=0 || dest.height<=0)return;
            if(tex==null){if(!drop)Fill(dest,ink);return;}
            Color before=GUI.color;
            try {GUI.color=ink;GUI.DrawTextureWithTexCoords(dest,tex,uv,true);}
            finally {GUI.color=before;}
        }
        static Font washNumbers,washGlyphs;
        static GUIStyle brushCaption,brushFigures,brushKeys;
        static void InkText(ref GUIStyle style,Rect rect,string text,float px,Color tone,bool digits)
        {
            if(style==null){
                style=new GUIStyle(GUI.skin.label){
                    alignment=TextAnchor.MiddleCenter,clipping=TextClipping.Clip,wordWrap=false,
                    padding=new RectOffset(0,0,0,0),margin=new RectOffset(0,0,0,0),richText=false
                };
                try {
                    if(washNumbers==null)washNumbers=Font.CreateDynamicFontFromOSFont(new[]{"Georgia","Cambria","Times New Roman","Arial"},36);
                    if(washGlyphs==null)washGlyphs=Font.CreateDynamicFontFromOSFont(new[]{"KaiTi","STKaiti","SimSun","Microsoft YaHei","Arial"},22);
                    Font f=digits?washNumbers:washGlyphs;
                    if(f!=null){f.hideFlags=HideFlags.HideAndDontSave;style.font=f;}
                }catch(Exception){}
            }
            style.fontSize=Mathf.Max(8,Mathf.RoundToInt(px));
            style.normal.textColor=tone;
            GUI.Label(rect,text,style);
        }
    }
}
