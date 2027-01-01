using System.Buffers.Binary;
using NAudio.Codecs;
using NAudio.Wave;
using WhisperWindows;

// Recorders, editors and phone systems write several kinds of WAV file. Each
// one has to import with the right length and sound, or explain why it can't.
internal static class AudioFileChecks
{
    private const int Pcm=1,Float=3,MuLaw=7,Extended=0xFFFE;
    private static readonly byte[] GuidEnd=[0,0,0,0,16,0,128,0,0,170,0,56,155,113];

    private static void Write(string path,int tag,int type,int rate,int channels,int bits,byte[] data,int extra=22)
    {
        using var file=new BinaryWriter(File.Create(path));
        int align=channels*bits/8,header=tag==Pcm ? 16 : tag==Extended ? 18+extra : 18;
        file.Write("RIFF"u8); file.Write(20+header+data.Length); file.Write("WAVEfmt "u8); file.Write(header);
        file.Write((ushort)tag); file.Write((ushort)channels); file.Write(rate); file.Write(rate*align); file.Write((ushort)align); file.Write((ushort)bits);
        if(header>16) file.Write((ushort)(header-18));
        if(tag==Extended && extra>=22)
        {
            file.Write((ushort)bits); file.Write(0); file.Write((ushort)type); file.Write(GuidEnd);
        }
        file.Write("data"u8); file.Write(data.Length); file.Write(data);
    }

    // The same tone in every channel, at the same level in every format.
    private static byte[] Tone(int rate,int channels,int type,int bits)
    {
        int frames=rate*3/2,size=bits/8;
        var data=new byte[frames*channels*size];
        Span<byte> full=stackalloc byte[4];
        for(int i=0;i<frames;i++)
        {
            double value=.5*Math.Sin(2*Math.PI*300*i/rate);
            for(int c=0;c<channels;c++)
            {
                var sample=data.AsSpan((i*channels+c)*size,size);
                if(type==MuLaw) sample[0]=MuLawEncoder.LinearToMuLawSample((short)(value*32768));
                else if(type==Float && bits==64) BinaryPrimitives.WriteDoubleLittleEndian(sample,value);
                else if(type==Float) BinaryPrimitives.WriteSingleLittleEndian(sample,(float)value);
                else if(bits==8) sample[0]=(byte)(128+value*128);
                else
                {
                    BinaryPrimitives.WriteInt32LittleEndian(full,(int)(value*int.MaxValue));
                    full[(4-size)..].CopyTo(sample);
                }
            }
        }
        return data;
    }

    private static float[] All(ISampleProvider source)
    {
        var output=new float[40_000];
        int total=0;
        for(int n;(n=source.Read(output,total,output.Length-total))>0;) total+=n;
        return output[..total];
    }

    internal static void Run(Action<bool,string> check)
    {
        var folder=Directory.CreateTempSubdirectory("AudioFileChecks-");
        try
        {
            string path=Path.Combine(folder.FullName,"sample.wav");
            string plain=Path.Combine(folder.FullName,"plain.wav");
            void Imports(string name,int rate,int channels,double tolerance)
            {
                // An ordinary 16-bit file of the same tone is the reference.
                Write(plain,Pcm,0,rate,channels,16,Tone(rate,channels,Pcm,16));
                float[] expected;
                using(var reader=new WaveFileReader(plain)) expected=All(Meeting.Mono(reader.ToSampleProvider(),reader.WaveFormat));
                using(var meeting=new Meeting(path))
                {
                    var first=All(meeting.ReadSource(0));
                    // Labels and transcription each read the file from the start.
                    var again=All(meeting.ReadSource(0));
                    double worst=0;
                    for(int i=0;i<Math.Min(first.Length,expected.Length);i++) worst=Math.Max(worst,Math.Abs(first[i]-expected[i]));
                    check(Math.Abs(meeting.Elapsed.TotalSeconds-1.5)<.01 && Math.Abs(first.Length-expected.Length)<=16 && expected.Max()>.45f &&
                        worst<tolerance && first.AsSpan().SequenceEqual(again),$"{name} WAV imports with the right length and sound (error {worst:0.00000})");
                }
                File.Delete(path); // Fails if the import left the file open.
            }

            foreach(var (name,type,rate,channels,bits) in new[]{
                ("16-bit surround",Pcm,48000,6,16),("24-bit stereo",Pcm,48000,2,24),("24-bit mono 16 kHz",Pcm,16000,1,24),("24-bit 44.1 kHz",Pcm,44100,2,24),
                ("24-bit surround",Pcm,48000,6,24),("32-bit stereo",Pcm,48000,2,32),("float surround",Float,48000,6,32),("64-bit float",Float,48000,2,64)})
            {
                Write(path,Extended,type,rate,channels,bits,Tone(rate,channels,type,bits));
                Imports("extended "+name,rate,channels,.0001);
            }

            foreach(var (type,rate,channels,bits) in new[]{(Pcm,48000,2,16),(Pcm,16000,1,16),(Pcm,44100,1,8),(Pcm,48000,2,24),(Float,48000,2,32),(Float,48000,2,64)})
            {
                Write(path,type,0,rate,channels,bits,Tone(rate,channels,type,bits));
                float[] before,after;
                using(var old=new AudioFileReader(path)) before=All(Meeting.Mono(old,old.WaveFormat));
                using(var now=AudioFile.Open(path))
                {
                    check(now is WaveFileReader,$"ordinary {bits}-bit type {type} WAV keeps its direct reader");
                    after=All(Meeting.Mono(now.ToSampleProvider(),now.WaveFormat));
                }
                check(before.AsSpan().SequenceEqual(after),$"ordinary {bits}-bit type {type} WAV sounds the same as before in the speed test");
                Imports($"ordinary {bits}-bit type {type}",rate,channels,bits==8 ? .01 : .0001);
            }

            void Explains(string name)
            {
                try { using var opened=AudioFile.Open(path); check(false,name+" was accepted"); }
                catch(InvalidDataException ex) { check(ex.Message.Contains("16-bit WAV"),name+" says what to do"); }
                File.Delete(path); // The user may want to convert or replace it right away.
            }
            Write(path,0x028F,0,16000,1,8,new byte[4000]);
            Explains("a WAV type Windows can't decode");
            Write(path,Extended,0x028F,16000,1,8,new byte[4000]);
            Explains("an extended WAV type Windows can't decode");

            Write(path,MuLaw,0,8000,1,8,Tone(8000,1,MuLaw,8));
            bool codecs=true;
            try { using var opened=AudioFile.Open(path); }
            catch(InvalidDataException) { codecs=false; }
            if(codecs) Imports("phone (mu-law)",8000,1,.02);
            else Console.WriteLine("SKIP phone WAV, no Windows codec on this PC");
        }
        finally { folder.Delete(true); }
    }
}
