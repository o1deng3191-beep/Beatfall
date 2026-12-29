using System;
using System.Drawing;
using System.IO;
class InkMasks {
    // The mod only needs alpha coverage, not the image metadata or generation settings.
    static void Bake(string key, Rectangle source) {
        using(var b=new Bitmap("art/"+key+".png"))
        using(var f=new BinaryWriter(File.Create("art/"+key+".mask"))){
            f.Write(source.Width);f.Write(source.Height);
            for(int y=source.Bottom-1;y>=source.Top;y--)
            for(int x=source.X;x<source.Right;x++){
                var px=b.GetPixel(x,y);
                var k=255-(px.R+2*px.G+px.B)/4;
                f.Write((byte)Math.Min(255,Math.Max(0,k-8)*255/235));
            }
        }
    }
    static void Main(){
        Bake("feibai",new Rectangle(0,330,1216,174));
        Bake("drop",new Rectangle(412,183,204,440));
    }
}
