using System;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Threading;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Drawing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Windows.Media.Animation;
using M=System.Windows.Media;

// Standalone diagnostic: the reference, centre and bent edge are all read from
// one presented scanline. No weather service, tray instance or external input.
internal static class OpticsBench {
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
    internal static void Run(string path,bool enforce){
        var asm=Assembly.LoadFile(Path.GetFullPath(path));var type=asm.GetType("GlassWeather",true);
        const BindingFlags flags=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
        var app=Activator.CreateInstance(type);
        var card=(Window)type.GetMethod("LoadCard",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,null);
        type.GetField("card",flags).SetValue(app,card);
        var motion=Activator.CreateInstance(asm.GetType("CardMotion"),flags,null,new object[]{card},null);
        motion.GetType().GetMethod("Target",flags).Invoke(motion,new object[]{true});motion.GetType().GetMethod("Finish",flags).Invoke(motion,null);
        type.GetField("motion",flags).SetValue(app,motion);
        ((UIElement)card.FindName("Body")).Visibility=Visibility.Hidden;
        var area=SystemParameters.WorkArea;var w=card.Width;var h=card.Height;
        var bg=new Window{Width=w+16,Height=h+16,Left=area.Right-w-38,Top=area.Bottom-h-38,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,Topmost=true,ShowActivated=false,ShowInTaskbar=false};
        var panel=new Grid{ClipToBounds=true};var canvas=new Canvas();var shift=new M.TranslateTransform();canvas.RenderTransform=shift;
        for(int i=0;i<22;i++){
            var stripe=new Border{Width=w+16,Height=32,Background=i%2==0?M.Brushes.RoyalBlue:M.Brushes.OrangeRed};
            Canvas.SetTop(stripe,32*i);canvas.Children.Add(stripe);
        }
        panel.Children.Add(canvas);
        // The desktop immediately under the bevel stays black throughout.
        panel.Children.Add(new Border{HorizontalAlignment=HorizontalAlignment.Left,Width=12,Margin=new Thickness(8,0,0,0),Background=M.Brushes.Black});
        bg.Content=panel;card.ShowActivated=false;card.Left=bg.Left+8;card.Top=bg.Top+8;
        type.GetMethod("WireBackdrop",flags).Invoke(app,null);
        var times=new List<double>();var centreTimes=new List<double>();var ratio=new List<double>();var gaps=new List<double>();
        try{
            var black=new Border{Background=M.Brushes.Black};panel.Children.Add(black);
            bg.Show();card.Show();
            type.GetMethod("Pump",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{520});
            var hwnd=new WindowInteropHelper(card).Handle;LiveBackdrop.Box r;LiveBackdrop.GetWindowRect(hwnd,out r);
            double sc=HwndSource.FromHwnd(hwnd).CompositionTarget.TransformToDevice.M11;
            int n=(int)Math.Ceiling(32*sc);
            using(var patch=new Bitmap(n,n))using(var painter=Graphics.FromImage(patch)){
                painter.CopyFromScreen(r.left,r.top,0,0,patch.Size);
                int floor=patch.GetPixel(n-1,n-1).R,peak=0,bright=0;
                for(int i=0;i<n;i++){int d=patch.GetPixel(i,i).R-floor;peak=Math.Max(peak,d);if(d>8)bright++;}
                Console.Error.WriteLine("Upper-left diagonal on black: bright samples={0}, peak above centre={1}/255; scale={2:F2}",bright,peak,sc);
                if(enforce && (bright>Math.Ceiling(2*sc) || peak>78))throw new InvalidDataException("Broad specular band");
            }
            panel.Children.Remove(black);
            shift.BeginAnimation(M.TranslateTransform.YProperty,new DoubleAnimation(0,-64,TimeSpan.FromMilliseconds(560)){RepeatBehavior=RepeatBehavior.Forever});
            int dx=(int)Math.Round(4*sc),edge=dx+(int)Math.Round(3*sc),end=dx+(r.right-r.left)/2;
            var loop=new DispatcherFrame();var clock=Stopwatch.StartNew();double changed=0,last=0;int sign=0,events=0;
            bool waiting=false,waitingCentre=false;Exception error=null;
            // The probe must not block the same WPF dispatcher which presents the
            // moving stripes and the card. Both binaries use this identical observer.
            var dispatcher=card.Dispatcher;
            Task.Factory.StartNew(()=>{
                var ctx=SetThreadDpiAwarenessContext(new IntPtr(-4));
                try{using(var strip=new Bitmap(end+1,1))using(var dc=Graphics.FromImage(strip)){
                while(clock.ElapsedMilliseconds<=4300){
                    Thread.Sleep(8);
                    dc.CopyFromScreen(r.left-dx,(r.top+r.bottom)/2,0,0,strip.Size);
                    double now=clock.Elapsed.TotalMilliseconds;
                    var refC=strip.GetPixel(0,0);var rim=strip.GetPixel(edge,0);var c=strip.GetPixel(end,0);
                    if(now<650)continue;
                    if(last>0)gaps.Add(now-last);last=now;
                    int v=refC.R-refC.B,edgeV=rim.R-rim.B,coreV=c.R-c.B;
                    if(Math.Abs(v)<100)continue;
                    if(Math.Sign(v)!=sign){sign=Math.Sign(v);changed=now;waiting=waitingCentre=events++>0;}
                    if(waiting && edgeV*sign>35){times.Add(now-changed);waiting=false;}
                    if(waitingCentre && coreV*sign>25){centreTimes.Add(now-changed);waitingCentre=false;}
                    if(now-changed>70)ratio.Add((double)coreV/v);
                }}}catch(Exception ex){error=ex;}
                finally{
                    if(ctx!=IntPtr.Zero)SetThreadDpiAwarenessContext(ctx);
                    dispatcher.BeginInvoke(new Action(()=>loop.Continue=false));
                }
            },CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
            Dispatcher.PushFrame(loop);
            if(error!=null)throw error;
            if(events<9 || times.Count<8 || ratio.Count<15)throw new InvalidDataException("Insufficient moving-bar data: "+events+"/"+times.Count+"/"+ratio.Count);
            Func<List<double>,double,double> pct=(xs,q)=>xs.OrderBy(x=>x).ElementAt((int)((xs.Count-1)*q));
            double med=pct(times,.5),p90=pct(times,.9),trans=pct(ratio,.5);
            Console.Error.WriteLine("Crossings={0} centre contrast transfer={1:P0}, detected centre lag median={2:F0}ms, edge median={3:F0}ms P90={4:F0}ms; probe interval median={5:F0}ms P90={6:F0}ms",times.Count,trans,pct(centreTimes,.5),med,p90,pct(gaps,.5),pct(gaps,.9));
            if(enforce && (trans<.52 || trans>.76 || med>75 || p90>115))throw new InvalidDataException("Regular-material density/latency target missed");
        }finally{card.Hide();card.Close();bg.Close();}
    }
}
