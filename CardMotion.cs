using System;
using System.Windows;
using System.Windows.Media;

// Position solver adapted from the critical-damping branch of Popmotion's
// spring generator. See Motion-LICENSE.txt. Velocity is in progress/second.
// Keep velocity when retargeting; never restart from a fixed keyframe.
internal sealed class CardMotion {
    readonly UIElement surface;
    readonly FrameworkElement bubble,body;
    readonly System.Windows.Shapes.Path rim;
    static readonly double[] quarter=MakeQuarter();
    static double[] MakeQuarter(){
        var q=new double[33];
        for(int i=0;i<q.Length;i++)q[i]=Math.Pow(Math.Sin(Math.PI*i/64),2.0/3);
        return q;
    }
    // A cubic superellipse approaches the straight sides with zero curvature.
    // The fill and the subpixel stroke are painted by this one antialiased path.
    internal static StreamGeometry Outline(double width,double height,double reach){
        const double inset=.5;
        double l=inset,t=inset,r=width-inset,b=height-inset;
        double v=Math.Min(reach,Math.Min(r-l,b-t)*.5);
        var g=new StreamGeometry();using(var c=g.Open()){
            c.BeginFigure(new Point(l+v,t),true,true);
            for(int side=0;side<4;side++)for(int i=0;i<=32;i++){
                double x=quarter[i]*v,y=quarter[32-i]*v;
                Point p=side==0?new Point(r-v+x,t+v-y):side==1?new Point(r-v+y,b-v+x):side==2?new Point(l+v-x,b-v+y):new Point(l+v-y,t+v-x);
                c.LineTo(p,true,true);
            }
        }g.Freeze();return g;
    }
    readonly double width,height;
    readonly RectangleGeometry inkClip=new RectangleGeometry();
    readonly Layer[] layers;
    readonly ScaleTransform iconScale=new ScaleTransform();
    sealed class Layer {
        readonly UIElement item;
        readonly TranslateTransform lift=new TranslateTransform();
        readonly double start,end,dy;
        internal Layer(Window card,string name,double start,double end,double dy){
            item=(UIElement)card.FindName(name);item.RenderTransform=lift;
            this.start=start;this.end=end;this.dy=dy;
        }
        internal void Apply(double p){
            double q=Phase(p,start,end);
            item.Opacity=q;lift.Y=(1-q)*dy;
        }
    }
    static double Phase(double p,double a,double b){
        double t=Math.Min(1,Math.Max(0,(p-a)/(b-a)));return t*t*(3-2*t);
    }
    readonly UIElement icon;
    internal double Position { get; private set; }
    internal double Velocity { get; private set; }
    internal bool Open { get; private set; }
    internal CardMotion(Window card){
        surface=(UIElement)card.FindName("Glass");
        width=card.Width;height=card.Height;
        bubble=(FrameworkElement)card.FindName("Bubble");body=(FrameworkElement)card.FindName("Body");
        rim=(System.Windows.Shapes.Path)card.FindName("Rim");
        icon=(UIElement)card.FindName("Symbol");icon.RenderTransformOrigin=new Point(.5,.6);
        icon.RenderTransform=iconScale;
        ((UIElement)card.FindName("GraphInk")).Clip=inkClip;
        layers=new[]{
            new Layer(card,"Temp",0,.64,9),new Layer(card,"Condition",.07,.72,6),
            new Layer(card,"Feels",.12,.76,5),new Layer(card,"ChartTitle",.17,.78,4),
            new Layer(card,"DailyRange",.20,.80,4),new Layer(card,"RainPanel",.45,.95,6),
            new Layer(card,"UpdateGroup",.55,.97,3),new Layer(card,"Actions",.64,1,5)};
        Paint();
    }
    internal void Target(bool open){Open=open;}
    internal void Finish(){Position=Open?1:0;Velocity=0;Paint();}
    internal bool Advance(double seconds){
        double target=Open?1:0,rate=Open?17.5:24,delta=Position-target;
        double b=Velocity+rate*delta,decay=Math.Exp(-rate*seconds);
        Position=target+(delta+b*seconds)*decay;
        Velocity=(Velocity-rate*b*seconds)*decay;
        if(Math.Abs(Position-target)<.002 && Math.Abs(Velocity)<.06){Finish();return true;}
        Paint();return false;
    }
    void Paint(){
        double p=Math.Min(1,Math.Max(0,Position));
        // The spring already eases. A second aggressive ease or recoil on top
        // makes the silhouette pop. Glide monotonically into the final geometry.
        double u=Math.Min(1,p/.985);
        double sh=1-(1-u)*(1-.14*u),sw=1-(1-u)*(1-.22*u);
        double w=112+(width-112)*sw,h=64+(height-64)*sh;
        bubble.Width=w;bubble.Height=h;
        var outline=Outline(w,h,32+5*sh);rim.Data=outline;
        if(u==1)body.Clip=null;
        else{var clip=outline.Clone();clip.Transform=new TranslateTransform(width-w,height-h);body.Clip=clip;}
        surface.Opacity=Phase(p,0,.50);body.Opacity=Phase(p,.12,.65);
        // All text reaches its final unscaled pixel grid before the last spring tick.
        foreach(var layer in layers)layer.Apply(Math.Min(1,p/.955));
        double symbol=Phase(p,.04,.81);
        iconScale.ScaleX=iconScale.ScaleY=.84+.16*symbol;icon.Opacity=symbol;
        // Clip only the series and its dots, never the grid or time labels.
        inkClip.Rect=new Rect(0,0,266*Phase(p,.32,.98),80);
    }
}
