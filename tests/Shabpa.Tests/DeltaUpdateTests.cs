using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Shabpa.Core;
using Shabpa.Setup;

namespace Shabpa.Tests;

public sealed class DeltaUpdateTests : IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), "shabpa-delta-" + Guid.NewGuid().ToString("N"));
    public DeltaUpdateTests() => Directory.CreateDirectory(_base);
    private void Write(PayloadFile f)
    {
        var p=Path.Combine(_base,f.Path);Directory.CreateDirectory(Path.GetDirectoryName(p)!);File.WriteAllBytes(p,f.Data);
    }
    private static List<PayloadFile> Old()
    {
        var raw=new byte[200_000];new Random(42).NextBytes(raw);
        return [new("Shabpa.dll",raw),new("Assets/unchanged.jpg",[1,2,3,4]),new("obsolete.txt",[8])];
    }
    private static List<PayloadFile> New(List<PayloadFile> old)
    {
        var b=old[0].Data.ToList();b.InsertRange(8301,[4,9,8]);b.RemoveRange(50000,51);b[100000]=2;
        return [new("Shabpa.dll",b.ToArray()),old[1],new("new.txt",[5,6,7])];
    }
    [Fact]
    public void Delta_reconstructs_exact_inventory_and_saves_bytes()
    {
        var old=Old();var next=New(old);foreach(var f in old)Write(f);
        var d=DeltaPayload.Build("3.20.41","3.20.42",old,next);
        var packed=Payload.Pack("3.20.42",[new(DeltaPayload.Marker,d.Data)]);
        var full=Payload.Pack("3.20.42",next);
        Assert.True(packed.Length<full.Length/5);
        var expanded=DeltaPayload.Expand(_base,"3.20.41",Payload.Unpack(packed));
        Assert.Equal("3.20.42",expanded.version);
        Assert.Equal(next.Count,expanded.files.Count);
        foreach(var f in next)Assert.Equal(f.Data,expanded.files.Single(x=>x.Path==f.Path).Data);
        Assert.DoesNotContain(expanded.files,x=>x.Path=="obsolete.txt");
        Assert.Equal(2,d.BaseFiles.Count);
    }
    [Fact]
    public void Wrong_base_version_content_or_missing_file_is_refused_without_writes()
    {
        var old=Old();var next=New(old);foreach(var f in old)Write(f);
        var d=DeltaPayload.Build("3.20.41","3.20.42",old,next);
        var decoded=Payload.Unpack(Payload.Pack("3.20.42",[new(DeltaPayload.Marker,d.Data)]));
        Assert.Throws<InvalidDataException>(()=>DeltaPayload.Expand(_base,"3.20.40",decoded));
        var file=Path.Combine(_base,"Shabpa.dll");var mutated=old[0].Data.ToArray();mutated[3]^=0xff;File.WriteAllBytes(file,mutated);
        Assert.Throws<InvalidDataException>(()=>DeltaPayload.Expand(_base,"3.20.41",decoded));
        Assert.Equal(mutated,File.ReadAllBytes(file));Assert.False(File.Exists(Path.Combine(_base,"new.txt")));
        File.Delete(file);Assert.Throws<InvalidDataException>(()=>DeltaPayload.Expand(_base,"3.20.41",decoded));
    }
    [Fact]
    public void Recipe_tampering_and_unsafe_paths_are_refused()
    {
        var old=Old();var next=New(old);foreach(var f in old)Write(f);
        foreach(var bad in new[]{"../x","root/../../x","C:/x","Assets\\x","CON.txt","Assets/a. begin","/outside"})
            Assert.Throws<InvalidDataException>(()=>DeltaPayload.Build("3.20.41","3.20.42",old,[new(bad,[1])]));
        var d=DeltaPayload.Build("3.20.41","3.20.42",old,next);
        var corrupted=d.Data.ToArray();corrupted[^1]^=1;
        Assert.Throws<InvalidDataException>(()=>DeltaPayload.Expand(_base,"3.20.41",("3.20.42",[new(DeltaPayload.Marker,corrupted)])));
    }
    [Fact]
    public void Signed_manifest_delta_selected_only_for_exact_base_and_smaller_download()
    {
        var f=new PayloadFile("Shabpa.dll",[1,2,3]);Write(f);
        var sha=DeltaFileSafety.Hex(DeltaFileSafety.Hash(f.Data));
        var full=new UpdateManifest(new Version(3,20,42),new Version(0,0,0),DateTime.Now,new string('a',64),1000,["https://example.invalid/full"],"","");
        var delta=new DeltaUpdate(new Version(3,20,41),new string('b',64),50,["https://example.invalid/delta"],[new(f.Path,3,sha)]);
        full=full with {Deltas=[delta]};
        Assert.Equal(delta,DeltaUpdates.Choose(full,new Version(3,20,41),_base));
        Assert.Null(DeltaUpdates.Choose(full,new Version(3,20,40),_base));
        Assert.Null(DeltaUpdates.Choose(full with {Deltas=[delta with {Size=1000}]},new Version(3,20,41),_base));
        File.WriteAllBytes(Path.Combine(_base,f.Path),[9,2,3]);
        Assert.Null(DeltaUpdates.Choose(full,new Version(3,20,41),_base));
    }
    [Fact]
    public void Malformed_delta_does_not_hide_full_update()
    {
        var json=JsonSerializer.SerializeToUtf8Bytes(new {version="3.20.42",sha256=new string('a',64),size=1000,
            urls=new[]{"https://example.invalid/setup.exe"},deltas=new[]{new {from="3.20.41",sha256=new string('b',64),size=50,urls=new[]{"https://example.invalid/delta.exe"},baseFiles=new[]{new {path="../secret",size=3,sha256=new string('c',64)}}}}});
        var m=UpdateManifestReader.Parse(json,null,false);
        Assert.Empty(m.Deltas);Assert.Equal(1000,m.Size);Assert.Single(m.Urls);
    }
    public void Dispose(){if(Directory.Exists(_base))Directory.Delete(_base,true);}
}
