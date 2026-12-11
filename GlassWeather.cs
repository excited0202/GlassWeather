using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Threading;
using System.Windows.Media.Animation;
using System.Windows.Input;
using Forms = System.Windows.Forms;
using M=System.Windows.Media;
using GlassPath=System.Windows.Shapes.Path;

public class Current {
    public double? temperature_2m, apparent_temperature;
    public int? weather_code;
    public string time;
}
public class Hourly {
    public string[] time;
    public double?[] temperature_2m;
    public int?[] precipitation_probability;
}
public class Daily {
    public string[] time;
    public double?[] temperature_2m_max, temperature_2m_min;
}
public class Forecast {
    public Current current;
    public Hourly hourly;
    public Daily daily;
}
public class GlassWeather {
    const int IntervalMinutes = 15;
    // Approximate district centre. No device location is requested.
    const string ForecastUrl = "https://api.open-meteo.com/v1/forecast?latitude=24.45&longitude=118.08&current=temperature_2m,apparent_temperature,weather_code&hourly=temperature_2m,precipitation_probability&daily=temperature_2m_min,temperature_2m_max&forecast_days=2&timezone=Asia%2FShanghai";
    static readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromSeconds(18) };
    const string OpenEvent = @"Local\SimingGlassWeather.Show.v1";
    static readonly string cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SimingGlassWeather", "forecast.json");
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    Window card;
    CardMotion motion;
    readonly Stopwatch motionClock=new Stopwatch();
    Forms.NotifyIcon tray;
    Icon currentIcon;
    Font menuFont;
    static System.Drawing.FontFamily UiFace(){
        try{return new System.Drawing.FontFamily("MiSans");}
        catch(ArgumentException){return new System.Drawing.FontFamily("Segoe UI");}
    }
    string displayedTemperature;
    Forecast forecast;
    bool fetching,failed;
    readonly DispatcherTimer timer = new DispatcherTimer();
    T Get<T>(string name) where T:class { return (T)card.FindName(name); }
    static Window LoadCard() {
        using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Weather.xaml")){
            var window=(Window)XamlReader.Load(stream);
            // A tray window is hidden and reused. Its logical focus survives,
            // but a mouse click must never turn that focus into a keyboard ring.
            KeyboardCues(window,false);
            window.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Tab || e.Key==Key.Left || e.Key==Key.Right || e.Key==Key.Up || e.Key==Key.Down)KeyboardCues(window,true);};
            window.PreviewMouseDown+=(s,e)=>KeyboardCues(window,false);
            window.PreviewTouchDown+=(s,e)=>KeyboardCues(window,false);
            window.Deactivated+=(s,e)=>KeyboardCues(window,false);
            SetInk(window,false);
            string fonts=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Microsoft","Windows","Fonts");
            if(File.Exists(Path.Combine(fonts,"MiSans-Regular.ttf")))
                window.FontFamily=new M.FontFamily(new Uri(fonts+Path.DirectorySeparatorChar),"./#MiSans, Microsoft YaHei UI");
            foreach(string name in new[]{"CloseCard","Stamp","Refresh"}){
                var el=(FrameworkElement)window.FindName(name);
                el.ToolTip=new ToolTip{Content=el.ToolTip,FontFamily=window.FontFamily};
            }
            return window;
        }
    }
    static void KeyboardCues(Window window,bool enabled){
        foreach(string name in new[]{"CloseCard","Refresh","SystemWeather"})
            ((Button)window.FindName(name)).Tag=enabled?"keyboard":null;
    }
    static Forecast Parse(string json) {
        var f=new JavaScriptSerializer().Deserialize<Forecast>(json);
        if(f==null || f.current==null || !f.current.temperature_2m.HasValue || f.hourly==null ||
           f.hourly.time==null || f.hourly.precipitation_probability==null ||
           f.hourly.time.Length!=f.hourly.precipitation_probability.Length) throw new InvalidDataException("天气数据不完整");
        DateTime.Parse(f.current.time,CultureInfo.InvariantCulture);
        foreach(string h in f.hourly.time) DateTime.Parse(h,CultureInfo.InvariantCulture);
        return f;
    }
    // Modify only foreground colours; no opacity animation on the window or text.
    // Sample the currently presented brush on reversal, not its old destination.
    static M.SolidColorBrush InkBrush(Window win,string key,M.Color dest,bool animate,int ms){
        var old=win.Resources[key] as M.SolidColorBrush;
        var brush=new M.SolidColorBrush(dest);
        if(animate && old!=null && old.Color!=dest){
            var from=old.Color;
            // WPF may not tick a newly attached clock until the next render.
            // Its base value must also be the visible colour during that gap.
            brush.Color=from;
            // Short perceptual (sRGB) ramp. The middle moves fastest so small
            // type spends little time close to the background luminance.
            var anim=new ColorAnimationUsingKeyFrames{Duration=TimeSpan.FromMilliseconds(ms)};
            for(int i=0;i<=8;i++){
                double t=i/8.0;
                anim.KeyFrames.Add(new LinearColorKeyFrame(Mix(from,dest,t*t*(3-2*t)),
                    KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms*t))));
            }
            anim.Completed+=(s,e)=>{brush.Color=dest;brush.BeginAnimation(M.SolidColorBrush.ColorProperty,null);};
            brush.BeginAnimation(M.SolidColorBrush.ColorProperty,anim);
        }else brush.Freeze();
        win.Resources[key]=brush;return brush;
    }
    static void SetInk(Window win,bool light,bool animate=false){
        win.Foreground=InkBrush(win,"GlassInk",light?M.Colors.Black:M.Colors.White,animate,145);
        byte tone=light?(byte)0:(byte)255;
        InkBrush(win,"ControlWash",M.Color.FromArgb(light?(byte)18:(byte)31,tone,tone,tone),animate,180);
        InkBrush(win,"ControlHover",M.Color.FromArgb(light?(byte)33:(byte)48,tone,tone,tone),animate,180);
        InkBrush(win,"ControlPressed",M.Color.FromArgb(light?(byte)49:(byte)67,tone,tone,tone),animate,180);
        InkBrush(win,"GlassLine",light?M.Color.FromArgb(36,0,0,0):M.Color.FromArgb(58,255,255,255),animate,180);
    }
    static M.Color Mix(M.Color a,M.Color b,double t){
        return M.Color.FromArgb((byte)Math.Round(a.A+(b.A-a.A)*t),(byte)Math.Round(a.R+(b.R-a.R)*t),
            (byte)Math.Round(a.G+(b.G-a.G)*t),(byte)Math.Round(a.B+(b.B-a.B)*t));
    }
    static M.Color At(M.GradientStopCollection stops,double p){
        for(int i=1;i<stops.Count;i++)if(p<=stops[i].Offset)
            return Mix(stops[i-1].Color,stops[i].Color,(p-stops[i-1].Offset)/(stops[i].Offset-stops[i-1].Offset));
        return stops[stops.Count-1].Color;
    }
    int rimShade=-1,panelKey=-1;bool? panelInk;
    void FinishSurface(double tone,double detail){
        int shade=(int)Math.Round(tone*100),key=shade*256+(int)Math.Round(detail*156);
        if(key!=panelKey){
            byte v=(byte)Math.Round(22+228*tone);
            var fill=new M.SolidColorBrush(M.Color.FromArgb((byte)(38+key%256),v,v,v));
            fill.Freeze();card.Resources["GlassPanel"]=fill;panelKey=key;
        }
        if(shade==rimShade)return;
        var rim=Get<GlassPath>("Rim");
        var dark=(M.LinearGradientBrush)card.FindResource("DarkBackdropRim");
        var bright=(M.LinearGradientBrush)card.FindResource("BrightBackdropRim");
        if(shade==0 || shade==100)rim.Stroke=shade==0?dark:bright;
        else{
            var br=new M.LinearGradientBrush{StartPoint=bright.StartPoint,EndPoint=bright.EndPoint};
            foreach(double x in new[]{0,.40,.53,.72,1})
                br.GradientStops.Add(new M.GradientStop(Mix(At(dark.GradientStops,x),At(bright.GradientStops,x),tone),x));
            br.Freeze();rim.Stroke=br;
        }
        rim.StrokeThickness=.64+.20*tone;rimShade=shade;
    }
    bool ApplyGlass(Bitmap bg,double scale){
        var field=LiveBackdrop.Read(new LiveBackdrop.Box{right=bg.Width,bottom=bg.Height},bg,lastTone??true);
        InstallLens(field,LiveBackdrop.Lens(field,scale));return field.light;
    }
    sealed class Feed{
        internal volatile bool stopped;internal bool queued;
        internal LiveBackdrop.Frame pending;
        internal readonly System.Collections.Generic.Stack<LiveBackdrop.Frame> free=new System.Collections.Generic.Stack<LiveBackdrop.Frame>(3);
        // UI thread only. Do not freeze: this texture is updated in place.
        internal M.Imaging.WriteableBitmap bitmap;internal M.ImageBrush brush;
        internal LiveBackdrop.Frame Rent(){lock(this){return free.Count==0?new LiveBackdrop.Frame():free.Pop();}}
    }
    Feed active;bool? lastTone;LiveBackdrop.Field previous;
    void InstallLens(LiveBackdrop.Field field,M.Brush image,bool live=false){
        Get<GlassPath>("Rim").Fill=image;
        double skin=27+5*field.tone+(84+7*field.tone)*field.detail,scatter=80+19*field.detail;
        double coverage=(skin+scatter*(1-skin/255))/255,baseLuma=22+228*field.tone;
        double visible=baseLuma*coverage+field.luma*(1-coverage);
        bool ink=visible>(lastTone==true?112:125);
        bool animate=live && previous!=null && SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;
        if(lastTone!=ink){SetInk(card,ink,animate);lastTone=ink;}
        FinishSurface(field.tone,field.detail);
        double overlay=(38+156*field.detail)/255;
        bool chartInk=visible*(1-overlay)+baseLuma*overlay>(panelInk==true?112:125);
        if(panelInk!=chartInk || previous==null){
            var chartText=InkBrush(card,"GlassChartInk",chartInk?M.Colors.Black:M.Colors.White,animate,130);
            foreach(string name in new[]{"ChartPanel","RainPanel"})
                System.Windows.Documents.TextElement.SetForeground(Get<Border>(name),chartText);
            InkBrush(card,"GlassPlot",chartInk?M.Colors.DarkSlateGray:M.Colors.LightCyan,animate,165);
            InkBrush(card,"GlassNow",chartInk?M.Colors.SaddleBrown:M.Colors.LightGoldenrodYellow,animate,165);panelInk=chartInk;
        }
        previous=field;
    }
    void WireBackdrop(){
        card.IsVisibleChanged+=(s,e)=>{
            if(!card.IsVisible){StopBackdrop();return;}
            var feed=new Feed();active=feed;bool light=lastTone??true;
            var hwnd=new WindowInteropHelper(card).Handle;
            double scale=HwndSource.FromHwnd(hwnd).CompositionTarget.TransformToDevice.M11;
            Task.Factory.StartNew(()=>SampleLoop(feed,hwnd,scale,light),CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
        };
    }
    void StopBackdrop(){
        var feed=active;active=null;previous=null;Get<GlassPath>("Rim").Fill=null;
        if(feed!=null){lock(feed){feed.stopped=true;feed.pending=null;feed.free.Clear();}
            feed.brush=null;feed.bitmap=null;}
    }
    void Publish(Feed feed,LiveBackdrop.Frame incoming){
        lock(feed){
            if(feed.stopped)return;
            if(feed.pending!=null)feed.free.Push(feed.pending);
            feed.pending=incoming;if(feed.queued)return;feed.queued=true;
        }
        card.Dispatcher.BeginInvoke(DispatcherPriority.Render,new Action(()=>PresentFrame(feed)));
    }
    void PresentFrame(Feed feed){
        LiveBackdrop.Frame frame;
        lock(feed){feed.queued=false;frame=feed.pending;feed.pending=null;}
        if(active!=feed || feed.stopped || !card.IsVisible)return;
        if(frame==null){NeutralLens();return;}
        try{
            var image=feed.bitmap;
            if(image==null||image.PixelWidth!=frame.w||image.PixelHeight!=frame.h||
                Math.Abs(image.DpiX-frame.dpiX)>.01||Math.Abs(image.DpiY-frame.dpiY)>.01){
                feed.bitmap=image=new M.Imaging.WriteableBitmap(frame.w,frame.h,frame.dpiX,frame.dpiY,M.PixelFormats.Bgra32,null);
                feed.brush=new M.ImageBrush(image){Stretch=M.Stretch.Fill};
            }
            image.WritePixels(new Int32Rect(0,0,frame.w,frame.h),frame.pixels,frame.w*4,0);
            InstallLens(frame.ink,feed.brush,true);
        }finally{lock(feed){if(!feed.stopped)feed.free.Push(frame);}}
    }
    void SampleLoop(Feed feed,IntPtr hwnd,double scale,bool light){
        var ctx=SetThreadDpiAwarenessContext(new IntPtr(-4));
        try{using(var surface=new LiveBackdrop.Surface()){
            var adapt=new LiveBackdrop.Adaptation();var elapsed=Stopwatch.StartNew();
            LiveBackdrop.Field last=null;LiveBackdrop.Plan plan=null;byte[] spare=null;int unchanged=0;bool failed=false;
            var clock=new Stopwatch();
            while(!feed.stopped){
                clock.Restart();
                try{
                    LiveBackdrop.Box rect;if(!LiveBackdrop.GetWindowRect(hwnd,out rect) || rect.right<=rect.left || rect.bottom<=rect.top)break;
                    var field=LiveBackdrop.Read(rect,null,light,last!=null && last.busy,last!=null,surface,scale,spare);
                    if(feed.stopped)break;
                    bool finishing=adapt.Moving;
                    adapt.Step(field,elapsed.Elapsed.TotalSeconds,SystemParameters.ClientAreaAnimation);
                    if(finishing || adapt.Moving || !LiveBackdrop.Same(last,field) || (plan!=null && plan.TintDue())){
                        if(plan==null || plan.sw!=field.w || plan.sh!=field.h)plan=new LiveBackdrop.Plan(field,scale);
                        var frame=feed.Rent();plan.Draw(field,frame);Publish(feed,frame);
                        spare=last==null?null:last.rgb;last=field;light=field.light;unchanged=0;
                    }else{spare=field.rgb;unchanged=Math.Min(60,unchanged+1);}
                    failed=false;
                }catch(System.ComponentModel.Win32Exception){
                    surface.Dispose();last=null;if(!failed)Publish(feed,null);failed=true;
                }
                int interval=failed?250:unchanged>=40?48:16;
                int rest=interval-(int)clock.ElapsedMilliseconds;
                if(!feed.stopped && rest>0)Thread.Sleep(rest);
            }
        }}finally{if(ctx!=IntPtr.Zero)SetThreadDpiAwarenessContext(ctx);}
    }
    void NeutralLens(){
        previous=null;Get<GlassPath>("Rim").Fill=new M.SolidColorBrush(lastTone==false?M.Color.FromArgb(101,22,22,22):M.Color.FromArgb(105,250,250,250));
        if(lastTone==null){SetInk(card,true);lastTone=true;}
        FinishSurface(lastTone==true?1:0,0);
    }
    [STAThread] public static int Main(string[] args) {
        // The framework compiler does not stamp a modern target framework.
        // Opt in before WPF caches its legacy (session-wide DPI) default.
        AppContext.SetSwitch("Switch.System.Windows.DoNotScaleForDpiChanges",false);
        if(args.Length==1 && args[0]=="--size-check"){
            try{CheckPrimarySize();return 0;}catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
        }
        ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
        if(args.Length==2 && (args[0]=="--bench" || args[0]=="--bench-check")){
            try{SetThreadDpiAwarenessContext(new IntPtr(-4));OpticsBench.Run(args[1],args[0]=="--bench-check");return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}
        }
        if(args.Length==1 && args[0]=="--live-check"){
            try{CheckLive();return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}
        }
        if(args.Length==1 && args[0]=="--motion-check"){
            try {CheckMotionWindow();return 0;}catch(Exception e){Console.Error.WriteLine(e.Message);return 1;}
        }
        if(args.Length==2 && args[0]=="--preview"){
            try{Preview(args[1]);return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}
        }
        if(args.Length==1 && args[0]=="--check") {
            try { LoadCard(); var f=Parse(http.GetStringAsync(ForecastUrl).GetAwaiter().GetResult());
                Console.WriteLine("Open-Meteo: "+f.current.time+" "+f.current.temperature_2m+" C; hourly slots: "+f.hourly.time.Length); return 0;
            } catch(Exception e) { Console.Error.WriteLine(e.GetBaseException().Message); return 1; }
        }
        bool first;
        using(var open=new EventWaitHandle(false,EventResetMode.AutoReset,OpenEvent,out first)) {
            if(!first) {open.Set(); return 0;}
            SetThreadDpiAwarenessContext(new IntPtr(-4));
            var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
            var weather=new GlassWeather();
            weather.Start();
            var wait=ThreadPool.RegisterWaitForSingleObject(open,(s,t)=>app.Dispatcher.BeginInvoke(new Action(weather.Show)),null,-1,false);
            try { app.Run(); } finally { wait.Unregister(null); weather.StopFrames(); weather.StopBackdrop(); weather.timer.Stop(); weather.tray.ContextMenuStrip.Dispose(); weather.tray.Dispose(); if(weather.menuFont!=null)weather.menuFont.Dispose(); if(weather.currentIcon!=null)weather.currentIcon.Dispose(); }
        }
        return 0;
    }
    void Start() {
        card=LoadCard();
        motion=new CardMotion(card);
        WireBackdrop();
        card.KeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Escape)SetOpen(false);};
        card.Closing+=(s,e)=>{if(!exiting){e.Cancel=true;card.Dispatcher.BeginInvoke(new Action(()=>SetOpen(false)));}};
        Get<Button>("CloseCard").Click+=(s,e)=>SetOpen(false);
        Get<Button>("SystemWeather").Click+=(s,e)=>{
            try {Process.Start("explorer.exe",@"shell:AppsFolder\Microsoft.BingWeather_8wekyb3d8bbwe!App");SetOpen(false);}
            catch {Get<TextBlock>("Stamp").Text="系统天气启动失败";} };
        Get<Button>("Refresh").Click+=async(s,e)=>await Fetch(true);
        tray=new Forms.NotifyIcon();
        BindTrayInput(tray,Show);
        tray.ContextMenuStrip=new Forms.ContextMenuStrip();
        using(var face=UiFace()){
            var original=tray.ContextMenuStrip.Font;
            menuFont=new Font(face,original.Size,original.Style,original.Unit);
            tray.ContextMenuStrip.Font=menuFont;
        }
        tray.ContextMenuStrip.Items.Add("查看天气",null,(s,e)=>Show());
        tray.ContextMenuStrip.Items.Add("立即刷新",null,async(s,e)=>await Fetch());
        tray.ContextMenuStrip.Items.Add("退出",null,(s,e)=>{exiting=true;Application.Current.Shutdown();});
        try {forecast=Parse(File.ReadAllText(cache));} catch {}
        Paint();
        tray.Visible=true;
        timer.Interval=TimeSpan.FromMinutes(IntervalMinutes);
        timer.Tick+=async(s,e)=>await Fetch();
        timer.Start();
        card.Dispatcher.BeginInvoke(new Action(async()=>await Fetch()));
    }
    bool exiting;
    void BindTrayInput(Forms.NotifyIcon icon,Action show){
        // NotifyIcon omits MouseClick on the second release of a double-click.
        // MouseUp is delivered exactly once on both releases. Leave right-click to the menu.
        icon.MouseUp+=(s,e)=>{if(e.Button==Forms.MouseButtons.Left){if(motion.Open)SetOpen(false);else show();}};
    }
    void StopFrames(){
        M.CompositionTarget.Rendering-=Frame;motionClock.Reset();
    }
    void SetOpen(bool open){
        if(motion.Open==open)return;
        if(!open){KeyboardCues(card,false);StopRefreshCue();}
        motion.Target(open);
        if(!SystemParameters.ClientAreaAnimation){
            StopFrames();motion.Finish();if(!open)card.Hide();return;
        }
        if(!motionClock.IsRunning){motionClock.Start();M.CompositionTarget.Rendering+=Frame;}
    }
    void Frame(object sender,EventArgs args){
        double dt=motionClock.Elapsed.TotalSeconds;motionClock.Restart();
        bool done=motion.Advance(dt);
        if(!done)return;
        StopFrames();if(!motion.Open)card.Hide();
    }
    void Show() {
        PresentOnPrimary(true);
    }
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(System.Drawing.Point pt,uint flags);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor,int type,out uint dx,out uint dy);
    sealed class PrimaryAnchor {
        internal Rectangle pixels;internal double scale;
        internal static PrimaryAnchor Read(Window win){
            var area=Forms.Screen.PrimaryScreen.WorkingArea;
            var monitor=MonitorFromPoint(new System.Drawing.Point(area.Left+area.Width/2,area.Top+area.Height/2),1);
            uint dx,dy;
            Marshal.ThrowExceptionForHR(GetDpiForMonitor(monitor,0,out dx,out dy));
            double s=dx/96.0;
            int w=(int)Math.Round(win.Width*s),h=(int)Math.Round(win.Height*dy/96.0);
            return new PrimaryAnchor{scale=s,pixels=new Rectangle(area.Right-w-(int)Math.Round(10*s),
                area.Bottom-h-(int)Math.Round(8*dy/96.0),w,h)};
        }
        internal void Apply(IntPtr hwnd){
            if(!SetWindowPos(hwnd,IntPtr.Zero,pixels.X,pixels.Y,pixels.Width,pixels.Height,0x0014))
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        }
    }
    void PresentOnPrimary(bool activate){
        var target=PrimaryAnchor.Read(card);
        card.WindowStartupLocation=WindowStartupLocation.Manual;
        var hwnd=new WindowInteropHelper(card).EnsureHandle();
        target.Apply(hwnd); // put the HWND on the target monitor before WPF presents it
        if(!card.IsVisible){
            NeutralLens();card.Show();target.Apply(hwnd);
        }
        SetOpen(true);
        if(activate)card.Activate();
    }
    [DllImport("user32.dll",SetLastError=true)] static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int w,int h,uint flags);
    static void CheckPrimarySize(){
        var w=new GlassWeather();w.card=LoadCard();w.card.ShowActivated=false;
        w.motion=new CardMotion(w.card);
        try{
            for(int pass=0;pass<2;pass++){
                var hwnd=new WindowInteropHelper(w.card).EnsureHandle();
                if(pass==1){
                    var other=Forms.Screen.AllScreens.FirstOrDefault(s=>!s.Primary);
                    if(other!=null){var a=other.WorkingArea;SetWindowPos(hwnd,IntPtr.Zero,a.Left+16,a.Top+16,0,0,0x15);Pump(100);}
                }
                w.PresentOnPrimary(false);Pump(650);
                var a1=PrimaryAnchor.Read(w.card);LiveBackdrop.Box r;
                if(!LiveBackdrop.GetWindowRect(hwnd,out r))throw new InvalidDataException("Cannot measure card");
                var box=Rectangle.FromLTRB(r.left,r.top,r.right,r.bottom);
                var root=w.Get<Grid>("Glass");var bubble=w.Get<Grid>("Bubble");
                var p=root.PointToScreen(new System.Windows.Point());
                var q=root.PointToScreen(new System.Windows.Point(100,100));
                Console.Error.WriteLine("pass {0}: HWND {1}, expected {2}; content {3}x{4} DIP; 100 DIP = {5}x{6} px",
                    pass,box,a1.pixels,root.ActualWidth,root.ActualHeight,q.X-p.X,q.Y-p.Y);
                if(box!=a1.pixels || Math.Abs(q.X-p.X-100*a1.scale)>1 || Math.Abs(q.Y-p.Y-100*a1.scale)>1 ||
                    Math.Abs(root.ActualWidth-w.card.Width)>1 || Math.Abs(root.ActualHeight-w.card.Height)>1 ||
                    Math.Abs(bubble.ActualWidth-w.card.Width)>1 || Math.Abs(bubble.ActualHeight-w.card.Height)>1)
                    throw new InvalidDataException("Incorrect physical or layout size on primary monitor");
                w.card.Hide();
            }
        }finally{w.StopFrames();w.card.Close();}
    }
    static void Pump(int ms){
        var frame=new DispatcherFrame();
        var delay=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(ms)};
        delay.Tick+=(s,e)=>{delay.Stop();frame.Continue=false;};delay.Start();Dispatcher.PushFrame(frame);
    }
    static void CheckLive(){
        SetThreadDpiAwarenessContext(new IntPtr(-4));
        var area=SystemParameters.WorkArea;
        var back=new Window{Width=108,Height=108,Left=area.Right-124,Top=area.Bottom-124,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,ShowInTaskbar=false,ShowActivated=false,Topmost=true,Background=M.Brushes.Black};
        var w=new GlassWeather();w.card=LoadCard();w.card.Width=96;w.card.Height=96;
        w.Get<Grid>("Bubble").Width=w.card.Width;w.Get<Grid>("Bubble").Height=w.card.Height;
        w.card.Left=back.Left+6;w.card.Top=back.Top+6;w.card.ShowActivated=false;
        w.Get<GlassPath>("Rim").Data=CardMotion.Outline(96,96,37);
        w.Get<Grid>("Body").Visibility=Visibility.Hidden;
        w.WireBackdrop();
        try{
            back.Show();Pump(150);w.card.Show();
            LiveBackdrop.Box r;LiveBackdrop.GetWindowRect(new WindowInteropHelper(w.card).Handle,out r);
            double sc=HwndSource.FromHwnd(new WindowInteropHelper(w.card).Handle).CompositionTarget.TransformToDevice.M11;
            Func<int,int,Color> pixel=(x,y)=>{
                using(var b=new Bitmap(1,1)){using(var g=Graphics.FromImage(b))g.CopyFromScreen(x,y,0,0,b.Size);return b.GetPixel(0,0);}
            };
            M.Imaging.WriteableBitmap firstTexture=null;
            foreach(var color in new[]{M.Colors.Black,M.Colors.White,M.Color.FromRgb(24,66,186)}){
                back.Background=new M.SolidColorBrush(color);Pump(620);
                if(w.lastTone!=(color==M.Colors.White) || w.previous==null)throw new Exception("Live field/ink failed for "+color);
                if(w.active.bitmap==null || (firstTexture!=null && w.active.bitmap!=firstTexture))
                    throw new Exception("Live texture was not reused");
                firstTexture=w.active.bitmap;
                var c=pixel((r.left+r.right)/2,(r.top+r.bottom)/2);
                if(color==M.Colors.White?c.R<205:color==M.Colors.Black?c.R>60:c.B<c.R+42)throw new Exception("No live transmission: "+c);
                foreach(var off in new[]{new System.Windows.Point(1,1),new System.Windows.Point(2,9),new System.Windows.Point(9,2),new System.Windows.Point(4,4)}){
                int dx=(int)Math.Round(off.X*sc),dy=(int)Math.Round(off.Y*sc);
                foreach(int x in new[]{r.left+dx,r.right-1-dx})foreach(int y in new[]{r.top+dy,r.bottom-1-dy}){
                    var outside=pixel(x,y);
                    if(Math.Abs(outside.R-color.R)+Math.Abs(outside.G-color.G)+Math.Abs(outside.B-color.B)>6)throw new Exception("Desktop corner leak: "+outside+" vs "+color);
                }}
            }
            // Change only the world OUTSIDE the window. There can be no red
            // behind the card itself; red inside the bevel proves displacement.
            var plate=new Grid{Background=M.Brushes.Red};plate.Children.Add(new Border{Margin=new Thickness(6),Background=M.Brushes.Black});
            back.Content=plate;Pump(550);
            int mid=(r.top+r.bottom)/2;var rim=pixel(r.left+(int)Math.Round(3*sc),mid);var centre=pixel((r.left+r.right)/2,mid);
            Console.Error.WriteLine("exterior red -> inside bevel "+rim+"; centre "+centre);
            int rimRed=rim.R-rim.G,coreRed=centre.R-centre.G;
            if(rimRed<55 || coreRed>25 || rimRed-coreRed<55)throw new Exception("Diffuse cast overwhelms spatial refraction");
            var oldFeed=w.active;
            w.card.Hide();if(w.active!=null || w.previous!=null || oldFeed.bitmap!=null || oldFeed.brush!=null ||
                !oldFeed.stopped || oldFeed.pending!=null || oldFeed.free.Count!=0)throw new Exception("Hidden sampler retained live buffers");
            w.card.Show();Pump(450);
            if(w.active==oldFeed || w.active.bitmap==null || w.active.bitmap==firstTexture)throw new Exception("Reopen reused retired session");
        }finally{w.StopBackdrop();w.card.Close();back.Close();}
    }
    static void CheckMotionWindow(){
        var w=new GlassWeather();w.card=LoadCard();
        w.motion=new CardMotion(w.card);
        w.card.WindowStartupLocation=WindowStartupLocation.Manual;w.card.Left=-32000;w.card.Top=-32000;
        w.card.Topmost=false;w.card.ShowActivated=false;
        var frame=new DispatcherFrame();var elapsed=Stopwatch.StartNew();int phase=0,oldClicks=0,releases=0;
        // Feed the local framework's actual NotifyIcon dispatch path, without input to Explorer.
        using(var icon=new Forms.NotifyIcon()){
        var type=typeof(Forms.NotifyIcon);
        var wnd=type.GetMethod("WndProc",BindingFlags.Instance|BindingFlags.NonPublic);
        int callback=(int)type.GetField("WM_TRAYMOUSEMESSAGE",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null);
        Action<int> message=code=>wnd.Invoke(icon,new object[]{Forms.Message.Create(IntPtr.Zero,callback,IntPtr.Zero,new IntPtr(code))});
        Action<bool> click=dbl=>{message(dbl?0x203:0x201);message(0x202);};
        icon.MouseClick+=(s,e)=>{if(e.Button==Forms.MouseButtons.Left)oldClicks++;};
        icon.MouseUp+=(s,e)=>{if(e.Button==Forms.MouseButtons.Left)releases++;};
        w.BindTrayInput(icon,()=>{if(!w.card.IsVisible)w.card.Show();w.SetOpen(true);});
        var poll=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(8)};
        poll.Tick+=(s,e)=>{
            if(elapsed.Elapsed.TotalSeconds>4){frame.Continue=false;return;}
            if(phase==0 && w.motion.Position>0){
                bool midway=w.motion.Position<1;
                click(true);phase=(!w.motion.Open && oldClicks==1 && releases==2 &&
                    (midway || !SystemParameters.ClientAreaAnimation))?1:-1;
            }
            else if(phase==1 && (w.motion.Velocity<0 || !w.card.IsVisible)){
                click(false);phase=w.motion.Open?2:-1;
            }else if(phase==2 && w.motion.Position==1 && !w.motionClock.IsRunning){click(true);phase++;}
            else if(phase==3 && !w.card.IsVisible && !w.motionClock.IsRunning){phase++;frame.Continue=false;}
        };
        try{click(false);poll.Start();Dispatcher.PushFrame(frame);}
        finally{poll.Stop();w.StopFrames();w.card.Close();}
        if(phase!=4 || releases!=4 || oldClicks!=2)throw new InvalidDataException("Tray input failed at phase "+phase);
        }
    }
    static void Preview(string folder) {
        LiveBackdrop.CheckAdaptation();
        // QA fixtures only. The normal entry point always uses the forecast service.
        var w=new GlassWeather();w.card=LoadCard();
        var probe=new CardMotion(w.card);
        var shell=w.Get<Grid>("Bubble");
        foreach(bool opening in new[]{true,false}){
            probe.Target(opening);double x=shell.Width,y=shell.Height;
            for(int i=0;i<150;i++){probe.Advance(1.0/240);
                if(opening?(shell.Width<x || shell.Height<y):(shell.Width>x || shell.Height>y))
                    throw new InvalidDataException("Shell recoil");
                x=shell.Width;y=shell.Height;
            }
        }
        probe.Target(true);probe.Advance(.082);
        var ink=(M.RectangleGeometry)w.Get<Canvas>("GraphInk").Clip;
        double firstWidth=ink.Rect.Width;
        if(firstWidth<=0||firstWidth>=266||w.Get<TextBlock>("Temp").Opacity<=0||w.Get<DockPanel>("Actions").Opacity!=0)
            throw new InvalidDataException("Content reveal order incorrect");
        double mid=probe.Position,speed=probe.Velocity;
        probe.Target(false);
        if(mid<=0||mid>=1||probe.Position!=mid||probe.Velocity!=speed)throw new InvalidDataException("Motion discontinuity");
        probe.Advance(.095);
        if(ink.Rect.Width>=firstWidth)throw new InvalidDataException("Curve reveal failed to reverse");
        if(probe.Velocity>=0||probe.Position<=0)throw new InvalidDataException("Motion failed to reverse");
        probe.Target(true);
        for(int i=0;i<90;i++)probe.Advance(1.0/120);
        if(probe.Position!=1||probe.Velocity!=0)throw new InvalidDataException("Open did not settle");
        probe.Target(false);probe.Advance(.5);
        if(probe.Position!=0||w.Get<Grid>("Glass").Opacity!=0)throw new InvalidDataException("Close did not settle");
        probe.Target(true);probe.Finish();
        if(ink.Rect.Width!=266||w.Get<DockPanel>("Actions").Opacity!=1 ||
           ((M.TranslateTransform)w.Get<TextBlock>("Temp").RenderTransform).Y!=0)throw new InvalidDataException("Incomplete layer finish");
        using(w.tray=new Forms.NotifyIcon()){
            w.forecast=new Forecast {current=new Current{temperature_2m=26,apparent_temperature=27,weather_code=2,time="2026-12-04T11:45"},
                hourly=new Hourly{time=new[]{"2026-12-04T11:00","2026-12-04T12:00","2026-12-04T13:00","2026-12-04T14:00","2026-12-04T15:00"},precipitation_probability=new int?[]{5,10,15,10,5}}};
            w.Paint();
            if(w.Get<TextBlock>("Stamp").Text!="更新于 12-04 11:45")throw new InvalidDataException("Unexpected forecast timestamp");
            if(w.Get<TextBlock>("DailyRange").Text!="")throw new InvalidDataException("Unexpected legacy daily range");
            var start=new DateTime(2026,12,4);
            var indices=Enumerable.Range(0,48);
            w.forecast.hourly=new Hourly {
                time=indices.Select(i=>start.AddHours(i).ToString("yyyy-MM-dd'T'HH:mm",CultureInfo.InvariantCulture)).ToArray(),
                temperature_2m=indices.Select(i=>(double?)(i>=24?12:23+3*Math.Cos((i-14)*Math.PI/12))).ToArray(),
                precipitation_probability=indices.Select(i=>(int?)(i%5*5)).ToArray()};
            w.forecast.daily=new Daily{time=new[]{"2026-12-04","2026-12-05"},temperature_2m_min=new double?[]{20,12},temperature_2m_max=new double?[]{26,12}};
            w.forecast.current.time="2026-12-04T23:45";
            w.Paint();
            var rain=w.Get<System.Windows.Controls.Primitives.UniformGrid>("Hours");
            if(rain.Children.Count!=5 || ((TextBlock)((StackPanel)rain.Children[1]).Children[0]).Text!="00:00")
                throw new InvalidDataException("Missing next-day rain");
            w.forecast.current.time="2026-12-04T11:45";w.Paint();
            if(w.Get<TextBlock>("DailyRange").Text!="最高 26°C   最低 20°C" ||
                w.Get<Canvas>("GraphInk").Children.OfType<System.Windows.Shapes.Polyline>().Single().Points.Count!=24)
                throw new InvalidDataException("Incomplete daily chart");
            int width=(int)w.card.Width,height=(int)w.card.Height;
            // Inspect the actual rounded WPF outline independently of the desktop
            // colour. Opaque test ink makes partially covered edge pixels measurable.
            var rimProbe=w.Get<GlassPath>("Rim");var initialFill=rimProbe.Fill;
            rimProbe.Fill=M.Brushes.White;rimProbe.Stroke=M.Brushes.White;
            foreach(double dpiScale in new[]{1.0,1.25,1.5,2.0}){
                var root=(UIElement)w.card.Content;root.Measure(new System.Windows.Size(width,height));
                root.Arrange(new Rect(0,0,width,height));root.UpdateLayout();
                var bench=new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(width*dpiScale),(int)Math.Ceiling(height*dpiScale),96*dpiScale,96*dpiScale,M.PixelFormats.Pbgra32);
                bench.Render(root);int side=(int)Math.Floor(28*dpiScale);
                var buf=new byte[side*side*4];bench.CopyPixels(new Int32Rect(0,0,side,side),buf,side*4,0);
                int partial=0;for(int i=3;i<buf.Length;i+=4)if(buf[i]>4 && buf[i]<251)partial++;
                if(buf[3]!=0 || partial<side/2)throw new Exception("Aliased outline at "+dpiScale);
                Console.Error.WriteLine("Corner "+dpiScale+"x: "+partial+" intermediate pixels");
            }
            rimProbe.Fill=initialFill;
            foreach(string scene in new[]{"light","dark","document","dark-document","white"}){
                bool dark=scene=="dark" || scene=="dark-document";
                bool textured=scene=="document" || scene=="dark-document";
                using(var bg=new Bitmap(width,height,System.Drawing.Imaging.PixelFormat.Format32bppArgb)){
                    using(var g=Graphics.FromImage(bg)){
                        g.Clear(dark?Color.FromArgb(28,33,53):Color.FromArgb(237,232,222));
                        using(var b=new LinearGradientBrush(new Rectangle(0,0,width,height),dark?Color.Indigo:Color.LightBlue,dark?Color.SlateBlue:Color.SandyBrown,45))
                            g.FillEllipse(b,-85,20,395,390);
                        if(scene=="white")g.Clear(Color.White);
                        if(textured){
                            g.Clear(dark?Color.FromArgb(27,30,36):Color.White);
                            using(var font=new Font("Segoe UI",10))
                                for(int y=0;y<height;y+=18)g.DrawString("Project notes   /   Review meeting   /   09:45",font,dark?Brushes.White:Brushes.Black,3,y);
                        }
                    }
                    if(w.ApplyGlass(bg,1)==dark)throw new InvalidDataException("Unexpected backdrop contrast");
                    if(scene=="light"){
                        probe.Target(false);probe.Finish();probe.Target(true);probe.Advance(.37);
                        if(probe.Position<=.98||probe.Position>=1)throw new InvalidDataException("Missing pre-settle frame");
                        var before=Material.Render((UIElement)w.card.Content,width,height);
                        byte[] a=new byte[width*height*4],b=new byte[a.Length];before.CopyPixels(a,width*4,0);
                        probe.Finish();
                        Material.Render((UIElement)w.card.Content,width,height).CopyPixels(b,width*4,0);
                        if(!a.SequenceEqual(b))throw new InvalidDataException("Final card frame changed pixels");
                        var textDrawing=M.VisualTreeHelper.GetDrawing(w.Get<TextBlock>("Temp"));
                        if(w.card.FontFamily.BaseUri!=null && (textDrawing==null ||
                            !UsesMiSans(textDrawing)))throw new InvalidDataException("Temperature did not render with MiSans");
                    }
                    var pixels=Material.Render((UIElement)w.card.Content,width,height);
                    var close=w.Get<Button>("CloseCard");
                    var face=(Border)close.Template.FindName("Surface",close);
                    var centre=face.TranslatePoint(new System.Windows.Point(face.ActualWidth/2,face.ActualHeight/2),w.Get<Grid>("Glass"));
                    if(face.ActualWidth!=24 || face.ActualHeight!=24 || face.CornerRadius.TopRight!=12 ||
                        close.ActualWidth<36 || close.ActualHeight<36 || Math.Abs(width-centre.X-28)>.1 || Math.Abs(centre.Y-28)>.1)
                        throw new InvalidDataException("Close button not concentric or hit area too small");
                    var group=w.Get<StackPanel>("UpdateGroup");var actions=w.Get<DockPanel>("Actions");
                    if(group.ActualWidth+actions.ActualWidth>width-48+.1 ||
                        w.Get<TextBlock>("Stamp").ActualWidth+w.Get<Button>("Refresh").ActualWidth>group.ActualWidth+.1)
                        throw new InvalidDataException("Footer actions overlap");
                    foreach(string name in new[]{"ChartPanel","RainPanel"}){
                        var panel=w.Get<Border>(name);
                        double inset=panel.TranslatePoint(new System.Windows.Point(),w.Get<Grid>("Glass")).X;
                        if(Math.Abs(inset+panel.CornerRadius.TopLeft-28)>.1)
                            throw new InvalidDataException("Panel inset/radius mismatch: "+name);
                    }
                    byte[] sample=new byte[4];
                    pixels.CopyPixels(new Int32Rect(0,0,1,1),sample,4,0);
                    if(sample[3]!=0)throw new Exception("Opaque outer corner");
                    // Both text areas should see exactly the same shell as the bare
                    // right gutter. Probe empty pixels beside the glyphs, not text.
                    int reference=-1;
                    foreach(var point in new[]{new System.Drawing.Point(width-15,140),new System.Drawing.Point(39,138),
                                               new System.Drawing.Point(160,145),new System.Drawing.Point(65,height-19),
                                               new System.Drawing.Point(175,height-24)}){
                        pixels.CopyPixels(new Int32Rect(point.X,point.Y,1,1),sample,4,0);
                        int alpha=sample[3];
                        if(reference<0)reference=alpha;
                        if(Math.Abs(reference-alpha)>2)throw new InvalidDataException("Extra backing under text: "+scene+" "+point+" alpha="+alpha+" baseline="+reference);
                    }
                    if(textured && !w.previous.busy)throw new InvalidDataException("Fixture did not trigger local contrast: "+scene);
                    if(reference<(w.previous.busy?158:85)||reference>(w.previous.busy?182:147))
                        throw new InvalidDataException("Unexpected shell density: "+scene+" "+reference);
                    Console.Error.WriteLine(scene+": header, footer and gutter share shell alpha "+reference);
                    using(var ms=new MemoryStream()){
                        Material.Encode(pixels,ms);ms.Position=0;
                        using(var overlay=new Bitmap(ms))using(var g=Graphics.FromImage(bg))g.DrawImageUnscaled(overlay,0,0);
                    }
                    bg.Save(Path.Combine(folder,scene+".png"),System.Drawing.Imaging.ImageFormat.Png);
                    if(scene=="white"){
                        foreach(var edge in new[]{bg.GetPixel(width/2,0),bg.GetPixel(0,height/2),
                                                  bg.GetPixel(width/2,height-1),bg.GetPixel(width-1,height/2)})
                            if(edge.R>226 || edge.R<165)throw new InvalidDataException("White backdrop edge contrast: "+edge.R);
                        if(bg.GetPixel(4,height/2).R<248)throw new InvalidDataException("Outline spills into glass");
                    }
                }
            }
            w.CheckInkCrossing();
            w.CheckControlFeedback();
            w.currentIcon.Dispose();
        }
    }
    void CheckInkCrossing(){
        Func<byte> read=()=>((M.SolidColorBrush)Get<TextBlock>("Temp").Foreground).Color.R;
        foreach(bool toDark in new[]{true,false}){
            SetInk(card,!toDark);
            int start=read(),previousSample=start,mid=-1,largest=0;
            SetInk(card,toDark,true);
            if(Math.Abs(read()-start)>2)throw new InvalidDataException("First ink frame jumped");
            for(int i=0;i<7;i++){
                Pump(12);int current=read();largest=Math.Max(largest,Math.Abs(current-previousSample));previousSample=current;
                if(current>15 && current<240){mid=current;break;}
            }
            if(mid<0)throw new InvalidDataException("No rendered intermediate text colour");
            SetInk(card,!toDark,true);
            if(Math.Abs(read()-mid)>2)throw new InvalidDataException("Ink restarted from an endpoint");
            Pump(220);
            if(read()!=start)throw new InvalidDataException("Reversed ink failed to settle");
            Console.Error.WriteLine("Foreground crossing "+start+" -> "+mid+" -> "+read()+"; largest observed step before reversal "+largest);
        }
        SetInk(card,true,false);
        if(read()!=0 || !((M.SolidColorBrush)card.Foreground).IsFrozen)throw new InvalidDataException("Static accessibility palette was animated");
    }
    void CheckControlFeedback(){
        var close=Get<Button>("CloseCard");
        var surface=(Border)close.Template.FindName("Surface",close);
        FocusManager.SetFocusedElement(card,close);
        Action flush=()=>card.Dispatcher.Invoke(DispatcherPriority.DataBind,new Action(()=>{}));
        flush();
        if(!close.IsFocused || ((M.SolidColorBrush)surface.BorderBrush).Color.A!=0)throw new InvalidDataException("Unexpected pointer focus ring");
        KeyboardCues(card,true);flush();
        if(((M.SolidColorBrush)surface.BorderBrush).Color.A!=255)throw new InvalidDataException("Missing keyboard focus ring");
        motion=new CardMotion(card);motion.Target(true);SetOpen(false);StopFrames();flush();
        if(((M.SolidColorBrush)surface.BorderBrush).Color.A!=0)throw new InvalidDataException("Focus ring survived dismissal");
        var spin=(M.RotateTransform)Get<Grid>("RefreshGlyph").RenderTransform;
        PlayRefreshCue(false);
        if(cueActive || spin.HasAnimatedProperties)throw new InvalidDataException("Reduced motion ignored");
        PlayRefreshCue(true);int issued=cueSerial;PlayRefreshCue(true);
        if(!cueActive || cueSerial!=issued)throw new InvalidDataException("Refresh cues stacked");
        var frame=new DispatcherFrame();
        var deadline=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(820)};
        deadline.Tick+=(s,e)=>{deadline.Stop();frame.Continue=false;};deadline.Start();Dispatcher.PushFrame(frame);
        if(cueActive || spin.Angle!=0 || spin.HasAnimatedProperties)throw new InvalidDataException("Refresh did not settle");
        PlayRefreshCue(true);StopRefreshCue();
        if(cueActive || spin.Angle!=0)throw new InvalidDataException("Refresh did not cancel");
    }
    static bool UsesMiSans(M.Drawing drawing){
        var glyph=drawing as M.GlyphRunDrawing;
        if(glyph!=null)return glyph.GlyphRun.GlyphTypeface.FamilyNames.Values.Any(n=>n=="MiSans");
        var group=drawing as M.DrawingGroup;
        return group!=null && group.Children.Any(UsesMiSans);
    }
    bool cueActive;
    int cueSerial;
    void StopRefreshCue(){
        cueSerial++;cueActive=false;
        var spin=(M.RotateTransform)Get<Grid>("RefreshGlyph").RenderTransform;
        spin.BeginAnimation(M.RotateTransform.AngleProperty,null);
    }
    void PlayRefreshCue(bool animate){
        if(!animate || cueActive)return;
        var spin=(M.RotateTransform)Get<Grid>("RefreshGlyph").RenderTransform;
        int serial=++cueSerial;cueActive=true;
        var turn=new DoubleAnimation(0,360,TimeSpan.FromMilliseconds(560)){
            EasingFunction=new SineEase{EasingMode=EasingMode.EaseInOut},FillBehavior=FillBehavior.Stop};
        turn.Completed+=(s,e)=>{if(serial==cueSerial)StopRefreshCue();};
        spin.BeginAnimation(M.RotateTransform.AngleProperty,turn);
    }
    async Task Fetch(bool manual=false) {
        if(manual && card.IsVisible)PlayRefreshCue(SystemParameters.ClientAreaAnimation);
        if(fetching)return; fetching=true;
        var tip=(ToolTip)Get<Button>("Refresh").ToolTip;
        tip.Content="正在刷新天气…";
        try {
            string json=await http.GetStringAsync(ForecastUrl); forecast=Parse(json);
            failed=false;
            try {Directory.CreateDirectory(Path.GetDirectoryName(cache));File.WriteAllText(cache,json);} catch(IOException){} catch(UnauthorizedAccessException){}
        } catch(Exception){failed=true;}
        finally {fetching=false;tip.Content=failed?"刷新未成功，点击重试":"刷新天气";Paint();}
    }
    static string Description(int? c) {
        if(!c.HasValue)return "天气"; int n=c.Value;
        if(n==0)return "晴"; if(n==1)return "大部晴朗";if(n==2)return "局部多云";if(n==3)return "阴";
        if(n==45||n==48)return "雾";if(n>=51&&n<=57)return "毛毛雨";if(n>=61&&n<=67)return "雨";
        if(n>=71&&n<=77)return "雪";if(n>=80&&n<=82)return "阵雨";if(n==85||n==86)return "阵雪";if(n>=95)return "雷暴";return "天气";
    }
    void Paint() {
        string temp=forecast==null?"—":forecast.current.temperature_2m.Value.ToString("0");
        string desc=forecast==null?"等待数据":Description(forecast.current.weather_code);
        Get<TextBlock>("Temp").Text=temp+"°";Get<TextBlock>("Condition").Text=desc;
        Get<TextBlock>("Feels").Text=forecast!=null&&forecast.current.apparent_temperature.HasValue?"体感 "+forecast.current.apparent_temperature.Value.ToString("0")+"°":"";
        var hours=Get<System.Windows.Controls.Primitives.UniformGrid>("Hours");
        hours.Children.Clear();
        DateTime now=DateTime.UtcNow.AddHours(8);
        DateTime slot=forecast==null?now:DateTime.Parse(forecast.current.time,CultureInfo.InvariantCulture);
        DrawTrend(slot,now.Date);
        if(forecast!=null)for(int i=0;i<forecast.hourly.time.Length && hours.Children.Count<5;i++) {
            if(DateTime.Parse(forecast.hourly.time[i],CultureInfo.InvariantCulture)<slot.Date.AddHours(slot.Hour))continue;
            var column=new StackPanel();
            column.Children.Add(new TextBlock {Text=DateTime.Parse(forecast.hourly.time[i]).ToString("HH:mm"),FontSize=11});
            column.Children.Add(new TextBlock {Text=forecast.hourly.precipitation_probability[i].HasValue?forecast.hourly.precipitation_probability[i]+"%":"—",FontSize=16});
            hours.Children.Add(column);
        }
        string stamp=forecast==null?"":"更新于 "+DateTime.Parse(forecast.current.time,CultureInfo.InvariantCulture).ToString("MM-dd HH:mm",CultureInfo.InvariantCulture);
        bool stale=forecast!=null && DateTime.UtcNow.AddHours(8)-DateTime.Parse(forecast.current.time)>TimeSpan.FromMinutes(45);
        Get<TextBlock>("Stamp").Text=forecast!=null?stamp:(failed?"暂未取得天气数据":"正在获取天气数据…");
        tray.Text="思明 · "+temp+"°C "+desc+(failed||stale?" · 待更新":"")+"  "+stamp;
        var symbol=Material.Icon(forecast==null?null:forecast.current.weather_code);
        Get<ContentControl>("Symbol").Content=Material.Symbol(symbol);
        if(displayedTemperature==temp)return;
        using(var bmp=TemperatureIcon(temp)){
            IntPtr handle=bmp.GetHicon();Icon next;try{next=(Icon)Icon.FromHandle(handle).Clone();}finally{DestroyIcon(handle);}
            tray.Icon=next;if(currentIcon!=null)currentIcon.Dispose();currentIcon=next;
            displayedTemperature=temp;
        }
    }
    void DrawTrend(DateTime slot,DateTime today) {
        var plot=Get<Canvas>("Trend");
        var ink=Get<Canvas>("GraphInk");plot.Children.Clear();ink.Children.Clear();
        Get<TextBlock>("ChartTitle").Text=(slot.Date==today?"今日":slot.ToString("MM/dd"))+"气温预报";
        var range=Get<TextBlock>("DailyRange");
        range.Text="";
        string date=slot.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
        Daily daily=forecast==null?null:forecast.daily;
        int d=daily==null||daily.time==null?-1:Array.IndexOf(daily.time,date);
        if(d>=0 && daily.temperature_2m_min!=null && d<daily.temperature_2m_min.Length &&
                daily.temperature_2m_max!=null && d<daily.temperature_2m_max.Length &&
                daily.temperature_2m_min[d].HasValue && daily.temperature_2m_max[d].HasValue)
            range.Text=String.Format("最高 {0:0.#}°C   最低 {1:0.#}°C",daily.temperature_2m_max[d],daily.temperature_2m_min[d]);
        var values=new double?[24];
        var hourly=forecast==null?null:forecast.hourly;
        if(hourly!=null && hourly.temperature_2m!=null)
            for(int i=0;i<Math.Min(hourly.time.Length,hourly.temperature_2m.Length);i++){
                DateTime time=DateTime.Parse(hourly.time[i],CultureInfo.InvariantCulture);
                if(time.Date==slot.Date)values[time.Hour]=hourly.temperature_2m[i];
            }
        if(!values.Any(v=>v.HasValue)){Place(plot,new TextBlock{Text="逐小时气温待更新",FontSize=12},0,25);return;}
        double low=Math.Floor(values.Min().Value),high=Math.Max(low+1,Math.Ceiling(values.Max().Value));
        for(int tick=0;tick<=1;tick++){
            double y=7+tick*46;
            Place(plot,new TextBlock{Text=(tick==0?high:low).ToString("0")+"°",FontSize=10},0,y-6);
            var gridLine=new System.Windows.Shapes.Line {X1=25,X2=258,Y1=y,Y2=y,Opacity=.22};
            gridLine.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty,"GlassChartInk");plot.Children.Add(gridLine);
        }
        System.Windows.Shapes.Polyline line=null;
        for(int hour=0;hour<24;hour++){
            double x=26+hour*10;
            if(hour%6==0||hour==23)Place(plot,new TextBlock{Text=hour.ToString("00")+"时",FontSize=10},x-11,61);
            if(!values[hour].HasValue){line=null;continue;}
            if(line==null){line=new System.Windows.Shapes.Polyline {StrokeThickness=2,StrokeLineJoin=M.PenLineJoin.Round};line.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty,"GlassPlot");ink.Children.Add(line);}
            double y=7+46*(high-values[hour].Value)/(high-low);
            line.Points.Add(new System.Windows.Point(x,y));
            bool active=hour==slot.Hour;
            double size=active?8:5;
            var point=new System.Windows.Shapes.Ellipse{Width=size,Height=size,Fill=active?M.Brushes.LightGoldenrodYellow:M.Brushes.LightCyan,
                ToolTip=new ToolTip{FontFamily=card.FontFamily,Content=String.Format("{0:00}:00  {1:0.#}°C",hour,values[hour])}};
            Place(ink,point,x-size/2,y-size/2);
            point.SetResourceReference(System.Windows.Shapes.Shape.FillProperty,active?"GlassNow":"GlassPlot");
        }
    }
    static void Place(Canvas plot,UIElement element,double x,double y){
        Canvas.SetLeft(element,x);Canvas.SetTop(element,y);plot.Children.Add(element);
    }
    static Bitmap TemperatureIcon(string value) {
        var image=new Bitmap(48,48);
        using(var g=Graphics.FromImage(image))
        using(var digits=new GraphicsPath())
        using(var face=UiFace())
        using(var outline=new Pen(Color.FromArgb(245,32,38,45),4f){LineJoin=LineJoin.Round}) {
            digits.AddString(value,face,(int)System.Drawing.FontStyle.Bold,40,PointF.Empty,StringFormat.GenericTypographic);
            var bounds=digits.GetBounds();
            float zoom=Math.Min(43/bounds.Width,26/bounds.Height);
            using(var transform=new Matrix(zoom,0,0,zoom,24-(bounds.X+bounds.Width/2)*zoom,14-(bounds.Y+bounds.Height/2)*zoom))
                digits.Transform(transform);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.DrawPath(outline,digits);
            g.FillPath(Brushes.White,digits);
            // One cell maps to one pixel in a 16 px notification icon.
            // Keep the unit on a separate baseline so two-digit values stay legible.
            string[] unit={"111001111","101001000","111001000","000001000","000001111"};
            g.SmoothingMode=SmoothingMode.None;
            using(var shadow=new SolidBrush(Color.FromArgb(235,32,38,45))){
                for(int pass=0;pass<2;pass++)
                    for(int y=0;y<unit.Length;y++)
                        for(int x=0;x<unit[y].Length;x++)
                            if(unit[y][x]=='1'){
                                int pad=pass==0?2:0;
                                g.FillRectangle(pass==0?(Brush)shadow:Brushes.White,9+3*x-pad,30+3*y-pad,3+2*pad,3+2*pad);
                            }
            }
        }
        return image;
    }
}
