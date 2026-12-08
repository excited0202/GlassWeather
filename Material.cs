using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using M=System.Windows.Media;
using Image=System.Windows.Controls.Image;
using Point=System.Windows.Point;

internal static class Material {
    internal static M.ImageSource Icon(int? code){
        var group=new DrawingGroup();
        using(var g=group.Open()){
            g.DrawRectangle(M.Brushes.Transparent,null,new Rect(0,0,48,48));
            int n=code??-1;
            if(n==0 || n==1 || n==2){
                double x=n==0?24:31,y=n==0?24:15;
                var rays=new M.Pen(M.Brushes.Gold,3){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
                for(int i=0;i<8;i++){double a=i*Math.PI/4;g.DrawLine(rays,new Point(x+12*Math.Cos(a),y+12*Math.Sin(a)),new Point(x+16*Math.Cos(a),y+16*Math.Sin(a)));}
                g.DrawEllipse(new LinearGradientBrush(M.Colors.LemonChiffon,M.Colors.Orange,75),null,new Point(x,y),9,9);
            }
            if(n!=0){
                var cloud=Geometry.Parse("M 11,33 C 0,33 1,19 12,18 C 16,7 30,8 34,18 C 47,17 49,33 37,33 Z");
                g.DrawGeometry(new LinearGradientBrush(M.Colors.White,M.Colors.LightSteelBlue,85),new M.Pen(new SolidColorBrush(M.Color.FromArgb(130,80,110,140)),1),cloud);
                if(n>=95)g.DrawGeometry(M.Brushes.Gold,null,Geometry.Parse("M24,28 L18,38 L24,37 L22,45 L32,33 L26,34 Z"));
                else if(n>=51){
                    var p=new M.Pen(M.Brushes.DeepSkyBlue,2.8){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
                    for(int x=15;x<36;x+=8){
                        if((n>=71&&n<=77)||n==85||n==86)g.DrawEllipse(M.Brushes.White,null,new Point(x,39),2,2);
                        else g.DrawLine(p,new Point(x,36),new Point(x-2,41));
                    }
                }
            }
        }
        var result=new DrawingImage(group);result.Freeze();return result;
    }
    internal static RenderTargetBitmap Render(UIElement element,int w,int h) {
        element.Measure(new System.Windows.Size(w,h));element.Arrange(new Rect(0,0,w,h));element.UpdateLayout();
        var bitmap=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
        bitmap.Render(element);return bitmap;
    }
    internal static void Encode(BitmapSource bitmap,Stream output) {
        var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bitmap));enc.Save(output);
    }
    internal static Image Symbol(M.ImageSource source) {return new Image {Source=source,Stretch=Stretch.Uniform};}
}
