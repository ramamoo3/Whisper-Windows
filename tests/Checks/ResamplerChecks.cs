using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using WhisperWindows;

// Every imported file above 16 kHz passes through this conversion before
// labels and transcription, so an error here would shift timestamps or change
// what the speech models hear.
internal static class ResamplerChecks
{
    private sealed class Source(float[] samples,int rate,int channels=1) : ISampleProvider
    {
        private int at;
        public WaveFormat WaveFormat { get; }=WaveFormat.CreateIeeeFloatWaveFormat(rate,channels);
        public int Read(float[] buffer,int offset,int count)
        {
            int n=Math.Min(count,samples.Length-at);
            Array.Copy(samples,at,buffer,offset,n);
            at+=n;
            return n;
        }
    }

    private static float[] Tone(int rate,double hz,int length)
    {
        var tone=new float[length];
        for(int i=0;i<length;i++) tone[i]=(float)(.5*Math.Sin(2*Math.PI*hz*i/rate));
        return tone;
    }

    // Every value has to be equal. Only the sign of a zero may differ.
    private static bool Same(float[] a,float[] b)=>a.AsSpan().SequenceEqual(b);

    private static float[] Convert(float[] samples,int rate)=>Drain(new SpeechResampler(new Source(samples,rate)));

    private static float[] Drain(ISampleProvider provider,Func<int>? readSize=null)
    {
        var output=new List<float>();
        var buffer=new float[50_000];
        while(true)
        {
            int n=provider.Read(buffer,0,readSize?.Invoke() ?? buffer.Length);
            if(n==0) return output.ToArray();
            output.AddRange(buffer.AsSpan(0,n));
        }
    }

    internal static void Run(Action<bool,string> check)
    {
        // Whisper can change words after differences as small as rounding, so
        // the output has to match NAudio's to the last bit.
        int[] rates=[16001,22050,24000,32000,44099,44100,48000,88200,96000,176400,192000,384000];
        var random=new Random(66);
        foreach(int rate in rates)
        {
            var input=new float[rate*2+37];
            for(int i=0;i<input.Length;i++) input[i]=random.NextSingle()*2-1;
            input.AsSpan(rate/2,rate/2).Clear(); // digital silence between two loud parts
            foreach(int seed in new[]{0,1,2})
            {
                // Identical requests from both, as the app makes them.
                Func<int>? Sizes() { var sizes=new Random(seed); return seed==0 ? null : ()=>sizes.Next(1,9000); }
                var naudio=Drain(new WdlResamplingSampleProvider(new Source(input,rate),16000),Sizes());
                var output=Drain(new SpeechResampler(new Source(input,rate)),Sizes());
                check(output.Length>=31_900 && Same(output,naudio),$"{rate} Hz audio is identical to NAudio's conversion, read pattern {seed+1}");
            }
        }

        foreach(int rate in new[]{22050,44100,48000})
        {
            var input=Tone(rate,300,rate*2);
            var whole=Convert(input,rate);
            var parts=new float[whole.Length+100];
            var provider=new SpeechResampler(new Source(input,rate));
            int total=0;
            // Read into the middle of a buffer, as speaker analysis does.
            for(int n;(n=provider.Read(parts,total,Math.Min(random.Next(1,5000),parts.Length-total)))>0;) total+=n;
            check(Math.Abs(total-whole.Length)<=1 && whole.Zip(parts).Max(pair=>Math.Abs(pair.First-pair.Second))<1e-5,
                $"{rate} Hz audio read in parts matches one long read");
        }

        check(new[]{22050,44100,48000}.All(rate=>Enumerable.Range(0,60).All(length=>{
            var input=Tone(rate,1000,length);
            return Same(Convert(input,rate),Drain(new WdlResamplingSampleProvider(new Source(input,rate),16000)));
        })) && Convert([],48000).Length==0,"empty and very short audio is identical too");

        var finished=new SpeechResampler(new Source(new float[4800],48000));
        var tail=new float[4000];
        check(finished.Read(tail,0,tail.Length)==1600 && finished.Read(tail,0,tail.Length)==0 && finished.Read(tail,0,tail.Length)==0,
            "a finished conversion stays finished");

        var damaged=Tone(48000,1000,48000);
        foreach(int i in new[]{10_000,20_001,30_002,47_999}) damaged[i]=new[]{float.NaN,float.PositiveInfinity,float.NegativeInfinity}[i%3];
        var repaired=Convert(damaged,48000);
        check(repaired.All(float.IsFinite) && repaired.Max(Math.Abs)<.75f,"damaged float samples do not spread");

        foreach(int rate in new[]{8000,16000,44099,48000})
        {
            var stereo=new float[rate*2];
            for(int i=0;i<rate;i++) { stereo[i*2]=.2f; stereo[i*2+1]=.4f; }
            var source=new Source(stereo,rate,channels:2);
            var mono=Meeting.Mono(source,source.WaveFormat);
            var result=new float[20_000];
            int total=0;
            for(int n;(n=mono.Read(result,total,result.Length-total))>0;) total+=n;
            check(Math.Abs(total-16000)<=32 && mono.WaveFormat.SampleRate==16000 && mono.WaveFormat.Channels==1 &&
                Math.Abs(result[8000]-.3f)<.001f && mono is WdlResamplingSampleProvider==(rate<16000),
                $"{rate} Hz stereo becomes 16 kHz mono");
        }
    }
}
