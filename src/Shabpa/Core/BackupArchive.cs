using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace Shabpa.Core;

public static partial class Backups
{
    // Standard ZIPs are independent, portable snapshots. No loose copy is created.
    private const string ZipManifest = "shabpa-backup.json";
    private const long MaxManifestBytes = 64L << 20;

    internal static string ArchiveStem(BackupJob job, DateTime now)
    {
        var name = job.Sources.Count == 1 ? new DirectoryInfo(job.Sources[0]).Name : job.Name;
        return $"{SafeName(name)}_{now.ToString("yyyyMMdd_HHmm", CultureInfo.InvariantCulture)}";
    }

    private static bool ValidKey(string key)
    {
        if (key.Length == 0 || key.Contains('\\') || key.Contains(':') || key.Contains('\0') || key.IndexOfAny(['<','>','"','|','?','*']) >= 0) return false;
        var segments = key.Split('/');
        return segments.Length >= 2 && segments.All(p => p.Length > 0 && p != "." && p != ".." &&
            p == p.TrimEnd(' ', '.') && p.IndexOfAny(Path.GetInvalidFileNameChars()) < 0);
    }

    private static string ArchivePath(BackupJob job, string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name != Path.GetFileName(name) || name.Contains('\\') ||
            name.Contains(':') || !name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Invalid backup archive name");
        return Path.Combine(JobFolder(job), name);
    }

    // Reject links/junctions instead of chasing paths that may lead into the destination
    // or outside the selected source. Check each existing ancestor as well as the object.
    private static void RejectLinks(string path)
    {
        var full = Path.GetFullPath(path);
        for (string? p = full; p != null; p = Path.GetDirectoryName(p))
        {
            if (File.Exists(p) || Directory.Exists(p))
            {
                if ((File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("A linked folder or file cannot be used for a backup");
            }
        }
    }

    private static string SourceFor(PlannedCopy item, BackupPlan plan)
    {
        if (!ValidKey(item.Key)) throw new InvalidDataException("Invalid backup entry");
        var slash = item.Key.IndexOf('/');
        if (!plan.Tags.TryGetValue(item.Key[..slash], out var root)) throw new InvalidDataException("Unknown source");
        var full = Path.GetFullPath(item.SourcePath);
        var expected = Path.GetFullPath(Path.Combine(root, item.Key[(slash + 1)..].Replace('/', Path.DirectorySeparatorChar)));
        if (!string.Equals(full, expected, StringComparison.OrdinalIgnoreCase) || !full.StartsWith(WithSeparator(root), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Entry escapes selected source");
        RejectLinks(full);
        return full;
    }

    private static string HashCopy(Stream from, Stream? to, long expected, CancellationToken ct)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var block = new byte[1 << 20];
        long total = 0;
        int n;
        while ((n = from.Read(block)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            total += n;
            if (total > expected) throw new InvalidDataException("File size changed");
            sha.AppendData(block, 0, n);
            to?.Write(block, 0, n);
        }
        if (total != expected) throw new InvalidDataException("File size changed");
        return Convert.ToHexString(sha.GetHashAndReset());
    }

    private static BackupResult RunArchive(BackupJob job, BackupPlan plan, CancellationToken ct, Action<int,int>? progress)
    {
        string? temp = null;
        var failed = new List<string>(plan.Problems);
        var copied = 0;
        long bytes = 0;
        try
        {
            var folder = JobFolder(job);
            RejectLinks(job.Destination); RejectLinks(folder);
            foreach (var source in job.Sources) RejectLinks(source);
            var expectedTags = Tags(job.Sources);
            if (plan.Tags.Count != expectedTags.Count || plan.Tags.Any(x => !expectedTags.TryGetValue(x.Key, out var value) ||
                !string.Equals(Path.GetFullPath(value), Path.GetFullPath(x.Value), StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("Source list changed");
            Directory.CreateDirectory(folder);
            // Do not assume savings: reserve the source size, ZIP metadata and a safety margin.
            try
            {
                var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!);
                if (drive.AvailableFreeSpace < plan.Bytes + (100L << 20) + plan.ToCopy.Count * 1024L)
                    return new(false, 0, 0, [], 0, [], L.T("جای خالی مقصد کافی نیست.", "Not enough free space at the destination."));
            }
            catch (Exception ex) when (ex is IOException or ArgumentException) { }
            var manifest = new BackupManifest { Version = 2, JobId = job.Id, Sources = new(plan.Tags) };
            temp = Path.Combine(folder, $".shabpa-{Guid.NewGuid():N}.part");
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            using (var zip = new ZipArchive(file, ZipArchiveMode.Create))
            {
                foreach (var item in plan.ToCopy)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        var source = SourceFor(item, plan);
                        if (manifest.Files.Keys.Contains(item.Key, StringComparer.OrdinalIgnoreCase)) throw new InvalidDataException("Duplicate archive entry");
                        var before = File.GetLastWriteTimeUtc(source);
                        using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
                        if (input.Length != item.Size || before.Ticks != item.ModifiedUtcTicks) throw new InvalidDataException("Source changed during backup");
                        var entry = zip.CreateEntry(item.Key, CompressionLevel.Optimal);
                        var local = before.ToLocalTime();
                        if (local.Year >= 1980 && local.Year <= 2107) entry.LastWriteTime = new DateTimeOffset(local);
                        string hash;
                        using (var output = entry.Open()) hash = HashCopy(input, output, item.Size, ct);
                        if (File.GetLastWriteTimeUtc(source) != before) throw new InvalidDataException("Source changed during backup");
                        RejectLinks(source);
                        manifest.Files.Add(item.Key, new ManifestEntry { Size = item.Size, ModifiedUtcTicks = item.ModifiedUtcTicks, Sha256 = hash });
                        copied++; bytes += item.Size;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
                    {
                        failed.Add(item.SourcePath);
                        Log.Write($"ZIP backup file: {ex.GetType().Name}");
                    }
                    progress?.Invoke(copied + failed.Count, plan.ToCopy.Count);
                    if (failed.Count > 0) break;
                }
                if (failed.Count > 0)
                    return new(false, 0, 0, failed, 0, [], L.T("نسخهٔ ناقص ذخیره نشد؛ نسخه‌های قبلی محفوظ‌اند.", "An incomplete ZIP was not kept; earlier backups are safe."));
                var manifestEntry = zip.CreateEntry(ZipManifest, CompressionLevel.Optimal);
                using var outputManifest = manifestEntry.Open();
                JsonSerializer.Serialize(outputManifest, manifest, Json);
            }
            ct.ThrowIfCancellationRequested();
            var verified = job.VerifyAfter ? VerifyArchivePath(temp, job.Id, ct) : new VerifyResult(0, [], []);
            if (!verified.Ok) return new(false, 0, 0, [], verified.Checked, [.. verified.Missing, .. verified.Mismatched],
                L.T("نسخهٔ ناقص ذخیره نشد.", "The failed archive was not kept."));
            var length = new FileInfo(temp).Length;
            var stem = ArchiveStem(job, DateTime.Now);
            string name;
            for (int suffix = 1; ; suffix++)
            {
                ct.ThrowIfCancellationRequested();
                name = stem + (suffix == 1 ? "" : $"_{suffix}") + ".zip";
                var target = ArchivePath(job, name);
                RejectLinks(folder);
                try { File.Move(temp, target, overwrite: false); break; }
                catch (IOException) when (File.Exists(target) || Directory.Exists(target)) { }
            }
            temp = null;
            job.LatestArchive = name;
            return new(true, copied, bytes, [], verified.Checked, [],
                L.T($"{name} · اندازه ZIP: {Fa.Bytes(length)}", $"{name} · ZIP size: {Fa.Bytes(length)}"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return new(false, 0, 0, failed, 0, [], L.T("ساخت ZIP کامل نشد؛ نسخه‌های قبلی محفوظ‌اند.", "The ZIP could not be completed; previous backups are safe."));
        }
        finally
        {
            if (temp != null) try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static BackupManifest ReadArchiveManifest(ZipArchive zip, Guid jobId)
    {
        var entries = zip.Entries.Where(e => e.FullName == ZipManifest).ToList();
        if (entries.Count != 1 || entries[0].Length > MaxManifestBytes) throw new InvalidDataException("Backup manifest missing or too large");
        using var stream = entries[0].Open();
        var manifest = JsonSerializer.Deserialize<BackupManifest>(stream, Json) ?? throw new InvalidDataException("Invalid manifest");
        if (manifest.Version != 2 || manifest.JobId != jobId || manifest.Files == null ||
            manifest.Files.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() != manifest.Files.Count ||
            manifest.Files.Any(x => !ValidKey(x.Key) || x.Value == null || x.Value.Size < 0 || x.Value.Sha256?.Length != 64 || !x.Value.Sha256.All(Uri.IsHexDigit)))
            throw new InvalidDataException("Invalid archive manifest");
        return manifest;
    }

    private static VerifyResult VerifyArchivePath(string path, Guid jobId, CancellationToken ct, HashSet<string>? only = null)
    {
        try
        {
            RejectLinks(path);
            using var zip = ZipFile.OpenRead(path);
            var manifest = ReadArchiveManifest(zip, jobId);
            var missing = new List<string>(); var bad = new List<string>(); var count = 0;
            var groups = zip.Entries.GroupBy(e => e.FullName, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.OrdinalIgnoreCase);
            var expected = new HashSet<string>(manifest.Files.Keys, StringComparer.OrdinalIgnoreCase) { ZipManifest };
            bad.AddRange(groups.Keys.Where(k => !expected.Contains(k)));
            foreach (var (key, file) in manifest.Files)
            {
                ct.ThrowIfCancellationRequested();
                if (only != null && !only.Contains(key)) continue;
                if (!groups.TryGetValue(key, out var list)) { missing.Add(key); continue; }
                count++;
                if (list.Length != 1 || list[0].Length != file.Size) { bad.Add(key); continue; }
                try
                {
                    using var stream = list[0].Open();
                    if (!HashCopy(stream, null, file.Size, ct).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase)) bad.Add(key);
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException) { bad.Add(key); }
            }
            return new(count, missing, bad);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        { return new(0, [], [Path.GetFileName(path)]); }
    }

    internal static VerifyResult VerifyArchive(BackupJob job, string name, CancellationToken ct = default, HashSet<string>? only = null)
    {
        try
        {
            var path = ArchivePath(job, name);
            return File.Exists(path) ? VerifyArchivePath(path, job.Id, ct, only) : new(0, [name], []);
        }
        catch (InvalidDataException) { return new(0, [], [name]); }
    }

    private static List<RestoreItem> PlanArchiveRestore(BackupJob job, string name, string targetFolder, Func<string,bool>? include)
    {
        try
        {
            var path = ArchivePath(job, name);
            RejectLinks(path);
            using var zip = ZipFile.OpenRead(path);
            var manifest = ReadArchiveManifest(zip, job.Id);
            var root = WithSeparator(targetFolder);
            return manifest.Files.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase)
                .Where(x => include == null || include(x.Key)).Select(x =>
                {
                    var target = Path.GetFullPath(Path.Combine(root, x.Key.Replace('/', Path.DirectorySeparatorChar)));
                    if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Restore path escapes target");
                    return new RestoreItem(x.Key, target, x.Value.Size, File.Exists(target) || Directory.Exists(target)) { ArchiveName = name };
                }).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException) { return []; }
    }

    private static (int restored, IReadOnlyList<string> failed) RestoreArchive(BackupJob job, IReadOnlyList<RestoreItem> items, CancellationToken ct)
    {
        var failed = new List<string>(); int restored = 0;
        foreach (var group in items.GroupBy(item => item.ArchiveName))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var path = ArchivePath(job, group.Key ?? "");
                RejectLinks(path);
                using var zip = ZipFile.OpenRead(path);
                var manifest = ReadArchiveManifest(zip, job.Id);
                var entries = zip.Entries.GroupBy(e => e.FullName, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.OrdinalIgnoreCase);
                foreach (var item in group)
                {
                    ct.ThrowIfCancellationRequested();
                    string? temp = null;
                    try
                    {
                        if (!manifest.Files.TryGetValue(item.Key, out var file) || file.Size != item.Size) throw new InvalidDataException("Snapshot changed");
                        if (!entries.TryGetValue(item.Key, out var matches) || matches.Length != 1 || matches[0].Length != file.Size) throw new InvalidDataException("Invalid archive entry");
                        var target = Path.GetFullPath(item.TargetPath);
                        var dir = Path.GetDirectoryName(target)!;
                        RejectLinks(dir);
                        Directory.CreateDirectory(dir);
                        temp = Path.Combine(dir, $".shabpa-restore-{Guid.NewGuid():N}.part");
                        string hash;
                        using (var input = matches[0].Open())
                        using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                            hash = HashCopy(input, output, file.Size, ct);
                        if (!hash.Equals(file.Sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Backup hash mismatch");
                        ct.ThrowIfCancellationRequested();
                        RejectLinks(dir);
                        for (;;)
                        {
                            var candidate = File.Exists(target) || Directory.Exists(target) ? FreeName(target) : target;
                            try
                            {
                                File.Move(temp!, candidate, overwrite: false); temp = null;
                                try { File.SetLastWriteTimeUtc(candidate, new DateTime(file.ModifiedUtcTicks, DateTimeKind.Utc)); }
                                catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException) { }
                                break;
                            }
                            catch (IOException) when (File.Exists(candidate) || Directory.Exists(candidate)) { }
                        }
                        restored++;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
                    { failed.Add(item.Key); }
                    finally { if (temp != null) try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
            { failed.AddRange(group.Select(i => i.Key)); }
        }
        return (restored, failed);
    }
}
