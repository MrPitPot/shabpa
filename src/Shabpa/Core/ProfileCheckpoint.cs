using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;

namespace Shabpa.Persistence;

/// <summary>Version-neutral, local-only checkpoint format shared with the .NET Framework installer.
/// No registry changes or cloud calls. The manifest commits only complete byte-for-byte copies.</summary>
internal static class ProfileCheckpoint
{
    internal const string Manifest = "checksums.sha256";
    internal const string RecoveryDirectory = "Shabpa-Recovery-v1";
    internal static string NormalProfile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Shabpa");
    internal static string RecoveryRoot(string profile, bool custom = false) => custom
        ? Path.Combine(profile, "recovery-v1")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), RecoveryDirectory);

    private const long MaxFile = 64L * 1024 * 1024;
    private const long MaxTotal = 512L * 1024 * 1024;
    private static readonly string[] Roots = { "state.json", "games.json", "usage.json" };

    internal static bool Allowed(string key)
    {
        if (Roots.Contains(key, StringComparer.Ordinal) || key == "state.json.bak") return true;
        if (key.StartsWith("backups/state-", StringComparison.Ordinal) && key.EndsWith(".json", StringComparison.Ordinal))
        {
            var date = key.Substring("backups/state-".Length, key.Length - "backups/state-".Length - 5);
            return date.Length == 8 && date.All(c => c >= '0' && c <= '9');
        }
        if (!key.StartsWith("games-series/", StringComparison.Ordinal) || !key.EndsWith(".json", StringComparison.Ordinal)) return false;
        var name = key.Substring("games-series/".Length);
        return name.Length <= 200 && name.Length > 5 && name.Substring(0, name.Length - 5).All(c => char.IsLetterOrDigit(c) || c == '-');
    }

    private static void RejectLink(string path)
    {
        if ((File.Exists(path) || Directory.Exists(path)) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Linked profile files are not copied");
    }

    private static string Hash(Stream stream)
    {
        using var sha = SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
    }

    private static string HashFile(string path)
    {
        RejectLink(path);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > MaxFile) throw new IOException("Recovery file too large");
        return Hash(stream);
    }

    internal static string? Capture(string profile, string recovery)
    {
        // Only a profile with state is a recovery candidate. Invalid JSON will be rejected
        // by the app's typed validator; the installer never replaces an existing snapshot.
        if (!Roots.Any(name => File.Exists(Path.Combine(profile,name)))) return null;
        string? pending = null;
        try
        {
            RejectLink(profile); RejectLink(recovery);
            Directory.CreateDirectory(recovery);
            var files = new List<string>(Roots.Where(name => File.Exists(Path.Combine(profile, name))));
            if (File.Exists(Path.Combine(profile,"state.json.bak"))) files.Add("state.json.bak");
            var legacy = Path.Combine(profile,"backups");
            if (Directory.Exists(legacy))
            {
                RejectLink(legacy);
                files.AddRange(Directory.GetFiles(legacy,"state-*.json").OrderByDescending(x=>x,StringComparer.Ordinal).Take(100)
                    .Select(x=>"backups/"+Path.GetFileName(x)).Where(Allowed));
            }
            var series = Path.Combine(profile, "games-series");
            if (Directory.Exists(series))
            {
                RejectLink(series);
                files.AddRange(Directory.GetFiles(series, "*.json").Take(1201).Select(name => "games-series/" + Path.GetFileName(name)).Where(Allowed));
                if (files.Count > 1305) throw new IOException("Too many recovery files");
            }
            pending = Path.Combine(recovery, ".pending-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(pending);
            var lines = new List<string>(); long total = 0;
            foreach (var key in files.OrderBy(k => k, StringComparer.Ordinal))
            {
                var source = Path.Combine(profile, key.Replace('/', Path.DirectorySeparatorChar));
                var target = Path.Combine(pending, key.Replace('/', Path.DirectorySeparatorChar));
                RejectLink(source);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (input.Length > MaxFile || (total += input.Length) > MaxTotal) throw new IOException("Recovery profile too large");
                    using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    input.CopyTo(output);
                    output.Flush(true);
                }
                try { File.SetLastWriteTimeUtc(target, File.GetLastWriteTimeUtc(source)); } catch (IOException) { }
                lines.Add(HashFile(target) + "  " + key);
            }
            // Immutable, unique snapshots. Skip exact copies instead of erasing prior recovery data.
            var manifestText = string.Join("\n", lines) + "\n";
            var previous = Directory.GetDirectories(recovery, "snapshot-*").OrderByDescending(x => x, StringComparer.Ordinal).FirstOrDefault();
            if (previous != null && File.Exists(Path.Combine(previous, Manifest)) &&
                File.ReadAllText(Path.Combine(previous, Manifest)) == manifestText && Validate(previous, complete: true) != null)
                return previous;
            File.WriteAllText(Path.Combine(pending, Manifest), manifestText);
            if (Validate(pending, complete: true) == null) throw new IOException("Cannot verify recovery snapshot");
            var directory = Path.Combine(recovery, "snapshot-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfff", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N"));
            Directory.Move(pending, directory);
            pending = null;
            return directory;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is System.Security.SecurityException) { return null; }
        finally { if (pending != null) try { Directory.Delete(pending, true); } catch { } }
    }

    internal static IReadOnlyList<string>? Validate(string folder, bool complete)
    {
        try
        {
            RejectLink(folder);
            var manifest = Path.Combine(folder, Manifest);
            RejectLink(manifest);
            if (!File.Exists(manifest) || new FileInfo(manifest).Length > 256 * 1024) return null;
            var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in File.ReadAllLines(manifest))
            {
                if (line.Length < 67 || line.Substring(64,2) != "  ") return null;
                var hash = line.Substring(0,64);
                var key = line.Substring(66);
                if (!Allowed(key) || !result.Add(key) || !hash.All(Uri.IsHexDigit)) return null;
                if (complete || key == "state.json")
                {
                    var path = Path.Combine(folder, key.Replace('/', Path.DirectorySeparatorChar));
                    if (key.StartsWith("games-series/", StringComparison.Ordinal)) RejectLink(Path.Combine(folder, "games-series"));
                    if (key.StartsWith("backups/", StringComparison.Ordinal)) RejectLink(Path.Combine(folder,"backups"));
                    if (!string.Equals(HashFile(path), hash, StringComparison.OrdinalIgnoreCase)) return null;
                }
            }
            return result.Count > 0 ? result.ToList() : null;
        }
        catch { return null; }
    }

    internal static bool VerifyEntry(string folder,string key)
    {
        if (!Allowed(key)) return false;
        try
        {
            var path = Path.Combine(folder,key.Replace('/',Path.DirectorySeparatorChar));
            if (key.StartsWith("backups/",StringComparison.Ordinal)) RejectLink(Path.Combine(folder,"backups"));
            var digest = HashFile(path);
            var expected = digest + "  " + key;
            return File.ReadAllLines(Path.Combine(folder,Manifest)).Count(line=>line == expected) == 1;
        }
        catch { return false; }
    }

    // Before program-file replacement, keep the current user's local profile, not
    // other Windows accounts or arbitrary directories under Program Files.
    internal static string? CaptureForInstaller(string? overrideProfile = null)
    {
        var custom = !string.IsNullOrWhiteSpace(overrideProfile);
        var profile = custom ? overrideProfile! : NormalProfile;
        return Capture(profile, RecoveryRoot(profile, custom));
    }
}
