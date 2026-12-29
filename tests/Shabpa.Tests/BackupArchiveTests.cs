using System.IO;
using System.IO.Compression;
using System.Text.Json;
using Shabpa.Core;

namespace Shabpa.Tests;

public class BackupArchiveTests
{
    private sealed class Tree : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "shabpa-zip-" + Guid.NewGuid().ToString("N"));
        public Tree() => Directory.CreateDirectory(Root);
        public string Put(string relative, byte[] bytes)
        {
            var path = Path.Combine(Root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, bytes);
            return path;
        }
        public void Dispose() => Directory.Delete(Root, true);
    }
    private static BackupJob New(Tree src, Tree dest) => new() { Name = "My backup", Sources = [src.Root], Destination = dest.Root, Frequency = BackupFrequency.Manual };
    private static string Archive(BackupJob job) => Path.Combine(Backups.JobFolder(job), job.LatestArchive);
    private static string Key(Tree src, string file) => Path.GetFileName(src.Root) + "/" + file;

    [Fact]
    public void Full_standard_zip_compresses_text_and_preserves_every_previous_snapshot()
    {
        using var src = new Tree(); using var dst = new Tree();
        var content = new byte[512 * 1024];
        var original = src.Put("nested/file.txt", content);
        var job = New(src, dst);
        var namedSource = Path.Combine(src.Root, "New folder");
        Directory.CreateDirectory(namedSource);
        var example = new BackupJob { Sources = [namedSource], Name = "example" };
        Assert.Equal("New folder_20261229_0219", Backups.ArchiveStem(example, new DateTime(2026, 12, 29, 2, 19, 0)));
        Assert.True(Backups.Run(job, Backups.Plan(job)).Ok);
        var first = Archive(job);
        var firstBytes = File.ReadAllBytes(first);
        Assert.True(firstBytes.Length < content.Length / 4);
        Assert.EndsWith(".zip", first);
        Assert.Single(Directory.GetFiles(Backups.JobFolder(job)));
        using (var zip = ZipFile.OpenRead(first))
        {
            Assert.NotNull(zip.GetEntry(Key(src, "nested/file.txt")));
            Assert.NotNull(zip.GetEntry("shabpa-backup.json"));
        }
        Assert.Equal(content, File.ReadAllBytes(original));
        Assert.True(Backups.Verify(job).Ok);
        // Even unchanged files must be part of a complete standalone ZIP.
        Assert.Single(Backups.Plan(job).ToCopy);
        Assert.True(Backups.Run(job, Backups.Plan(job)).Ok);
        Assert.NotEqual(first, Archive(job));
        Assert.Equal(firstBytes, File.ReadAllBytes(first));
        Assert.Equal(2, Directory.GetFiles(Backups.JobFolder(job), "*.zip").Length);
    }

    [Fact]
    public void Restore_can_use_pinned_older_archive_when_new_snapshot_appears_and_never_overwrites()
    {
        using var src = new Tree(); using var dst = new Tree(); using var target = new Tree();
        src.Put("test.txt", [1,2,3]); var job = New(src,dst);
        Assert.True(Backups.Run(job,Backups.Plan(job)).Ok);
        var older = job.LatestArchive;
        var item = Assert.Single(Backups.PlanRestore(job,target.Root));
        target.Put(Key(src,"test.txt"), [9]);
        src.Put("test.txt",[7,8,9]);
        Assert.True(Backups.Run(job,Backups.Plan(job)).Ok);
        var (restored, failed) = Backups.Restore(job,[item]);
        Assert.Equal(1,restored); Assert.Empty(failed);
        Assert.Equal(new byte[]{9}, File.ReadAllBytes(item.TargetPath));
        Assert.Equal(new byte[]{1,2,3}, File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(item.TargetPath)!, "test (restored).txt")));
        Assert.Single(Backups.PlanRestore(job,target.Root,archiveName:older));
    }

    [Fact]
    public void Source_changes_or_cancellation_do_not_publish_partial_archive()
    {
        using var src = new Tree(); using var dst = new Tree();
        src.Put("a.bin",new byte[200_000]); var job = New(src,dst);
        Assert.True(Backups.Run(job,Backups.Plan(job)).Ok);
        string previous = job.LatestArchive;
        var before = File.ReadAllBytes(Archive(job));
        var plan = Backups.Plan(job);
        src.Put("a.bin",[1]);
        Assert.False(Backups.Run(job,plan).Ok);
        Assert.Equal(previous,job.LatestArchive);
        Assert.Equal(before, File.ReadAllBytes(Archive(job)));
        using var cancel = new CancellationTokenSource();
        Assert.Throws<OperationCanceledException>(() => Backups.Run(job,Backups.Plan(job),cancel.Token,(_,_)=>cancel.Cancel()));
        Assert.Single(Directory.GetFiles(Backups.JobFolder(job)));
    }

    [Fact]
    public void Already_compressed_or_random_input_is_restorable_even_if_zip_is_larger()
    {
        using var src = new Tree(); using var dst = new Tree(); using var target = new Tree();
        var bytes = new byte[100_000]; new Random(17).NextBytes(bytes); src.Put("random.bin",bytes);
        var job = New(src,dst);
        Assert.True(Backups.Run(job,Backups.Plan(job)).Ok);
        Assert.True(new FileInfo(Archive(job)).Length >= bytes.Length);
        Assert.True(Backups.Verify(job).Ok);
        var items = Backups.PlanRestore(job,target.Root);
        Assert.Equal(1,Backups.Restore(job,items).restored);
        Assert.Equal(bytes,File.ReadAllBytes(Assert.Single(items).TargetPath));
    }

    [Fact]
    public void Corrupt_or_foreign_archives_and_hostile_keys_cannot_restore()
    {
        using var src = new Tree(); using var dst = new Tree(); using var target = new Tree();
        src.Put("a.txt",[1,2,3]); var job = New(src,dst);
        Assert.True(Backups.Run(job,Backups.Plan(job)).Ok);
        var items = Backups.PlanRestore(job,target.Root);
        using (var zip = ZipFile.Open(Archive(job),ZipArchiveMode.Update))
        {
            zip.GetEntry(Key(src,"a.txt"))!.Delete();
            using var stream = zip.CreateEntry(Key(src,"a.txt")).Open();stream.Write(new byte[]{7,8,9});
        }
        Assert.False(Backups.Verify(job).Ok);
        Assert.Equal(0,Backups.Restore(job,items).restored);
        Assert.Empty(Directory.GetFiles(target.Root,"*",SearchOption.AllDirectories));
        using (var zip = ZipFile.Open(Archive(job),ZipArchiveMode.Update))
        {
            BackupManifest manifest;
            using (var stream = zip.GetEntry("shabpa-backup.json")!.Open()) manifest = JsonSerializer.Deserialize<BackupManifest>(stream)!;
            manifest.Files["test/../../outside.txt"] = manifest.Files[Key(src,"a.txt")];
            zip.GetEntry("shabpa-backup.json")!.Delete();
            using var stream2 = zip.CreateEntry("shabpa-backup.json").Open();JsonSerializer.Serialize(stream2,manifest);
        }
        Assert.Empty(Backups.PlanRestore(job,target.Root));
        job.LatestArchive="../not-a-backup.zip";
        Assert.Empty(Backups.PlanRestore(job,target.Root));
        Assert.False(Backups.Verify(job).Ok);
    }

    [Fact]
    public void Legacy_loose_files_remain_restorable_after_first_zip()
    {
        using var src = new Tree(); using var dst = new Tree(); using var target = new Tree();
        src.Put("a.bin",[1,2]); var job = New(src,dst); job.ZipSnapshots=false;
        Assert.True(Backups.Run(job,Backups.Plan(job)).Ok);
        Assert.True(Backups.Verify(job).Ok);
        src.Put("a.bin",[3,4]); job.ZipSnapshots=true;
        Assert.True(Backups.Run(job,Backups.Plan(job)).Ok);
        Assert.True(File.Exists(Path.Combine(Backups.JobFolder(job),"shabpa-backup.json")));
        var old = Backups.PlanRestore(job,target.Root,archiveName:"");
        Assert.Equal(1,Backups.Restore(job,old).restored);
        Assert.Equal(new byte[]{1,2},File.ReadAllBytes(Assert.Single(old).TargetPath));
    }

    [Fact]
    public void Source_in_destination_and_dest_in_source_are_refused()
    {
        using var src = new Tree(); using var dst = new Tree(); var job=New(src,dst);
        Directory.CreateDirectory(Path.Combine(src.Root,"backup"));
        job.Destination=Path.Combine(src.Root,"backup");
        Assert.NotNull(Backups.Problem(job));
        job.Destination=Path.GetDirectoryName(src.Root)!;
        Assert.NotNull(Backups.Problem(job));
    }

    [Fact]
    public void Planned_file_must_belong_to_selected_source()
    {
        using var src = new Tree(); using var dst = new Tree(); using var other = new Tree();
        src.Put("a.bin",[1]); var foreign = other.Put("secret.bin",[5]); var job = New(src,dst);
        var plan = Backups.Plan(job);
        var bad = plan with { ToCopy = [Assert.Single(plan.ToCopy) with { SourcePath = foreign }] };
        Assert.False(Backups.Run(job,bad).Ok);
        Assert.Empty(Directory.GetFiles(Backups.JobFolder(job)));
    }

    [Fact]
    public void Linked_sources_are_refused_and_nested_symlink_is_not_followed()
    {
        if (OperatingSystem.IsWindows()) return; // Windows CI may not grant CreateSymbolicLink.
        using var src = new Tree(); using var dst = new Tree(); using var foreign = new Tree();
        foreign.Put("not-selected.txt", [8]);
        src.Put("normal.txt", [1]);
        var link = Path.Combine(src.Root, "outside");
        Directory.CreateSymbolicLink(link, foreign.Root);
        var job = New(src,dst);
        Assert.Single(Backups.Plan(job).ToCopy);
        Assert.True(Backups.Run(job,Backups.Plan(job)).Ok);
        using var zip=ZipFile.OpenRead(Archive(job));
        Assert.DoesNotContain(zip.Entries,e=>e.FullName.Contains("not-selected"));
        job.Sources=[link];
        Assert.NotNull(Backups.Problem(job));
    }

    [Fact]
    public void Job_reload_retains_latest_zip_and_rejects_another_job_identity()
    {
        using var src = new Tree(); using var dst = new Tree(); using var target = new Tree();
        src.Put("a.bin",[1]); var job=New(src,dst);
        Assert.True(Backups.Run(job,Backups.Plan(job)).Ok);
        var reloaded = JsonSerializer.Deserialize<BackupJob>(JsonSerializer.Serialize(job))!;
        Assert.Equal(job.LatestArchive,reloaded.LatestArchive);
        Assert.True(Backups.Verify(reloaded).Ok);
        reloaded.Id=Guid.NewGuid();
        Assert.False(Backups.Verify(reloaded).Ok);
        Assert.Empty(Backups.PlanRestore(reloaded,target.Root));
    }
}
