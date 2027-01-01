using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using NAudio.Wave;

namespace WhisperWindows;

// Lowers mono audio to the 16 kHz the speech models expect. This is a
// shortened, faster version of the Cockos WDL resampler in NAudio, set up the
// way WdlResamplingSampleProvider uses it: two low-pass sections, then linear
// interpolation. It keeps the order of every calculation, so the output is
// identical. Whisper can change words, and speaker labels can move, after
// differences as small as rounding, so don't reorder the arithmetic.
//
// The one intended difference: in NAudio, a damaged (NaN or infinite) sample
// ruins everything after it. Here it counts as silence.
internal sealed class SpeechResampler : ISampleProvider
{
    private const int Rate=16000;
    private readonly ISampleProvider source;
    private readonly double ratio,b0,b1,a1,a2;
    private float[] hold=[];
    private int held;         // samples in hold that later output still needs
    private double position;  // next output sample, measured from the start of hold
    private readonly double[] history=new double[8];

    public WaveFormat WaveFormat { get; }=WaveFormat.CreateIeeeFloatWaveFormat(Rate,1);

    internal SpeechResampler(ISampleProvider source)
    {
        var format=source.WaveFormat;
        if(format.Channels!=1 || format.SampleRate<=Rate) throw new ArgumentException("Expected mono audio above 16 kHz.",nameof(source));
        this.source=source;
        ratio=format.SampleRate/(double)Rate;
        double angle=1/ratio*.693f*Math.PI,cos=Math.Cos(angle);
        double alpha=Math.Sin(angle)/(2.0*.707f),scale=1/(1+alpha);
        b1=(1-cos)*scale;
        b0=b1*.5;
        a1=-2*cos*scale;
        a2=(1-alpha)*scale;
    }

    public int Read(float[] buffer,int offset,int count)
    {
        int wanted=Math.Max(0,(int)(ratio*count)+4-held);
        Reserve(held+wanted);
        int read=source.Read(hold,held,wanted),valid=held+read,available=valid;
        var fresh=hold.AsSpan(held,read);
        Clean(fresh);
        LowPass(fresh);
        if(read<wanted)
        {
            // The source ended. Continue into silence to reach its last sample.
            available+=(wanted-read)*2;
            Reserve(available);
            hold.AsSpan(valid,available-valid).Clear();
        }

        var output=buffer.AsSpan(offset,count);
        var input=hold.AsSpan(0,available);
        double at=position;
        int made=0;
        for(;made<output.Length;made++)
        {
            int i=(int)at;
            if(i>=input.Length-1) break;
            double part=at-i;
            output[made]=(float)(input[i]*(1-part)+input[i+1]*part);
            at+=ratio;
        }
        if(made>0 && available>valid)
        {
            double extra=(at-valid)/ratio;
            if(extra>0) made=Math.Max(0,made-(int)(extra+.5));
        }

        int used=(int)at;
        position=at-used;
        held=Math.Max(0,valid-used);
        if(held>0) hold.AsSpan(used,held).CopyTo(hold);
        return made;
    }

    private void Reserve(int length) { if(hold.Length<length) Array.Resize(ref hold,length); }

    private void LowPass(Span<float> samples)
    {
        while(samples.Length>0)
        {
            var block=samples[..Math.Min(256,samples.Length)];
            LowPass(block,history,b0,b1,a1,a2);
            samples=samples[block.Length..];
            // Decaying silence would reach subnormal numbers, which are very
            // slow. Values this small cannot change a 32-bit result.
            foreach(ref double value in history.AsSpan())
                if(Math.Abs(value)<1e-60) value=0;
        }
    }

    // Plain locals keep both sections in registers, which makes this loop
    // several times faster than reading the history for each sample.
    private static void LowPass(Span<float> samples,double[] history,double b0,double b1,double a1,double a2)
    {
        double x1=history[0],x2=history[1],y1=history[2],y2=history[3];
        double u1=history[4],u2=history[5],v1=history[6],v2=history[7];
        foreach(ref float sample in samples)
        {
            double x=sample,y=x*b0+x1*b1+x2*b0-y1*a1-y2*a2;
            x2=x1; x1=x; y2=y1; y1=y;
            double u=(float)y,v=u*b0+u1*b1+u2*b0-v1*a1-v2*a2;
            u2=u1; u1=u; v2=v1; v1=v;
            sample=(float)v;
        }
        history[0]=x1; history[1]=x2; history[2]=y1; history[3]=y2;
        history[4]=u1; history[5]=u2; history[6]=v1; history[7]=v2;
    }

    private static void Clean(Span<float> samples)
    {
        var blocks=MemoryMarshal.Cast<float,Vector256<float>>(samples);
        foreach(ref var block in blocks) block&=Vector256.Equals(block-block,Vector256<float>.Zero);
        foreach(ref var sample in samples[(blocks.Length*Vector256<float>.Count)..])
            if(!float.IsFinite(sample)) sample=0;
    }
}
