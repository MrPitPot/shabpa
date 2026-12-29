using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Shabpa.Persistence;

namespace Shabpa.Core;

internal sealed record RecoveryCandidate(string StateFile, string? Snapshot, AppState State, DateTime Written, string Identity, string Fingerprint);

public sealed partial class Store
{
    internal bool RecoveryNeeded { get; private set; }

    internal static AppState? TryReadState(string path)
    {
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length > 64L * 1024 * 1024) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.EnumerateObject().Any()) return null;
            var state = doc.RootElement.Deserialize<AppState>(Json);
            if (state is null || state.Settings is null || state.Rewards is null || state.Cloud is null ||
                state.Macros is null || state.Queue is null || state.Tasks is null || state.GameHistory is null ||
                state.Settings.Birthday is null || state.Rewards.Owned is null || state.Rewards.Claimed is null ||
                state.Rewards.Counters is null || state.Rewards.Worn is null) return null;
            return state;
        }
        catch { return null; }
    }

    internal static string Identity(AppState state)
    {
        // Device link identifies the same Telegram-linked local wallet, when present.
        // Never display credentials or identifiers in the recovery chooser.
        var id = !string.IsNullOrWhiteSpace(state.Settings.BotDeviceId) ? "bot:" + state.Settings.BotDeviceId
            : !string.IsNullOrWhiteSpace(state.Cloud.Token) ? "cloud:" + state.Cloud.Token : "";
        return id.Length == 0 ? "local" : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id)));
    }

    internal static bool Meaningful(AppState state)
    {
        var r = state.Rewards;
        var s = state.Settings;
        // A newly linked account by itself is not a blank file: require explicit
        // recovery rather than replacing that identity or its balance silently.
        return r.TotalFeathers != 0 || r.Feathers != 0 || r.Owned.Count > 0 || r.Claimed.Count > 0 ||
            r.Counters.Count > 0 || !string.IsNullOrWhiteSpace(s.Birthday.Name) || s.Birthday.HasDate ||
            Identity(state) != "local" || state.Queue.Count > 0 || state.Macros.Count > 0 ||
            state.GameHistory.Count > 0 || state.Tasks.Count > 0 || state.Energy?.Count > 0 ||
            state.FocusLog?.Count > 0 || state.Backups?.Count > 0 || state.Profiles?.Count > 0 ||
            state.NetLimits?.Count > 0 || state.DownloadPlans?.Count > 0 || s.Tariff != new Settings().Tariff ||
            s.Language != "fa" || s.Theme != Palette.Default || s.LowMemory || s.StartMinimized ||
            state.ActiveRule is not null || state.WakeSchedules?.Count > 0 || CustomPreferences(s);
    }

    private static bool CustomPreferences(Settings settings)
    {
        try
        {
            using var actual = JsonDocument.Parse(JsonSerializer.Serialize(settings,Json));
            using var defaults = JsonDocument.Parse(JsonSerializer.Serialize(new Settings(),Json));
            // Startup-only ephemeral values are not proof of an established profile.
            var ignored = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                { "Support", "WindowPlacement", "TourStatus", "TrayNoticeShown", "AnnouncedVersion", "LastUpdateSource", "HalloweenSeenYear", "ProfilesSeeded", "LaunchersScanned", "Launchers", "DesktopBoofiOffered", "BudgetWarned" };
            return actual.RootElement.EnumerateObject().Any(p => !ignored.Contains(p.Name) &&
                defaults.RootElement.TryGetProperty(p.Name,out var old) && p.Value.GetRawText() != old.GetRawText());
        }
        catch { return false; }
    }

    internal IReadOnlyList<RecoveryCandidate> RecoveryCandidates()
    {
        var results = new List<RecoveryCandidate>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenBundles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string file, string? snapshot = null)
        {
            try
            {
                if (!File.Exists(file) || (File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) return;
                var state = TryReadState(file);
                if (state is null || !Meaningful(state)) return;
                using var input = File.OpenRead(file);
                string hash = Convert.ToHexString(SHA256.HashData(input));
                if (snapshot != null)
                {
                    using var manifest = File.OpenRead(Path.Combine(snapshot,ProfileCheckpoint.Manifest));
                    if (!seenBundles.Add(Convert.ToHexString(SHA256.HashData(manifest)))) return;
                    seen.Add(hash);
                }
                else if (!seen.Add(hash)) return;
                results.Add(new(file, snapshot, state, File.GetLastWriteTime(file), Identity(state), hash));
            }
            catch { }
        }
        void AddLegacy(string dir)
        {
            try
            {
                if (!Directory.Exists(dir) || (File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) return;
                foreach (var file in Directory.GetFiles(dir, "state-*.json").OrderByDescending(x=>x, StringComparer.Ordinal).Take(100)) Add(file);
            }
            catch { }
        }
        try
        {
            if (Directory.Exists(_recovery))
                foreach (var snapshot in Directory.GetDirectories(_recovery, "snapshot-*").OrderByDescending(x=>x, StringComparer.Ordinal).Take(100))
                    if (ProfileCheckpoint.Validate(snapshot, complete:false) is { } keys)
                    {
                        Add(Path.Combine(snapshot,"state.json"),snapshot);
                        foreach (var key in keys.Where(k=>k=="state.json.bak" || k.StartsWith("backups/",StringComparison.Ordinal)))
                            if (ProfileCheckpoint.VerifyEntry(snapshot,key)) Add(Path.Combine(snapshot,key.Replace('/',Path.DirectorySeparatorChar)));
                    }
        }
        catch { }
        Add(_file + ".bak");
        AddLegacy(Path.Combine(Folder, "backups"));
        // A prior user-authorized preservation folder was intentionally stored outside AppData.
        // No other profiles or disks are scanned. These raw legacy copies are offered as state-only.
        if (string.Equals(Folder, ProfileCheckpoint.NormalProfile, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var manual = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Shabpa-Recovery");
                if (Directory.Exists(manual) && (File.GetAttributes(manual) & FileAttributes.ReparsePoint) == 0)
                    foreach (var dir in Directory.GetDirectories(manual,"manual-preserve-*").Take(20))
                    {
                        if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) continue;
                        Add(Path.Combine(dir,"state.json")); AddLegacy(Path.Combine(dir,"backups"));
                    }
            }
            catch { }
        }
        return results.OrderByDescending(c=>c.Written).ToList();
    }

    /// <summary>After the app's normal writers are stopped, capture the whole local profile as an immutable checkpoint.</summary>
    internal bool Checkpoint()
    {
        if (ReadOnly || TryReadState(_file) is not { } current || !Meaningful(current)) return false;
        return ProfileCheckpoint.Capture(Folder,_recovery) != null;
    }

    internal bool RestoreProfile(RecoveryCandidate candidate, bool explicitChoice = false)
    {
        if (ReadOnly) return false;
        try
        {
            using (var read = File.OpenRead(candidate.StateFile))
                if (!string.Equals(Convert.ToHexString(SHA256.HashData(read)),candidate.Fingerprint,StringComparison.OrdinalIgnoreCase)) return false;
            var selected = TryReadState(candidate.StateFile);
            if (selected is null || !Meaningful(selected) || Identity(selected) != candidate.Identity) return false;
            var current = TryReadState(_file);
            // A different linked profile can never be selected automatically. An explicit
            // state-only choice leaves the existing local history files untouched.
            if (!explicitChoice && current is not null && Meaningful(current) && Identity(current) != candidate.Identity)
                return false;
            IReadOnlyList<string>? files = null;
            if (candidate.Snapshot is { } snapshot && (files = ProfileCheckpoint.Validate(snapshot,complete:true)) is null) return false;
            var prior = ProfileCheckpoint.Capture(Folder,_recovery);
            if ((File.Exists(_file) || File.Exists(Path.Combine(Folder,"games.json")) || File.Exists(Path.Combine(Folder,"usage.json"))) && prior is null) return false;
            // Do not push an historical balance back into a server. The account flow reconciles
            // only verified authority. Restore this one snapshot, never the maximum or sum of balances.
            selected.LocalRecoveryPending = true;
            if (current is not null && Identity(current) == candidate.Identity)
            {
                // Keep current credentials and successful take identifiers to avoid replay.
                selected.Cloud = current.Cloud;
                selected.Settings.BotDeviceId = current.Settings.BotDeviceId;
                selected.Settings.BotSecretProtected = current.Settings.BotSecretProtected;
                selected.Settings.BotEnabled = current.Settings.BotEnabled;
                foreach (var (take,id) in current.Rewards.BotTakes) selected.Rewards.BotTakes.TryAdd(take,id);
            }
            else
            {
                // The user can link again; the checkpoint itself preserves the old local state.
                selected.Cloud = new CloudState();
                selected.Settings.BotEnabled = false;
                selected.Settings.BotSecretProtected = "";
                selected.Rewards.BotTakes.Clear();
                if (selected.Settings.Support is { } support) { support.AdminKeyProtected = ""; support.AdminEndpoint = ""; }
            }
            // Never reactivate historical automatic shutdown/download/power commands on restore.
            selected.ActiveRule = null;
            selected.Queue = [];
            selected.WakeSchedules = [];
            selected.DownloadPlans = [];
            selected.Settings.Overnight = new NightSettings();
            if (selected.Settings.Comfort is { } comfort) { comfort.PendingVolume = null; comfort.PendingPowerPlan = ""; }
            foreach (var backup in selected.Backups ?? []) backup.Enabled = false;
            foreach (var trigger in selected.Triggers ?? []) trigger.Enabled = false;
            var changed = new List<string>();
            try
            {
                if (files is not null)
                {
                    // Whole verified checkpoint. Recover matching history, not another candidate's.
                    var keys = files.Where(k=>k=="games.json" || k=="usage.json" || k.StartsWith("games-series/",StringComparison.Ordinal)).ToList();
                    if (current is not null && Meaningful(current) && Identity(current) != candidate.Identity)
                        foreach (var missing in new[] {"games.json","usage.json"}.Where(k=>!keys.Contains(k))) keys.Add(missing);
                    foreach (var key in keys)
                    {
                        var path = Path.Combine(Folder,key.Replace('/',Path.DirectorySeparatorChar));
                        var original = Path.Combine(candidate.Snapshot!,key.Replace('/',Path.DirectorySeparatorChar));
                        var bytes = File.Exists(original) ? File.ReadAllBytes(original) :
                            Encoding.UTF8.GetBytes(key == "games.json" ? "{\"Version\":1,\"Games\":[]}" : "[]");
                        AtomicFile(path,bytes);
                        changed.Add(key);
                    }
                }
                WriteAtomic(JsonSerializer.Serialize(selected,Json));
            }
            catch
            {
                // A failed restore cannot leave the live history half replaced.
                // The original immutable checkpoint remains available even if disk
                // failure also prevents an immediate rollback.
                foreach (var key in changed)
                    try
                    {
                        var path = Path.Combine(Folder,key.Replace('/',Path.DirectorySeparatorChar));
                        var old = prior is null ? null : Path.Combine(prior,key.Replace('/',Path.DirectorySeparatorChar));
                        if (old is not null && File.Exists(old)) AtomicFile(path,File.ReadAllBytes(old));
                        else if (File.Exists(path)) File.Delete(path); // only a new file from this failed restore
                    }
                    catch { }
                throw;
            }
            State = selected;
            FreshInstall = false;
            RecoveryNeeded = false;
            return true;
        }
        catch (Exception ex) { Log.Write($"local recovery failed: {ex.GetType().Name}"); return false; }
    }

    internal static void AtomicFile(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            { stream.Write(bytes); stream.Flush(true); }
            File.Move(tmp,path,true);
        }
        finally { if (File.Exists(tmp)) try { File.Delete(tmp); } catch { } }
    }
}
