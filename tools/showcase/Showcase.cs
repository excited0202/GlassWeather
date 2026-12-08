// Documentation renderer: references the released GlassWeather.exe. No application
// source is recompiled, no desktop is captured, and the window is never shown.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Globalization;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows;
using System.Windows.Media.Imaging;
using Forms=System.Windows.Forms;
using P=System.Drawing.PointF;
using PFormat=System.Drawing.Imaging.PixelFormat;

internal static class Showcase {
    const int W=736,H=498,X=316,Y=36,CW=342,CH=426,Frames=64;
    const BindingFlags B=BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Instance|BindingFlags.Static;
    static Color Hex(string value){return ColorTranslator.FromHtml("#"+value);}
    static void Label(Graphics g,string text,float x,float y,float size,string hex,bool bold=false){
        using(var f=new Font("Segoe UI",size,bold?System.Drawing.FontStyle.Bold:System.Drawing.FontStyle.Regular,GraphicsUnit.Pixel))
        using(var b=new SolidBrush(Hex(hex)))g.DrawString(text,f,b,x,y,StringFormat.GenericTypographic);
    }
    static GraphicsPath Sweep(float level,float offset){
        var p=new GraphicsPath();
        p.AddBezier(new P(-180,level+80+offset),new P(18,level+136+offset),new P(132,level-80+offset),new P(309,level+offset));
        p.AddBezier(new P(309,level+offset),new P(462,level+77+offset),new P(545,level+56+offset),new P(910,level-181+offset));
        return p;
    }
    static Bitmap Wallpaper(double t){
        var b=new Bitmap(W,H,PFormat.Format32bppArgb);
        using(var g=Graphics.FromImage(b)){
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using(var baseFill=new LinearGradientBrush(new Rectangle(0,0,W,H),Hex("0B2234"),Hex("243B60"),18))g.FillRectangle(baseFill,0,0,W,H);
            // One continuous printed ribbon: its outer contours are visible on
            // BOTH sides of the window. Everything below is wallpaper, not glass.
            float wave=(float)(64*Math.Sin(t)),shift=(float)(51*Math.Cos(t));
            var saved=g.Save();g.TranslateTransform(shift,wave);
            using(var outer=Sweep(247,0))
            using(var brush=new LinearGradientBrush(new P(-225,210),new P(970,280),Hex("11B4B0"),Hex("9861D6"))){
                brush.InterpolationColors=new ColorBlend(5){Colors=new[]{Hex("178D8B"),Hex("58E9CA"),Hex("78B4F5"),Hex("7774DB"),Hex("C48FEF")},Positions=new[]{0f,.38f,.55f,.71f,1f}};
                using(var pen=new Pen(brush,74)){pen.LineJoin=LineJoin.Round;g.DrawPath(pen,outer);}
            }
            for(int i=0;i<4;i++)using(var line=Sweep(247,-48-i*5))using(var pen=new Pen(Color.FromArgb(145-i*22,165,245,229),i==0?1.4f:1f))g.DrawPath(pen,line);
            using(var line=Sweep(247,43))using(var pen=new Pen(Hex("FFD097"),3))g.DrawPath(pen,line);
            g.Restore(saved);
            // A second, warm light source traverses the upper-right continuous corner.
            float ox=674+(float)(32*Math.Sin(t)),oy=-11+(float)(22*Math.Cos(t));
            var disc=new RectangleF(ox-84,oy-84,168,168);
            using(var sun=new LinearGradientBrush(disc,Hex("F88B76"),Hex("FFD596"),65))g.FillEllipse(sun,disc);
            for(int j=0;j<3;j++)using(var pen=new Pen(Color.FromArgb(155-32*j,255,204,155),1)){
                float radius=89+5*j;g.DrawEllipse(pen,ox-radius,oy-radius,2*radius,2*radius);
            }
            // Small registration marks provide static reference points.
            using(var p=new Pen(Color.FromArgb(75,190,220,223),1)){
                for(int i=0;i<9;i++)g.DrawLine(p,35+i*23,459,35+i*23,459+(i%4==0?8:4));
                g.DrawLine(p,35,459,219,459);
            }
            Label(g,"GLASSWEATHER",34,33,15,"E0F6F3",true);
            Label(g,"MATERIAL STUDY     /     01",35,55,10,"9DBBC6");
            Label(g,"Light in motion",33,379,27,"F2FBFA",true);
            Label(g,"TRANSMISSION   /   REFRACTION",35,420,10,"B5CDD0");
        }return b;
    }
    static Bitmap Fixture(Bitmap full){
        // The released offline sampler expects its first/last 6 rows and columns
        // to hold the exterior strips normally read from the desktop.
        var f=full.Clone(new Rectangle(X,Y,CW,CH),PFormat.Format32bppArgb);
        using(var g=Graphics.FromImage(f)){
            foreach(var pair in new[]{
                new[]{new Rectangle(0,0,CW,6),new Rectangle(X,Y-6,CW,6)},
                new[]{new Rectangle(0,CH-6,CW,6),new Rectangle(X,Y+CH,CW,6)},
                new[]{new Rectangle(0,0,6,CH),new Rectangle(X-6,Y,6,CH)},
                new[]{new Rectangle(CW-6,0,6,CH),new Rectangle(X+CW,Y,6,CH)}})
                g.DrawImage(full,pair[0],pair[1],GraphicsUnit.Pixel);
        }return f;
    }
    static Bitmap Layer(Window card){
        var root=(UIElement)card.Content;
        root.Measure(new System.Windows.Size(CW,CH));root.Arrange(new Rect(0,0,CW,CH));root.UpdateLayout();
        var rt=new RenderTargetBitmap(CW,CH,96,96,System.Windows.Media.PixelFormats.Pbgra32);rt.Render(root);
        var b=new Bitmap(CW,CH,PFormat.Format32bppPArgb);
        var data=b.LockBits(new Rectangle(0,0,CW,CH),ImageLockMode.WriteOnly,PFormat.Format32bppPArgb);
        try{rt.CopyPixels(Int32Rect.Empty,data.Scan0,data.Stride*CH,data.Stride);}finally{b.UnlockBits(data);}
        return b;
    }
    static void Macro(Bitmap bare,Bitmap glass,string file){
        // Identical physical rectangle before/after; no edge enhancement.
        var crop=new Rectangle(570,3,164,108);
        using(var output=new Bitmap(736,324))using(var g=Graphics.FromImage(output)){
            g.Clear(Hex("112838"));g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            Label(g,"EDGE STUDY",29,19,15,"E4F6F5",true);Label(g,"02     /     SAME CROP, SAME SCALE",178,23,10,"A7C3CB");
            var left=new Rectangle(28,58,328,216);var right=new Rectangle(380,58,328,216);
            g.InterpolationMode=InterpolationMode.NearestNeighbor;g.PixelOffsetMode=PixelOffsetMode.Half;
            g.DrawImage(bare,left,crop,GraphicsUnit.Pixel);g.DrawImage(glass,right,crop,GraphicsUnit.Pixel);
            Label(g,"01    BACKDROP",28,286,12,"D7EEED",true);Label(g,"02    THROUGH GLASS",380,286,12,"D7EEED",true);
            Label(g,"2x",328,286,12,"94B7BD");Label(g,"2x",680,286,12,"94B7BD");
            output.Save(file,ImageFormat.Png);
        }
    }
    [STAThread] public static int Main(string[] args){
        var dir=Path.GetFullPath(args[0]);Directory.CreateDirectory(dir);
        var type=typeof(GlassWeather);var app=new GlassWeather();
        var card=(Window)type.GetMethod("LoadCard",B).Invoke(null,null);type.GetField("card",B).SetValue(app,card);
        var m=type.Assembly.GetType("CardMotion",true);
        var motion=Activator.CreateInstance(m,B,null,new object[]{card},null);
        m.GetMethod("Target",B).Invoke(motion,new object[]{true});m.GetMethod("Finish",B).Invoke(motion,null);
        var start=new DateTime(2026,12,4);var hours=Enumerable.Range(0,48);
        var forecast=new Forecast{current=new Current{time="2026-12-04T11:45",temperature_2m=26,apparent_temperature=27,weather_code=2},
            hourly=new Hourly{time=hours.Select(i=>start.AddHours(i).ToString("yyyy-MM-ddTHH:mm",CultureInfo.InvariantCulture)).ToArray(),
            temperature_2m=hours.Select(i=>(double?)(23+3*Math.Cos((i%24-14)*Math.PI/12))).ToArray(),
            precipitation_probability=hours.Select(i=>(int?)(i%5*5)).ToArray()},
            daily=new Daily{time=new[]{"2026-12-04"},temperature_2m_max=new double?[]{26},temperature_2m_min=new double?[]{20}}};
        using(var tray=new Forms.NotifyIcon()){
            type.GetField("tray",B).SetValue(app,tray);type.GetField("forecast",B).SetValue(app,forecast);type.GetMethod("Paint",B).Invoke(app,null);
            var apply=type.GetMethod("ApplyGlass",B);
            for(int i=0;i<Frames;i++)using(var scene=Wallpaper(i*Math.PI*2/Frames))using(var sample=Fixture(scene)){
                apply.Invoke(app,new object[]{sample,1.0});
                using(var glass=Layer(card))using(var frame=(Bitmap)scene.Clone()){
                    using(var g=Graphics.FromImage(frame))g.DrawImageUnscaled(glass,X,Y);
                    frame.Save(Path.Combine(dir,"f"+i.ToString("D3")+".png"),ImageFormat.Png);
                    if(i==0)Macro(scene,frame,Path.Combine(dir,"edge.png"));
                }
            }
            var icon=type.GetField("currentIcon",B).GetValue(app) as Icon;if(icon!=null)icon.Dispose();
        }card.Close();return 0;
    }
}
