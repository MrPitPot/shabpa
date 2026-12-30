using System.IO;
using Shabpa.Core;
using Xunit;

namespace Shabpa.Tests;

public sealed class PortableHistoryImportTests
{
    private static PortableHistory Entry(int id, string game="Game", int seconds=3600) =>
        new(PortableHistory.Hash("test-"+id),game,"2026-12-28T00:00:00Z",seconds);
    [Fact]
    public void ImportMergesOncePreservesSeriesAndSurvivesReload()
    {
        var dir=Directory.CreateTempSubdirectory();
        try
        {
            var store=new GameLogStore(dir.FullName);
            var local=new GameSessionRecord{Id="local",Start=Entry(1).Start,Seconds=42,DownBytes=100};
            store.Add(new("local-key","Game",local,new SessionSeries{Series=new(){["cpu"]=[1,2]}}));
            var existing=new PortableHistory(PortableHistory.IdFor("Game",local.Id,PortableHistory.Utc(local.Start)),"Game",PortableHistory.Utc(local.Start),42);
            Assert.Equal(1,store.ImportPortableSummaries([existing,Entry(2)]));
            Assert.Equal(0,store.ImportPortableSummaries([existing,Entry(2)]));
            Assert.Equal(2,store.Games.Single().Sessions.Count);
            Assert.Equal(100,store.Games.Single().Sessions.Single(s=>s.Id=="local").DownBytes);
            Assert.NotNull(store.ReadSeries("local"));
            Assert.Null(store.ReadSeries("portable-"+Entry(2).Id));
            Assert.Single(Directory.GetFiles(dir.FullName,"*.portable-preimport-*.bak"));
            var reloaded=new GameLogStore(dir.FullName); reloaded.Load();
            Assert.Equal(2,reloaded.Games.Single().Sessions.Count);
            Assert.Equal(0,reloaded.ImportPortableSummaries([Entry(2)]));
        }
        finally{dir.Delete(true);}
    }
    [Fact]
    public void ConflictingOrOversizeHistoryDoesNotTouchCurrentFile()
    {
        var dir=Directory.CreateTempSubdirectory();
        try
        {
            var store=new GameLogStore(dir.FullName);
            Assert.Equal(1,store.ImportPortableSummaries([Entry(1)]));
            var previous=File.ReadAllBytes(store.File);
            Assert.Throws<InvalidDataException>(()=>store.ImportPortableSummaries([Entry(1,seconds:42)]));
            Assert.Throws<InvalidDataException>(()=>store.ImportPortableSummaries(Enumerable.Range(2,200).Select(i=>Entry(i)).ToArray()));
            Assert.Equal(previous,File.ReadAllBytes(store.File));
            Assert.Single(store.Games.Single().Sessions);
            Assert.Throws<InvalidDataException>(()=>new GameLogStore(dir.FullName,true).ImportPortableSummaries([Entry(2)]));
        }
        finally{dir.Delete(true);}
    }
    [Fact]
    public void CorruptExistingDiskHistoryIsNeverOverwritten()
    {
        var dir=Directory.CreateTempSubdirectory();
        try
        {
            var store=new GameLogStore(dir.FullName);
            File.WriteAllText(store.File,"corrupt");
            Assert.ThrowsAny<Exception>(()=>store.ImportPortableSummaries([Entry(1)]));
            Assert.Equal("corrupt",File.ReadAllText(store.File));
            Assert.Empty(store.Games);
        }
        finally{dir.Delete(true);}
    }
}
