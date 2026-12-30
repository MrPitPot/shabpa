using System.IO;
using Shabpa.Setup;

namespace Shabpa.Tests;

public sealed class LzmaPayloadTests
{
    private static byte[] Compressible()
    {
        var data=new byte[512*1024];
        var block=new byte[64*1024];new Random(12).NextBytes(block);
        for(int i=0;i<data.Length;i+=block.Length) Buffer.BlockCopy(block,0,data,i,block.Length);
        return data;
    }

    [Fact]
    public void Full_payload_selects_smaller_lossless_codec_and_reports_progress()
    {
        var original=Compressible(); PayloadFile[] files=[new("large.bin",original),new("extra.txt",[1,2,3])];
        var ordinary=Payload.Pack("3.20.43",files);
        var smaller=Payload.Pack("3.20.43",files,true);
        Assert.True(smaller.Length<ordinary.Length);
        Assert.Equal("SHPK4",new BinaryReader(new MemoryStream(smaller)).ReadString());
        List<double> progress=[];
        var unpacked=Payload.Unpack(smaller,(stage,value)=> { if(stage==InstallStage.Extract)progress.Add(value); });
        Assert.Equal("3.20.43",unpacked.version);
        Assert.Equal(original,unpacked.files[0].Data);
        Assert.Equal(new byte[]{1,2,3},unpacked.files[1].Data);
        Assert.Equal(0,progress.First());Assert.Equal(1,progress.Last());
        Assert.Equal(original,Payload.Unpack(ordinary).files[0].Data);
    }

    [Fact]
    public void Lzma_header_bounds_checksum_and_truncation_are_checked()
    {
        var original=Compressible();
        var data=Payload.Pack("3.20.43",[new("large.bin",original)],true);
        Assert.Equal("SHPK4",new BinaryReader(new MemoryStream(data)).ReadString());
        var oversizedDictionary=data.ToArray(); oversizedDictionary[46]=0xff;
        Assert.Throws<InvalidDataException>(()=>Payload.Unpack(oversizedDictionary));
        var alteredHash=data.ToArray(); alteredHash[10]^=1;
        Assert.Throws<InvalidDataException>(()=>Payload.Unpack(alteredHash));
        Assert.Throws<InvalidDataException>(()=>Payload.Unpack(data[..(data.Length/2)]));
    }
}
