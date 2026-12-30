using System;
using System.IO;
using SevenZip;

namespace Shabpa.Setup;

// SHPK4 is opt-in until the real Windows silent/interactive installer tests pass.
// The decoder is public domain 7-Zip SDK source compiled into the single setup EXE.
// Both the dictionary and destination are strictly bounded before decompression.
internal static class LzmaPack
{
    private const int DictionaryBytes = 4 * 1024 * 1024;
    private static readonly byte[] CanonicalProperties = { 0x5d, 0, 0, 0x40, 0 };

#if NET6_0_OR_GREATER
    internal static void Encode(Stream output, byte[] plain)
    {
        var encoder = new SevenZip.Compression.LZMA.Encoder();
        encoder.SetCoderProperties(
            new[] { CoderPropID.DictionarySize, CoderPropID.PosStateBits, CoderPropID.LitContextBits,
                    CoderPropID.LitPosBits, CoderPropID.Algorithm, CoderPropID.NumFastBytes,
                    CoderPropID.MatchFinder, CoderPropID.EndMarker },
            new object[] { DictionaryBytes, 2, 3, 0, 2, 64, "bt4", false });
        encoder.WriteCoderProperties(output);
        using var input = new MemoryStream(plain, writable: false);
        encoder.Code(input, output, plain.Length, -1, null);
    }
#endif

    internal static void Decode(Stream input, byte[] plain, Action<double>? progress)
    {
        using var reader = new BinaryReader(input, System.Text.Encoding.UTF8, leaveOpen: true);
        var properties = reader.ReadBytes(5);
        if (properties.Length != 5) throw new InvalidDataException("Truncated LZMA properties.");
        for (int i=0;i<5;i++) if (properties[i]!=CanonicalProperties[i])
            throw new InvalidDataException("Unsupported LZMA properties.");
        var decoder = new SevenZip.Compression.LZMA.Decoder();
        try
        {
            decoder.SetDecoderProperties(properties);
            // Source ReadByte must reject EOF: the upstream decoder treats -1 as a byte.
            using var strict = new StrictInput(input);
            using var destination = new FixedDestination(plain, progress);
            decoder.Code(strict, destination, input.Length-input.Position, plain.Length, null);
            if (destination.Position != plain.Length) throw new InvalidDataException("Truncated LZMA output.");
        }
        catch (Exception ex) when (ex is SevenZip.DataErrorException or SevenZip.InvalidParamException or IndexOutOfRangeException or NotSupportedException or IOException)
        {
            throw new InvalidDataException("Damaged LZMA payload.", ex);
        }
    }

    private sealed class StrictInput : Stream
    {
        private readonly Stream _inner;
        internal StrictInput(Stream inner) { _inner=inner; }
        public override bool CanRead=>true;
        public override bool CanSeek=>false;
        public override bool CanWrite=>false;
        public override long Length=>_inner.Length;
        public override long Position { get=>_inner.Position; set=>throw new NotSupportedException(); }
        public override int Read(byte[] buffer,int offset,int count)=>_inner.Read(buffer,offset,count);
        public override int ReadByte() { int b=_inner.ReadByte(); if (b<0) throw new EndOfStreamException(); return b; }
        public override void Flush() { }
        public override long Seek(long offset,SeekOrigin origin)=>throw new NotSupportedException();
        public override void SetLength(long value)=>throw new NotSupportedException();
        public override void Write(byte[] buffer,int offset,int count)=>throw new NotSupportedException();
    }

    private sealed class FixedDestination : MemoryStream
    {
        private readonly Action<double>? _progress;
        internal FixedDestination(byte[] output,Action<double>? progress):base(output,writable:true) { _progress=progress; }
        public override void Write(byte[] buffer,int offset,int count)
        {
            if (count<0||count>Length-Position)throw new InvalidDataException("LZMA output exceeds advertised size.");
            base.Write(buffer,offset,count);
            _progress?.Invoke(Length==0?1:(double)Position/Length);
        }
    }
}
