using System.IO;
using System.Runtime.InteropServices;
using NAudio.Wave;

namespace WhisperWindows;

// Opens a local recording for import and for the speech speed test.
internal static class AudioFile
{
    internal static WaveStream Open(string file)
    {
        if(!Path.GetExtension(file).Equals(".wav",StringComparison.OrdinalIgnoreCase)) return new MediaFoundationReader(file);
        var wav=new WaveFileReader(file);
        var format=wav.WaveFormat;
        if(format.Encoding is WaveFormatEncoding.Pcm or WaveFormatEncoding.IeeeFloat) return wav;
        if(Extended(format) is { } plain) return new Relabeled(wav,plain);
        wav.Dispose();
        // Compressed WAV files, such as phone recordings, need a Windows codec.
        try { return new MediaFoundationReader(file); }
        catch(Exception ex) when(ex is COMException or DllNotFoundException) // Some Windows editions have no codecs.
        {
            // The failed reader keeps the file locked until it is collected.
            GC.Collect();
            GC.WaitForPendingFinalizers();
            throw new InvalidDataException("Windows can't decode this WAV file. Convert it to 16-bit WAV and try again.",ex);
        }
    }

    // Recorders and editors usually write 24-bit, 32-bit and surround files
    // with an extended header. It names the sample type in a GUID that NAudio
    // doesn't read, although the samples themselves are ordinary.
    private static WaveFormat? Extended(WaveFormat format)
    {
        if(format is not WaveFormatExtraData { Encoding: WaveFormatEncoding.Extensible,ExtraSize: >=22 } header) return null;
        // The extra data holds the valid bits, the speaker layout, then the GUID.
        var type=new Guid(header.ExtraData.AsSpan(6,16));
        int rate=format.SampleRate,channels=format.Channels,bits=format.BitsPerSample;
        if(channels<1) return null;
        WaveFormat? plain=null;
        if(type==NAudio.Dmo.AudioMediaSubtypes.MEDIASUBTYPE_PCM && bits is 8 or 16 or 24 or 32) plain=new(rate,bits,channels);
        if(type==NAudio.Dmo.AudioMediaSubtypes.MEDIASUBTYPE_IEEE_FLOAT && bits is 32 or 64)
            plain=WaveFormat.CreateCustomFormat(WaveFormatEncoding.IeeeFloat,rate,channels,rate*channels*bits/8,channels*bits/8,bits);
        return plain?.BlockAlign==format.BlockAlign ? plain : null;
    }

    private sealed class Relabeled(WaveFileReader file,WaveFormat format) : WaveStream
    {
        public override WaveFormat WaveFormat=>format;
        public override long Length=>file.Length;
        public override long Position { get=>file.Position; set=>file.Position=value; }
        public override int Read(byte[] buffer,int offset,int count)=>file.Read(buffer,offset,count);
        protected override void Dispose(bool disposing)
        {
            if(disposing) file.Dispose();
            base.Dispose(disposing);
        }
    }
}
