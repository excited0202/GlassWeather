using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;
using System.Windows.Media;
using PixelFormat=System.Drawing.Imaging.PixelFormat;

// Sample only the exposed perimeter. The middle transmits the actual desktop,
// even between samples. No secondary HWND, acrylic, display-affinity or desktop recording.
internal sealed class LiveBackdrop {
    [StructLayout(LayoutKind.Sequential)] internal struct Box {public int left,top,right,bottom;}
    [DllImport("user32.dll")] internal static extern bool GetWindowRect(IntPtr hwnd,out Box r);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd,IntPtr dc);
    [DllImport("gdi32.dll",SetLastError=true)] static extern bool BitBlt(IntPtr dst,int x,int y,int w,int h,IntPtr src,int sx,int sy,int rop);
    [DllImport("gdi32.dll")] static extern int ExcludeClipRect(IntPtr dc,int l,int t,int r,int b);
    internal const int Band=6;
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr screen);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool GdiFlush();
    [StructLayout(LayoutKind.Sequential)] struct Bmi {
        public int size,w,h;public short planes,bpp;public int compression,image,xppm,yppm,used,important;
    }
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc,ref Bmi info,uint usage,out IntPtr bits,IntPtr section,uint offset);
    internal sealed class Surface:IDisposable{
        IntPtr dc,dib,bits,original;int width,height,cut;
        byte[] topBottom,leftRight;
        void Ensure(int w,int h,int gutter){
            if(dc!=IntPtr.Zero && w==width && h==height && cut==gutter)return;
            Dispose();width=w;height=h;cut=gutter;
            var info=new Bmi{size=40,w=w+Band*2,h=-(h+Band*2),planes=1,bpp=32};
            dc=CreateCompatibleDC(IntPtr.Zero);
            dib=CreateDIBSection(dc,ref info,0,out bits,IntPtr.Zero,0);
            if(dc==IntPtr.Zero || dib==IntPtr.Zero || bits==IntPtr.Zero)throw new System.ComponentModel.Win32Exception();
            original=SelectObject(dc,dib);int l=Band+cut,r=Band+w-1-cut;
            if(original==IntPtr.Zero || original==new IntPtr(-1) || ExcludeClipRect(dc,Band,Band,l,Band+h)==0 ||
               ExcludeClipRect(dc,l+1,Band,r,Band+h)==0 || ExcludeClipRect(dc,r+1,Band,Band+w,Band+h)==0)
                throw new System.ComponentModel.Win32Exception();
        }
        internal void Read(Box rect,int p,int gutter,out byte[] tb,out byte[] lr){
            int w=rect.right-rect.left,h=rect.bottom-rect.top,bw=w+Band*2,bh=h+Band*2;
            Ensure(w,h,Math.Min(gutter,w/3));
            var src=GetDC(IntPtr.Zero);try{
                if(src==IntPtr.Zero || !BitBlt(dc,0,0,bw,bh,src,rect.left-Band,rect.top-Band,0x00CC0020) || !GdiFlush())
                    throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            }finally{if(src!=IntPtr.Zero)ReleaseDC(IntPtr.Zero,src);}
            if(topBottom==null||topBottom.Length!=p*Band*2*4)topBottom=new byte[p*Band*2*4];
            if(leftRight==null||leftRight.Length!=(Band*2+2)*h*4)leftRight=new byte[(Band*2+2)*h*4];
            tb=topBottom;lr=leftRight;
            for(int i=0;i<Band;i++){
                Marshal.Copy(IntPtr.Add(bits,(i*bw+Band)*4),tb,i*p*4,w*4);
                Marshal.Copy(IntPtr.Add(bits,((i+Band+h)*bw+Band)*4),tb,(i+Band)*p*4,w*4);
            }
            for(int y=0;y<h;y++){
                var row=IntPtr.Add(bits,(y+Band)*bw*4);int k=y*(Band*2+2)*4;
                Marshal.Copy(row,lr,k,Band*4);Marshal.Copy(IntPtr.Add(row,(Band+w)*4),lr,k+Band*4,Band*4);
                lr[k+Band*8+1]=Marshal.ReadByte(row,(Band+cut)*4+1);
                lr[k+Band*8+5]=Marshal.ReadByte(row,(Band+w-1-cut)*4+1);
            }
        }
        public void Dispose(){
            if(original!=IntPtr.Zero && original!=new IntPtr(-1))SelectObject(dc,original);
            if(dc!=IntPtr.Zero)DeleteDC(dc);if(dib!=IntPtr.Zero)DeleteObject(dib);
            original=dc=dib=bits=IntPtr.Zero;topBottom=leftRight=null;
        }
    }
    internal sealed class Field {
        internal int w,h,pitch;internal byte[] rgb;
        internal double luma,tone,detail;internal bool light,busy;
        internal int At(int side,int along,int deep){
            along=Math.Max(0,Math.Min((side<2?w:h)-1,along));
            return ((side*Band+Math.Max(0,Math.Min(Band-1,deep)))*pitch+along)*4;
        }
    }
    internal static Field Read(Box r,Bitmap fixture,bool previous,bool wasBusy=false,bool covered=false,Surface surface=null,double scale=1,byte[] reuse=null){
        int w=r.right-r.left,h=r.bottom-r.top,p=Math.Max(w,h);
        if(w<1||h<1||p>8192)throw new ArgumentOutOfRangeException();
        int nbytes=p*Band*4*4;
        var f=new Field{w=w,h=h,pitch=p,rgb=reuse!=null && reuse.Length==nbytes?reuse:new byte[nbytes]};
        byte[] tb,lr;
        if(fixture==null){
            // One compositor readback, clipped to the exterior and two 1px gutters.
            // Neither the weather content nor the interior desktop enters the buffer.
            surface.Read(r,p,Math.Max(1,(int)Math.Round(12*scale)),out tb,out lr);
        }else{
        using(var strips=new Bitmap(p,Band*2,PixelFormat.Format32bppArgb))
        using(var sides=new Bitmap(Band*2+2,h,PixelFormat.Format32bppArgb)){
            using(var g=Graphics.FromImage(strips))using(var s=Graphics.FromImage(sides)){
                    g.DrawImage(fixture,new Rectangle(0,0,w,Band),new Rectangle(0,0,w,Band),GraphicsUnit.Pixel);
                    g.DrawImage(fixture,new Rectangle(0,Band,w,Band),new Rectangle(0,h-Band,w,Band),GraphicsUnit.Pixel);
                    s.DrawImage(fixture,new Rectangle(0,0,Band,h),new Rectangle(0,0,Band,h),GraphicsUnit.Pixel);
                    s.DrawImage(fixture,new Rectangle(Band,0,Band,h),new Rectangle(w-Band,0,Band,h),GraphicsUnit.Pixel);
                    for(int i=0;i<2;i++)s.DrawImage(fixture,new Rectangle(Band*2+i,0,1,h),new Rectangle(i==0?12:w-13,0,1,h),GraphicsUnit.Pixel);
            }
            tb=Bytes(strips);lr=Bytes(sides);
        }}
        {
            for(int d=0;d<Band;d++){
                Buffer.BlockCopy(tb,(Band-1-d)*p*4,f.rgb,f.At(0,0,d),w*4);
                Buffer.BlockCopy(tb,(Band+d)*p*4,f.rgb,f.At(1,0,d),w*4);
                for(int y=0;y<h;y++){
                    Buffer.BlockCopy(lr,(y*(Band*2+2)+Band-1-d)*4,f.rgb,f.At(2,y,d),4);
                    Buffer.BlockCopy(lr,(y*(Band*2+2)+Band+d)*4,f.rgb,f.At(3,y,d),4);
                }
            }
            // These two clear side gutters never supply image pixels. Count only
            // fine brightness transitions, to avoid tinting pictures like documents.
            int edges=0,total=0,step=(Band*2+2)*4;
            int threshold=covered?38:46;
            for(int y=40;y<h-40;y++)for(int i=0;i<2;i++){
                int k=y*step+(Band*2+i)*4;
                if(Math.Abs(lr[k+1]-lr[k-step+1])>threshold)edges++;
                total++;
            }
            // A single vertical probe can fall between letters. Also look for
            // repeated fine transitions along the uncovered outside strips.
            int detailedSides=0;
            for(int side=0;side<4;side++){
                int changes=0,count=0,len=side<2?w:h;
                for(int d=0;d<Band;d+=2)for(int i=1;i<len;i++){
                    int k=f.At(side,i,d);
                    if(Math.Abs(f.rgb[k+1]-f.rgb[k-3])>43)changes++;count++;
                }
                if(changes>count*(wasBusy?.045:.075))detailedSides++;
            }
            f.busy=(total>0 && edges>total*(wasBusy?.042:.075)) || detailedSides>=1;
        }
        int n=0;double sum=0;
        for(int side=0;side<4;side++)for(int i=0;i<(side<2?w:h);i+=4){
            int k=f.At(side,i,2);sum+=f.rgb[k]*.0722+f.rgb[k+1]*.7152+f.rgb[k+2]*.2126;n++;
        }
        f.luma=sum/n;f.light=f.luma>(previous?126:144);
        // The ink can choose a polarity. The large glass surface need not.
        double u=Math.Max(0,Math.Min(1,(f.luma-92)/89));
        f.tone=u*u*(3-2*u);f.detail=f.busy?1:0;return f;
    }
    // Per visible session, not per sampled bitmap. Advance the old trajectory
    // before retargeting, even when a second switch arrives between frames.
    internal sealed class Adaptation {
        internal bool Moving;bool ready;double t0,a,b,goal,detailGoal;
        internal void Step(Field f,double now,bool animate){
            double dest=f.tone,density=f.detail;
            if(!ready||!animate){ready=true;Moving=false;a=goal=dest;b=detailGoal=density;t0=now;return;}
            double u=Math.Max(0,Math.Min(1,(now-t0)/.24)),s=u*u*(3-2*u);
            f.tone=a+(goal-a)*s;f.detail=b+(detailGoal-b)*s;
            if(Math.Abs(dest-goal)>.025 || (dest!=goal && (dest==0||dest==1)) || detailGoal!=density){
                a=f.tone;b=f.detail;t0=now;goal=dest;detailGoal=density;u=0;
            }
            Moving=u<1 && (Math.Abs(f.tone-goal)>.00001 || Math.Abs(f.detail-detailGoal)>.00001);
        }
    }
    static byte[] Bytes(Bitmap b){
        var d=b.LockBits(new Rectangle(0,0,b.Width,b.Height),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
        try{var a=new byte[d.Stride*b.Height];Marshal.Copy(d.Scan0,a,0,a.Length);return a;}finally{b.UnlockBits(d);}
    }
    internal static bool Same(Field a,Field b){
        if(a==null || b==null || a.w!=b.w || a.h!=b.h || a.light!=b.light || a.busy!=b.busy)return false;
        for(int side=0;side<4;side++)for(int d=0;d<Band;d++){
            int i=a.At(side,0,d),end=i+4*(side<2?a.w:a.h);
            for(;i<end;i+=4)if(a.rgb[i]!=b.rgb[i] || a.rgb[i+1]!=b.rgb[i+1] || a.rgb[i+2]!=b.rgb[i+2])return false;
        }
        return true;
    }
    struct Edge {internal int k,h,v;internal float nx,blend,glint;internal byte alpha;}
    internal sealed class Frame {
        internal int w,h;internal double dpiX,dpiY;internal byte[] pixels;
        internal Field ink;
    }
    internal sealed class Plan {
        internal int w,h,sw,sh;internal double scale;readonly Edge[] edges;
        internal Plan(Field f,double s){
            sw=f.w;sh=f.h;scale=s;w=(int)Math.Ceiling(sw*.8);h=(int)Math.Ceiling(sh*.8);
            var map=new System.Collections.Generic.List<Edge>();
            double reach=Math.Min(37*s,Math.Min(sw,sh)*.5);
            for(int y=0;y<h;y++)for(int x=0;x<w;x++){
                int k=(y*w+x)*4;
                double px=(x+.5)*sw/w,py=(y+.5)*sh/h,ex=Math.Min(px,sw-px),ey=Math.Min(py,sh-py);
                if(Math.Min(ex,ey)>7*s && (ex>=reach || ey>=reach))continue;
                double a=Math.Max(0,reach-ex),b=Math.Max(0,reach-ey);
                double norm=a==0?b:b==0?a:Math.Pow(a*a*a+b*b*b,1.0/3);
                double depth=Math.Max(0,reach-norm)/s;
                if(depth>=7)continue;
                double total=Math.Max(.001,a*a+b*b),nx=a*a/total,ny=b*b/total;
                int hor=py<sh*.5?0:1,vert=px<sw*.5?2:3;
                double t=Math.Max(0,1-depth/4.6),lip=Math.Sin(Math.PI*.78*t);
                // The vector stroke is the only white highlight. Refraction has
                // its own short falloff, so the upper corner never gets a second white band.
                double shoulder=Math.Max(0,1-depth/6.5);
                double power=.68*lip+.32*shoulder*shoulder*(3-2*shoulder);
                int dist=(int)Math.Round((Band-1)*Math.Sin(t*Math.PI*.82));
                map.Add(new Edge{k=k,h=f.At(hor,(int)(px+nx*5*s*(vert==2?-1:1)),dist),
                    v=f.At(vert,(int)(py+ny*5*s*(hor==0?-1:1)),dist),nx=(float)nx,
                    blend=(float)(.70*power),
                    glint=(float)(-.11*((hor==1?ny:0)+(vert==3?nx:0))*Math.Exp(-Math.Pow((depth-.85)/.65,2))),
                    alpha=(byte)Math.Round(178*power)});
            }
            edges=map.ToArray();
        }
        byte[] substrate,lastGrid;int lastTone=-1,lastDensity=-1;bool pending;long nextTint;
        internal bool TintDue(){return pending && System.Diagnostics.Stopwatch.GetTimestamp()>=nextTint;}
        internal void Draw(Field f,Frame frame){
            // Fold the broad scatter and the bevel into ONE uploaded texture.
            // Interpolate just nine colour stops per row (fixed point in the hot loop).
            const int cols=9,rows=11;
            // On a busy background carry type contrast in the shell itself.
            // The existing animated outline owns the tint, refraction and corners.
            int tone=(int)Math.Round(f.tone*255),density=(int)Math.Round(f.detail*255);
            int skin=(int)Math.Round(27+5*f.tone+(84+7*f.tone)*f.detail),scatter=(int)Math.Round(80+19*f.detail);
            int alpha=skin+(scatter*(255-skin)+127)/255,core=(int)Math.Round(22+228*f.tone);
            long now=System.Diagnostics.Stopwatch.GetTimestamp();
            bool reset=substrate==null || tone!=lastTone || density!=lastDensity;
            if(reset || now>=nextTint){
                pending=false;
                nextTint=now+System.Diagnostics.Stopwatch.Frequency/8;
                var grid=Diffuse(f);int delta=0;
                if(!reset)for(int i=0;i<grid.Length;i++)delta=Math.Max(delta,Math.Abs(grid[i]-lastGrid[i]));
                if(reset || delta>6){
            var line=new int[cols*3];if(substrate==null)substrate=new byte[w*h*4];
            for(int y=0;y<h;y++){
                double gy=(rows-1.0)*y/Math.Max(1,h-1);int iy=Math.Min(rows-2,(int)gy);
                for(int j=0;j<cols*3;j++){
                    int off=iy*cols*3+j;double val=grid[off]+(gy-iy)*(grid[off+cols*3]-grid[off]);
                    line[j]=(int)Math.Round(65536*(core*skin+val*(alpha-skin))/alpha);
                }
                int k=y*w*4;
                for(int i=0;i<cols-1;i++){
                    int len=(i+1)*w/(cols-1)-i*w/(cols-1),off=i*3;if(len==0)continue;
                    int b=line[off],g=line[off+1],r=line[off+2];
                    int db=(line[off+3]-b)/len,dg=(line[off+4]-g)/len,dr=(line[off+5]-r)/len;
                    for(int x=0;x<len;x++){substrate[k++]=(byte)(b>>16);substrate[k++]=(byte)(g>>16);substrate[k++]=(byte)(r>>16);substrate[k++]=(byte)alpha;b+=db;g+=dg;r+=dr;}
                }
            }
                    lastGrid=grid;lastTone=tone;lastDensity=density;
                }
            }else pending=true;
            if(frame.pixels==null||frame.pixels.Length!=substrate.Length)frame.pixels=new byte[substrate.Length];
            var px=frame.pixels;Buffer.BlockCopy(substrate,0,px,0,px.Length);
            foreach(var e in edges){
                for(int c=0;c<3;c++){
                    float sample=f.rgb[e.h+c]*(1-e.nx)+f.rgb[e.v+c]*e.nx;
                    float baseTone=px[e.k+c],v=baseTone+(sample-baseTone)*e.blend;
                    px[e.k+c]=(byte)(v+(e.glint>=0?255-v:v)*e.glint);
                }
                px[e.k+3]=(byte)(alpha+((255-alpha)*e.alpha+100)/200);
            }
            frame.w=w;frame.h=h;frame.dpiX=96*scale*w/sw;frame.dpiY=96*scale*h/sh;
            // Publish only scalar appearance values; sampled strips stay worker-owned.
            frame.ink=new Field{light=f.light,busy=f.busy,luma=f.luma,tone=f.tone,detail=f.detail};
        }
        internal BitmapSource Render(Field f){
            var frame=new Frame();Draw(f,frame);
            var bmp=BitmapSource.Create(w,h,frame.dpiX,frame.dpiY,PixelFormats.Bgra32,null,frame.pixels,w*4);bmp.Freeze();return bmp;
        }
    }
    internal static void CheckAdaptation(){
        const int size=96;var adapt=new Adaptation();
        var f=new Field{w=size,h=size,pitch=size,rgb=new byte[size*Band*4*4]};var plan=new Plan(f,1);
        Func<double,bool,bool,int[]> frame=(time,bright,animate)=>{
            f.tone=bright?1:0;f.detail=bright?1:0;adapt.Step(f,time,animate);
            // Hot red surroundings, not the interior pixel. Refraction must be
            // visible in the very first frame, before the slower tint moves.
            for(int i=0;i<f.rgb.Length;i+=4)f.rgb[i+2]=(byte)(bright?255:0);
            var bmp=plan.Render(f);int w=bmp.PixelWidth,h=bmp.PixelHeight;var row=new byte[w*4];
            bmp.CopyPixels(new System.Windows.Int32Rect(0,h/2,w,1),row,w*4,0);
            return new[]{row[2*4+2]-row[2*4+1],(int)row[(w/2)*4+1],(int)row[(w/2)*4+3]};
        };
        var start=frame(0,false,true);var edge=frame(.10,true,true);
        if(f.tone!=0 || edge[0]<60 || edge[0]>210 || Math.Abs(edge[1]-start[1])>3)
            throw new InvalidOperationException("Edge did not retain both live refraction and material tint");
        frame(.19,true,true);double before=f.tone;var middle=frame(.20,true,true);
        double pivot=f.tone;var reverse=frame(.20,false,true);
        if(before<=0||pivot<=before||pivot>=1||Math.Abs(f.tone-pivot)>.0001||middle[2]!=reverse[2])
            throw new InvalidOperationException("Retarget jumped at the reversal");
        frame(.27,false,true);if(f.tone>=pivot||f.tone<=0)throw new InvalidOperationException("Missed mid-flight reversal");
        double again=f.tone;frame(.27,true,true);if(Math.Abs(f.tone-again)>.0001)throw new InvalidOperationException("Second reversal jumped");
        frame(.52,true,true);if(adapt.Moving||f.tone!=1||f.detail!=1)throw new InvalidOperationException("Adaptation failed to settle");
        frame(.53,false,false);if(adapt.Moving||f.tone!=0)throw new InvalidOperationException("Reduced motion ignored");
        Console.Error.WriteLine("Material: live bevel and tinted rim, two continuous reversals, settled endpoint and reduced motion verified");
    }
    // Small, broad colour field estimated from the existing perimeter samples.
    // It scatters ambient colour, while fine desktop detail passes only through
    // the direct channel. No screen grabs, new polling or capture of card content.
    static byte[] Diffuse(Field f){
        const int cols=9,rows=11;
        var rails=new double[4,rows,3];var px=new byte[cols*rows*3];
        for(int side=0;side<4;side++){
            int len=side<2?f.w:f.h,n=side<2?cols:rows;
            for(int i=0;i<n;i++){
                double at=i*(len-1.0)/(n-1),rad=Math.Max(12,len*.17),sum=0;
                for(int j=Math.Max(0,(int)(at-rad));j<Math.Min(len,at+rad);j+=3){
                    double u=(j-at)/rad,weight=(1-u*u)*(1-u*u);sum+=weight;
                    int off=f.At(side,j,2);
                    for(int c=0;c<3;c++)rails[side,i,c]+=f.rgb[off+c]*weight;
                }
                for(int c=0;c<3;c++)rails[side,i,c]/=Math.Max(.001,sum);
            }
        }
        for(int y=0;y<rows;y++)for(int x=0;x<cols;x++){
            double u=(x+.5)/cols,v=(y+.5)/rows;int k=(y*cols+x)*3;
            for(int c=0;c<3;c++){
                double ambient=.5*((1-v)*rails[0,x,c]+v*rails[1,x,c]+(1-u)*rails[2,y,c]+u*rails[3,y,c]);
                // Peripheral colour is a lighting cue, not an image of the
                // covered desktop: keep its cast subtle even beside saturated windows.
                px[k+c]=(byte)(.30*ambient+.70*(25+223*f.tone));
            }
        }
        return px;
    }
    internal static System.Windows.Media.Brush Lens(Field f,double s){
        // Detached preview/fixture path only. The live sampler owns its plan per opening.
        var brush=new ImageBrush(new Plan(f,s).Render(f)){Stretch=Stretch.Fill};brush.Freeze();return brush;
    }
}
