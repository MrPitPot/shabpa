using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Shabpa.Core;

namespace Shabpa.Setup;

/// <summary>Version-specific delta; stored inside the same hash-checked setup payload as full updates.
/// Reconstructs the complete new inventory before installer touches any file.</summary>
internal static class DeltaPayload
{
    internal const string Marker = "__shabpa_delta_v1.bin";
    private const string Magic = "SHDL1";
    private const int Block = 4096;
    private const uint Prime = 65521;
    private const byte Reuse = 0, Full = 1, Patch = 2;
    private sealed record Op(int Offset, int Length, byte[]? Literal);
    internal sealed record BaseRequirement(string Path, long Size, string Sha256);
    internal sealed record Built(byte[] Data, List<BaseRequirement> BaseFiles);

    internal static bool IsDelta(List<PayloadFile> files) => files.Any(f => string.Equals(f.Path, Marker, StringComparison.OrdinalIgnoreCase));

    internal static Built Build(string from, string to, List<PayloadFile> oldFiles, List<PayloadFile> newFiles)
    {
        if (!ValidVersions(from, to)) throw new InvalidDataException("Invalid delta versions.");
        ValidateInventory(oldFiles); ValidateInventory(newFiles);
        var old = oldFiles.ToDictionary(f => f.Path, StringComparer.OrdinalIgnoreCase);
        var required = new List<BaseRequirement>();
        using var result = new MemoryStream();
        using var writer = new BinaryWriter(result, Encoding.UTF8, leaveOpen:true);
        writer.Write(Magic); writer.Write(from); writer.Write(to); writer.Write(newFiles.Count);
        foreach (var next in newFiles.OrderBy(f => f.Path, StringComparer.Ordinal))
        {
            writer.Write(next.Path); writer.Write(next.Data.Length); writer.Write(DeltaFileSafety.Hash(next.Data));
            if (old.TryGetValue(next.Path, out var prior))
            {
                if (prior.Data.SequenceEqual(next.Data))
                {
                    writer.Write(Reuse);
                    WriteBase(writer, prior, required);
                    continue;
                }
                var patch = EncodePatch(prior.Data, next.Data);
                if (patch.Length + 36 < next.Data.Length)
                {
                    writer.Write(Patch);
                    WriteBase(writer, prior, required);
                    writer.Write(patch.Length); writer.Write(patch);
                    continue;
                }
            }
            writer.Write(Full); writer.Write(next.Data);
        }
        writer.Flush();
        return new Built(result.ToArray(), required);
    }

    private static void WriteBase(BinaryWriter w, PayloadFile old, List<BaseRequirement> requirements)
    {
        var hash = DeltaFileSafety.Hash(old.Data);
        w.Write(old.Data.Length); w.Write(hash);
        requirements.Add(new(old.Path, old.Data.Length, DeltaFileSafety.Hex(hash)));
    }

    // Adler-style rolling matching. Source blocks indexed at 4 KiB, target can match at any byte offset.
    // Literal runs and arbitrarily long forward copies are then compressed together by Payload.Pack.
    private static uint Checksum(byte[] data, int offset, int count)
    {
        uint a = 0, b = 0;
        for (int i = 0; i < count; i++) { a = (a + data[offset+i]) % Prime; b = (b + a) % Prime; }
        return (b << 16) | a;
    }
    private static uint Roll(uint checksum, byte remove, byte add)
    {
        long a = (long)(checksum & 0xffff) - remove + add;
        a = (a % Prime + Prime) % Prime;
        long b = (long)(checksum >> 16) - (long)Block * remove + a;
        b = (b % Prime + Prime) % Prime;
        return ((uint)b << 16) | (uint)a;
    }
    private static bool EqualAt(byte[] a, int ai, byte[] b, int bi, int len)
    {
        for (int i = 0; i < len; i++) if (a[ai+i] != b[bi+i]) return false;
        return true;
    }
    private static byte[] EncodePatch(byte[] old, byte[] next)
    {
        var index = new Dictionary<uint,List<int>>();
        for (int o = 0; o <= old.Length-Block; o += Block)
        {
            var hash = Checksum(old,o,Block);
            if (!index.TryGetValue(hash,out var positions)) index.Add(hash,positions=new());
            // Avoid quadratic work on repeated zero-filled or repeated resource blocks.
            if (positions.Count < 32) positions.Add(o);
        }
        var ops = new List<Op>();
        int pos=0, lit=0;
        uint rolling = next.Length >= Block ? Checksum(next,0,Block) : 0;
        void LiteralUntil(int end)
        {
            if (end <= lit) return;
            var bytes = new byte[end-lit]; Buffer.BlockCopy(next,lit,bytes,0,bytes.Length);
            ops.Add(new(-1,bytes.Length,bytes));
        }
        while (pos <= next.Length-Block)
        {
            int match=-1;
            if (index.TryGetValue(rolling,out var candidates))
                foreach (var c in candidates)
                    if (EqualAt(old,c,next,pos,Block)) { match=c; break; }
            if (match>=0)
            {
                // Extend backwards into the unmatched literal (same bytes) and forwards through contiguous data.
                int back=0;
                while (pos-back>lit && match-back>0 && next[pos-back-1]==old[match-back-1]) back++;
                LiteralUntil(pos-back);
                int len=Block;
                while (pos+len<next.Length && match+len<old.Length && next[pos+len]==old[match+len]) len++;
                ops.Add(new(match-back,len+back,null));
                pos+=len;lit=pos;
                if(pos<=next.Length-Block) rolling=Checksum(next,pos,Block);
            }
            else
            {
                if(pos==next.Length-Block) {pos++;break;}
                rolling=Roll(rolling,next[pos],next[pos+Block]);pos++;
            }
        }
        LiteralUntil(next.Length);
        using var ms=new MemoryStream();using var w=new BinaryWriter(ms,Encoding.UTF8,true);
        w.Write(ops.Count);
        foreach(var op in ops){w.Write(op.Literal is null ? (byte)0 : (byte)1);w.Write(op.Length);if(op.Literal is null)w.Write(op.Offset);else w.Write(op.Literal);}
        w.Flush();return ms.ToArray();
    }

    internal static (string version, List<PayloadFile> files) Expand(string root, string? installedVersion, (string version,List<PayloadFile> files) decoded)
    {
        if (!IsDelta(decoded.files)) return decoded;
        if (decoded.files.Count != 1 || decoded.files[0].Path != Marker) throw new InvalidDataException("Mixed delta and full payload.");
        try
        {
            using var ms = new MemoryStream(decoded.files[0].Data);
            using var r = new BinaryReader(ms,Encoding.UTF8);
            if(r.ReadString()!=Magic)throw new InvalidDataException("Invalid delta magic.");
            var from=r.ReadString();var to=r.ReadString();
            if(!ValidVersions(from,to)||to!=decoded.version||installedVersion!=from)throw new InvalidDataException("Delta applies to a different installed version.");
            var count=r.ReadInt32();
            if(count<=0||count>DeltaFileSafety.MaxFiles)throw new InvalidDataException("Invalid delta file count.");
            var files=new List<PayloadFile>(count);
            var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long total=0;
            for(int i=0;i<count;i++)
            {
                var path=r.ReadString();int length=r.ReadInt32();
                if(!DeltaFileSafety.IsPath(path)||path.Equals(Marker,StringComparison.OrdinalIgnoreCase)||!paths.Add(path)||length<0||length>DeltaFileSafety.MaxFileBytes||
                   (total+=length)>DeltaFileSafety.MaxTotalBytes)throw new InvalidDataException("Invalid delta file.");
                var hash=Read(r,32);byte mode=r.ReadByte();byte[] data;
                if(mode==Full) data=Read(r,length);
                else if(mode==Reuse||mode==Patch)
                {
                    int beforeLength=r.ReadInt32();var beforeHash=Read(r,32);
                    if(beforeLength<0||beforeLength>DeltaFileSafety.MaxFileBytes)throw new InvalidDataException("Invalid base size.");
                    var priorPath=DeltaFileSafety.ResolveExisting(root,path);
                    byte[] before;
                    using(var f=new FileStream(priorPath,FileMode.Open,FileAccess.Read,FileShare.Read))
                    {
                        if(f.Length!=beforeLength)throw new InvalidDataException("Installed file size differs from the delta base.");
                        using var br=new BinaryReader(f,Encoding.UTF8,true);before=Read(br,beforeLength);
                    }
                    if(!DeltaFileSafety.Hash(before).SequenceEqual(beforeHash))throw new InvalidDataException("Installed file differs from the delta base.");
                    if(mode==Reuse)data=before;
                    else
                    {
                        int patchLength=r.ReadInt32();
                        if(patchLength<4||patchLength>DeltaFileSafety.MaxFileBytes)throw new InvalidDataException("Invalid patch length.");
                        using var patch=new BinaryReader(new MemoryStream(Read(r,patchLength)));
                        data=ApplyPatch(patch,before,length);
                    }
                }
                else throw new InvalidDataException("Unknown delta operation.");
                if(data.Length!=length||!DeltaFileSafety.Hash(data).SequenceEqual(hash))throw new InvalidDataException("Reconstructed file checksum mismatch.");
                files.Add(new(path,data));
            }
            if(ms.Position!=ms.Length)throw new InvalidDataException("Trailing delta bytes.");
            return (to,files);
        }
        catch(Exception e) when(e is IOException or ArgumentException or OverflowException or UnauthorizedAccessException or System.Security.SecurityException or NotSupportedException)
        {throw new InvalidDataException("Could not reconstruct the new version from this installation.",e);}
    }

    private static byte[] ApplyPatch(BinaryReader r,byte[] before,int targetLength)
    {
        int count=r.ReadInt32();
        if(count<0||count>Math.Max(1,targetLength))throw new InvalidDataException("Invalid patch instruction count.");
        var data=new byte[targetLength];int pos=0;
        for(int i=0;i<count;i++)
        {
            var type=r.ReadByte();int len=r.ReadInt32();
            if(len<=0||len>targetLength-pos)throw new InvalidDataException("Patch output exceeds target.");
            if(type==0)
            {
                int offset=r.ReadInt32();
                if(offset<0||offset>before.Length-len)throw new InvalidDataException("Patch copy outside base.");
                Buffer.BlockCopy(before,offset,data,pos,len);
            }
            else if(type==1)Buffer.BlockCopy(Read(r,len),0,data,pos,len);
            else throw new InvalidDataException("Unknown patch instruction.");
            pos+=len;
        }
        if(pos!=targetLength||r.BaseStream.Position!=r.BaseStream.Length)throw new InvalidDataException("Incomplete patch.");
        return data;
    }
    private static byte[] Read(BinaryReader r,int len)
    {
        if(len<0||len>r.BaseStream.Length-r.BaseStream.Position)throw new InvalidDataException("Truncated delta.");
        var b=r.ReadBytes(len);if(b.Length!=len)throw new InvalidDataException("Truncated delta.");return b;
    }
    private static bool ValidVersions(string from,string to) => Version.TryParse(from,out var f)&&Version.TryParse(to,out var t)&&f.Build>=0&&t.Build>=0&&f.Revision==-1&&t.Revision==-1&&f<t;
    private static void ValidateInventory(List<PayloadFile> files)
    {
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if(files.Count<=0||files.Count>DeltaFileSafety.MaxFiles||files.Sum(f=>(long)f.Data.Length)>DeltaFileSafety.MaxTotalBytes||
          files.Any(f=>!DeltaFileSafety.IsPath(f.Path)||f.Path.Equals(Marker,StringComparison.OrdinalIgnoreCase)||!seen.Add(f.Path)||f.Data.Length>DeltaFileSafety.MaxFileBytes))
            throw new InvalidDataException("Invalid build inventory.");
    }
}
