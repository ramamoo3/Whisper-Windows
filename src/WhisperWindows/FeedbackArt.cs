using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static System.MathF;
using V = System.Numerics.Vector3;

namespace WhisperWindows;

internal enum FeedbackTheme { Default, SnowGlobe, Aurora, Cyberpunk, Psychedelic, PointCloud, TheOG }

public sealed partial class VoiceRibbon
{
    private FeedbackTheme _preset;
    internal FeedbackTheme Preset
    {
        get=>_preset;
        set
        {
            if(value==_preset) return;
            _preset=value;
            if(value is FeedbackTheme.Default or FeedbackTheme.TheOG) _field=null;
            _original=null;
            InvalidateVisual();
        }
    }
    private double _energy;
    private LightField? _field;

    private RotateTransform? _spinTransform;

    private void DrawTheme(DrawingContext dc)
    {
        if(ActualHeight<1 || ActualWidth<1) return;
        bool wide=Preset==FeedbackTheme.Aurora && _phase==RibbonPhase.Listening;
        double side=Math.Min(ActualHeight,ActualWidth/(wide?1.55:1));
        int n=side>80?144:side>44?88:64;
        if(_field==null || _field.Size!=n) _field=new LightField(n);
        var time=_motion ? (float)(_seconds%3600) : .82f;
        float strength=(float)_energy;
        // Keep the rings round. Only the horizontal Aurora ribbon expands on wide screens.
        double width=wide ? Math.Min(ActualWidth,side*4.5) : side*_field.Bitmap.PixelWidth/n;
        var target=new Rect((ActualWidth-width)/2,(ActualHeight-side)/2,width,side);
        if(LightTheme)
        {
            double r=side*.5;
            double half=wide?width*.5:r;
            dc.DrawRoundedRectangle(System.Windows.Media.Brushes.MidnightBlue,null,new Rect(ActualWidth/2-half,target.Top,2*half,side),r,r);
        }
        _field.Render(Preset,_phase,time,strength);
        if(_phase==RibbonPhase.Processing)
        {
            var rot=_spinTransform ??= new RotateTransform();
            rot.Angle=time*2.4*180/PI;
            rot.CenterX=ActualWidth/2;
            rot.CenterY=ActualHeight/2;
            dc.PushTransform(rot);
            dc.DrawImage(_field.Bitmap,target);
            dc.Pop();
        }
        else if(_phase==RibbonPhase.Complete)
        {
            dc.PushOpacity(Math.Clamp(1-_completion,0,1));
            dc.DrawImage(_field.Bitmap,target);
            dc.Pop();
        }
        else dc.DrawImage(_field.Bitmap,target);
    }

    // Draw a bounded number of light samples into a reusable, DPI-independent texture.
    // The second, coarse grid supplies soft light without a full-window blur.
    private sealed class LightField
    {
        public int Size { get; }
        public WriteableBitmap Bitmap { get; }
        private readonly int width,stride;
        private readonly V[] fine,halo;
        private readonly int[] pixels;
        private FeedbackTheme cachedRing;
        private bool hasLastFrame;
        private FeedbackTheme lastTheme;
        private RibbonPhase lastPhase;
        private float lastT,lastE;
        private static readonly V Cyan=new(.04f,.94f,1), Rose=new(1,.085f,.52f),
            Gold=new(1,.46f,.055f), Blue=new(.09f,.25f,1), Ice=new(.58f,.88f,1);
        internal LightField(int n)
        {
            Size=n;
            width=n*8/5;
            stride=width/6+4;
            fine=new V[n*width];
            halo=new V[stride*(n/6+4)];
            pixels=new int[n*width];
            Bitmap=new WriteableBitmap(width,n,96,96,PixelFormats.Pbgra32,null);
        }

        private static void Splat(V[] field,int pitch,float x,float y,V color)
        {
            int ix=(int)x, iy=(int)y, p=iy*pitch+ix;
            x-=ix; y-=iy;
            field[p]+=color*((1-x)*(1-y));
            field[p+1]+=color*(x*(1-y));
            field[p+pitch]+=color*((1-x)*y);
            field[p+pitch+1]+=color*(x*y);
        }

        private void Dot(float x,float y,V value)
        {
            x=width*.5f+x*Size;
            y=Size*(.5f+y);
            if(x<0 || x>=width-1 || y<0 || y>=Size-1) return;
            Splat(fine,width,x,y,value);
            Splat(halo,stride,1+x/6,1+y/6,value*.016f);
        }

        public void Render(FeedbackTheme theme,RibbonPhase phase,float t,float e)
        {
            // A rigid eclipse only needs a rotation. Reuse its texture for long transcriptions and completion fade.
            bool ringPhase=phase is RibbonPhase.Processing or RibbonPhase.Complete;
            if(ringPhase && cachedRing==theme) return;
            if(!ringPhase && hasLastFrame && lastTheme==theme && lastPhase==phase && lastT==t && lastE==e) return;
            cachedRing=ringPhase ? theme : FeedbackTheme.Default;
            hasLastFrame=true;
            lastTheme=theme;
            lastPhase=phase;
            lastT=t;
            lastE=e;
            Array.Clear(fine);
            Array.Clear(halo);
            if(ringPhase) Eclipse(theme);
            else switch(theme)
            {
                case FeedbackTheme.Aurora: Wave(t,e);break;
                case FeedbackTheme.Psychedelic: Plasma(t,e);break;
                case FeedbackTheme.Cyberpunk: Scan(t,e);break;
                default: Cloud(t,e,theme==FeedbackTheme.SnowGlobe);break;
            }
            static bool Dark(V v)=>v.X<0.001f && v.Y<0.001f && v.Z<0.001f;
            ReadOnlySpan<float> sixth=[0f,1f/6f,2f/6f,3f/6f,4f/6f,5f/6f];
            var maxColor=new V(255);
            for(int y=0,p=0,gy=1,ry=0;y<Size;y++)
            {
                int q=gy*stride+1;
                float v=sixth[ry];
                if(++ry==6) { ry=0; gy++; }
                var col0=V.Lerp(halo[q],halo[q+stride],v);
                var col1=V.Lerp(halo[q+1],halo[q+stride+1],v);
                bool darkHalo=Dark(col0) && Dark(col1);
                for(int x=0,rx=0;x<width;x++,p++)
                {
                    var f=fine[p];
                    if(darkHalo && Dark(f))
                        pixels[p]=0;
                    else
                    {
                        var light=darkHalo ? f : f+V.Lerp(col0,col1,sixth[rx]);
                        var c=V.Min(light*255,maxColor);
                        int alpha=(int)Min(255,Max(c.X,Max(c.Y,c.Z))*1.5f);
                        pixels[p]=(alpha<<24)|((int)c.X<<16)|((int)c.Y<<8)|(int)c.Z;
                    }
                    if(++rx==6 && x+1<width)
                    {
                        rx=0;
                        q++;
                        col0=col1;
                        col1=V.Lerp(halo[q+1],halo[q+stride+1],v);
                        darkHalo=Dark(col0) && Dark(col1);
                    }
                }
            }
            Bitmap.WritePixels(new Int32Rect(0,0,width,Size),pixels,width*4,0);
        }

        private void Eclipse(FeedbackTheme theme)
        {
            V color=theme switch {
                FeedbackTheme.SnowGlobe=>Ice, FeedbackTheme.PointCloud=>new(.6f,.58f,1),
                FeedbackTheme.Cyberpunk=>Cyan, FeedbackTheme.Aurora=>Rose, _=>Gold };
            int n=Size*5;
            for(int i=0;i<n;i++)
            {
                float a=Tau*i/n, x=Cos(a), y=Sin(a);
                float arc=Pow(Abs(x),16);
                Dot(.384f*x,.384f*y,(color+V.One*.53f)*(.37f+arc));
                for(int j=1;j<=5;j++)
                {
                    float r=.384f-j*.021f*arc*(1+.32f*Sin(47*a));
                    Dot(x*r,y*r,color*(arc*(6-j)*.13f));
                }
            }
        }

        private void Wave(float t,float e)
        {
            int n=Size*2;
            for(int i=0;i<n;i++)
            {
                float u=(float)i/n, envelope=Sin(PI*u), x=(u-.5f)*1.52f;
                float phase=u*Tau-3.4f*t;
                for(int j=0;j<21;j++)
                {
                    float f=j/20f;
                    float y=envelope*(.18f+.19f*e)*Sin(phase+f*2.2f)+.047f*Sin(phase*2-f*2);
                    var tint=V.Lerp(Cyan,Rose,.5f+.5f*Sin(phase*.72f+f*3+t*1.8f));
                    Dot(x,y,tint*((.21f+Abs(f-.5f)*.59f)*(.28f+envelope)*Min(1,envelope*6)));
                }
            }
        }

        private void Cloud(float t,float e,bool snow)
        {
            int n=Size*22;
            float spin=t*1.34f;
            for(int i=0;i<n;i++)
            {
                float z=(i+.5f)*2/n-1, d=Sqrt(1-z*z), a=i*2.399963f+spin;
                float x=d*Cos(a), y=d*Sin(a);
                float ripple=Sin(6*x+3*z+2*t)*Cos(4*y-1.6f*t);
                float r=snow ? .375f+(.012f+.029f*e)*ripple :
                    .347f+(.035f+.052f*e)*ripple+.018f*Sin(9*z-3*t);
                float twist=1.12f*Sin(4*z+t)+.5f*Sin(t*.8f);
                float xx=x*Cos(twist)-y*Sin(twist), depth=x*Sin(twist)+y*Cos(twist);
                var tint=snow?V.Lerp(Ice,V.One,(z+1)*.5f):V.Lerp(Blue,new V(.78f,.49f,1),.5f+.5f*Sin(4*x+t));
                float l= .12f+.24f*(depth+1)+.62f*Pow(Abs(ripple),4);
                if(snow)
                {
                    // Sparse drifting particles inside a brighter, nearly spherical layer.
                    if(i%4==0) r*=.48f+.41f*Sin(a+z*3+t);
                    l*=.44f+.65f*Pow(1-Abs(depth),3);
                }
                else l*=1.55f;
                Dot(xx*r,z*r,tint*l);
                if(snow && i%23==0) Dot(xx*r,z*r,V.One*(1.7f+Sin(a+4*t)));
            }
        }

        private void Scan(float t,float e)
        {
            int n=Size/4;
            for(int i=1;i<n;i++)
            {
                float lat=PI*i/n, y=Cos(lat), ring=Sin(lat);
                for(int j=0;j<2*n;j++)
                {
                    float a=PI*j/n+1.64f*t+.44f*Sin(3*y-t);
                    float x=ring*Cos(a), z=ring*Sin(a);
                    float scan=.5f+.5f*Sin(4*a+lat*3);
                    var color=V.Lerp(Cyan,Rose,scan)+Gold*Max(0,Sin(4*a-1.4f))*.84f;
                    float r=.34f+.056f*e+.014f*Sin(6*y-4*t);
                    float light=(z<0?.12f:1.08f)*Min(1,ring*2.3f);
                    for(int h=-1;h<=1;h++) Dot(x*r+h*.78f/Size,y*r,color*light);
                }
            }
        }

        private void Plasma(float t,float e)
        {
            int n=Size*2;
            for(int i=0;i<n;i++)
            {
                float a=i*Tau/n, x=Cos(a),y=Sin(a);
                for(int j=0;j<25;j++)
                {
                    float f=j/24f;
                    float r=.22f+.095f*Sin(a*3+2*t+f*3)+.04f*Cos(4*a-3*t)+(.11f+.055f*e)*f;
                    var tint=V.Lerp(Rose,Gold,.5f+.5f*Sin(a+3*f-1.7f*t));
                    tint=V.Lerp(tint,Blue,.5f+.5f*Cos(2*a-2*f+2*t));
                    Dot(x*r,y*r,tint*.38f);
                }
            }
        }
    }
}
