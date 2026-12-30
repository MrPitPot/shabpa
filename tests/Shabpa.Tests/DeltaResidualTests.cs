using System.IO;
using System.Text;
using Shabpa.Core;
using Shabpa.Setup;

namespace Shabpa.Tests;

public sealed class DeltaResidualTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "shabpa-residual-" + Guid.NewGuid().ToString("N"));
    public DeltaResidualTests() => Directory.CreateDirectory(_root);
    private static byte[] Original() { var data = new byte[131072]; new Random(19).NextBytes(data); return data; }
    private List<PayloadFile> Base(byte[] original)
    {
        File.WriteAllBytes(Path.Combine(_root, "example.dll"), original);
        return [new("example.dll", original)];
    }

    [Fact]
    public void Residual_compresses_scattered_edits_and_preserves_all_bytes()
    {
        var original = Original(); var old = Base(original);
        var next = original.ToArray();
        for (int i = 5; i < next.Length; i += 12) next[i] ^= 7;
        List<PayloadFile> files = [new("example.dll", next)];
        var legacy = DeltaPayload.Build("3.20.42", "3.20.43", old, files);
        var better = DeltaPayload.Build("3.20.42", "3.20.43", old, files, 32, true);
        var packed = Payload.Pack("3.20.43", [new(DeltaPayload.Marker, better.Data)]);
        Assert.True(packed.Length < Payload.Pack("3.20.43", [new(DeltaPayload.Marker, legacy.Data)]).Length / 3);
        var result = DeltaPayload.Expand(_root, "3.20.42", Payload.Unpack(packed));
        Assert.Equal(next, Assert.Single(result.files).Data);
        var corrupted = original.ToArray(); corrupted[0] ^= 1;
        File.WriteAllBytes(Path.Combine(_root, "example.dll"), corrupted);
        Assert.Throws<InvalidDataException>(() => DeltaPayload.Expand(_root, "3.20.42", Payload.Unpack(packed)));
        Assert.Equal(corrupted, File.ReadAllBytes(Path.Combine(_root, "example.dll")));
    }

    [Theory]
    [InlineData(16)] [InlineData(32)] [InlineData(64)] [InlineData(128)] [InlineData(256)]
    [InlineData(512)] [InlineData(1024)] [InlineData(2048)] [InlineData(4096)]
    public void Both_recipe_formats_reconstruct_shifted_data(int block)
    {
        var original = Original(); var old = Base(original);
        var next = original.ToList(); next.InsertRange(321, [3,1,5,7]); next.RemoveRange(100000,50); next[34000] ^= 1;
        foreach (bool residual in new[] { false, true })
        {
            var target = next.ToArray();
            var delta = DeltaPayload.Build("3.20.42", "3.20.43", old, [new("example.dll", target)], block, residual);
            Assert.Equal(target, Assert.Single(DeltaPayload.Expand(_root, "3.20.42", ("3.20.43", [new(DeltaPayload.Marker, delta.Data)])).files).Data);
        }
    }

    [Fact]
    public void Residual_is_versioned_and_malformed_instructions_are_rejected()
    {
        var original=Original(); Base(original);
        byte[] Recipe(string magic, int offset, int len, byte opcode=2, bool truncate=false, bool badHash=false)
        {
            var target=original.Take(128).ToArray(); target[1]^=7;
            using var output=new MemoryStream(); using var w=new BinaryWriter(output,Encoding.UTF8,true);
            w.Write(magic);w.Write("3.20.42");w.Write("3.20.43");w.Write(1);
            w.Write("example.dll");w.Write(target.Length);
            var hash=DeltaFileSafety.Hash(target);if(badHash)hash[0]^=1;w.Write(hash);
            w.Write((byte)2);w.Write(original.Length);w.Write(DeltaFileSafety.Hash(original));
            using var op=new MemoryStream();using var q=new BinaryWriter(op,Encoding.UTF8,true);
            q.Write(1);q.Write(opcode);q.Write(len);q.Write(offset);
            var residual=new byte[128];residual[1]=7;q.Write(residual,0,truncate?127:128);q.Flush();
            w.Write((int)op.Length);w.Write(op.ToArray());w.Flush();return output.ToArray();
        }
        List<PayloadFile> Expand(byte[] recipe)=>DeltaPayload.Expand(_root,"3.20.42",("3.20.43",[new(DeltaPayload.Marker,recipe)])).files;
        Assert.Equal((byte)(original[1]^7),Assert.Single(Expand(Recipe("SHDL2",0,128))).Data[1]);
        Assert.Throws<InvalidDataException>(()=>Expand(Recipe("SHDL1",0,128)));
        Assert.Throws<InvalidDataException>(()=>Expand(Recipe("SHDL2",-1,128)));
        Assert.Throws<InvalidDataException>(()=>Expand(Recipe("SHDL2",original.Length-127,128)));
        Assert.Throws<InvalidDataException>(()=>Expand(Recipe("SHDL2",0,129)));
        Assert.Throws<InvalidDataException>(()=>Expand(Recipe("SHDL2",0,0)));
        Assert.Throws<InvalidDataException>(()=>Expand(Recipe("SHDL2",0,128,3)));
        Assert.Throws<InvalidDataException>(()=>Expand(Recipe("SHDL2",0,128,truncate:true)));
        Assert.Throws<InvalidDataException>(()=>Expand(Recipe("SHDL2",0,128,badHash:true)));
    }

    public void Dispose() { if(Directory.Exists(_root)) Directory.Delete(_root,true); }
}
