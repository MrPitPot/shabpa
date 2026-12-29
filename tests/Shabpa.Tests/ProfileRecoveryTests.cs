using System.IO;
using System.Text.Json;
using Shabpa.Core;
using Shabpa.Persistence;

namespace Shabpa.Tests;

public class ProfileRecoveryTests
{
    private sealed class Tree : IDisposable
    {
        public string Folder { get; } = Path.Combine(Path.GetTempPath(),"shabpa-profile-" + Guid.NewGuid().ToString("N"));
        public Tree() => Directory.CreateDirectory(Folder);
        public string Put(string name,string text)
        {
            var path=Path.Combine(Folder,name); Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path,text); return path;
        }
        public void Dispose() => Directory.Delete(Folder,true);
    }
    private static AppState State(int feathers,string id="") => new()
    {
        Settings=new Settings { BotDeviceId=id, Birthday=new BirthdaySettings { Name="My profile", Month=5, Day=3 } },
        Rewards=new RewardsState { Feathers=feathers,TotalFeathers=feathers,Owned=["old-outfit"],Claimed=["old-claim"] },
        GameHistory=[new GameLogEntry { Game="Game",Minutes=90 }]
    };
    private static string Text(AppState state) => JsonSerializer.Serialize(state);
    private static string NumberState(int feathers,string id="") => Text(State(feathers,id));

    [Fact]
    public void Valid_old_daily_state_is_not_rotated_away_or_overwritten_when_blank_downgrade_occurs()
    {
        using var tree=new Tree();
        var old=tree.Put("backups/state-20261223.json",NumberState(1800));
        var oldBytes=File.ReadAllBytes(old);
        tree.Put("state.json","{}");
        var store=new Store(tree.Folder); store.Load();
        Assert.Equal(1800,store.State.Rewards.TotalFeathers);
        Assert.True(store.State.LocalRecoveryPending);
        Assert.Equal(oldBytes,File.ReadAllBytes(old));
        Assert.False(store.FreshInstall);
    }

    [Fact]
    public void Nonempty_current_profile_never_auto_applies_older_bigger_wallet_but_can_be_explicitly_recovered()
    {
        using var tree=new Tree();
        tree.Put("backups/state-20261223.json",NumberState(1800,"old-device"));
        tree.Put("state.json",NumberState(800,"current-device"));
        tree.Put("usage.json","[]");
        var store=new Store(tree.Folder);store.Load();
        Assert.Equal(800,store.State.Rewards.Feathers);
        var choice=store.RecoveryCandidates().Single(c=>c.State.Rewards.TotalFeathers==1800);
        Assert.False(store.RestoreProfile(choice)); // mismatched identity cannot be automatic
        Assert.True(store.RestoreProfile(choice,explicitChoice:true));
        Assert.Equal(1800,store.State.Rewards.Feathers); // one chosen snapshot, not 1800+800
        Assert.False(store.State.Settings.BotEnabled);
        Assert.True(store.State.LocalRecoveryPending);
        Assert.Equal("[]",File.ReadAllText(Path.Combine(tree.Folder,"usage.json")));
        Assert.Contains(store.RecoveryCandidates(),c=>c.State.Rewards.TotalFeathers==800);
    }

    [Fact]
    public void Missing_profile_with_multiple_linked_identities_waits_for_selection()
    {
        using var tree=new Tree();
        tree.Put("backups/state-20261223.json",NumberState(1800,"a"));
        tree.Put("backups/state-20261224.json",NumberState(800,"b"));
        var store=new Store(tree.Folder);store.Load();
        Assert.True(store.RecoveryNeeded);
        Assert.False(File.Exists(Path.Combine(tree.Folder,"state.json")));
        Assert.Equal(2,store.RecoveryCandidates().Count);
    }

    [Fact]
    public void Verified_snapshots_keep_matching_game_usage_and_series_and_never_overwrite_an_earlier_copy()
    {
        using var tree=new Tree();
        tree.Put("state.json",NumberState(1800));
        tree.Put("games.json","{\"Version\":1,\"Games\":[]}");
        tree.Put("usage.json","[]");
        tree.Put("games-series/session-one.json","{\"Series\":{}}");
        var root=ProfileCheckpoint.RecoveryRoot(tree.Folder,true);
        var a=ProfileCheckpoint.Capture(tree.Folder,root);
        Assert.NotNull(a); Assert.Equal(4,ProfileCheckpoint.Validate(a!,true)!.Count);
        Assert.Equal(a,ProfileCheckpoint.Capture(tree.Folder,root));
        tree.Put("state.json",NumberState(800));
        var b=ProfileCheckpoint.Capture(tree.Folder,root);
        Assert.NotEqual(a,b); Assert.Equal(1800,Store.TryReadState(Path.Combine(a!,"state.json"))!.Rewards.Feathers);
        tree.Put("games.json","new game history");
        var store=new Store(tree.Folder);store.Load();
        var choice=store.RecoveryCandidates().Single(c=>c.Snapshot==a);
        Assert.True(store.RestoreProfile(choice,explicitChoice:true));
        Assert.Equal("{\"Version\":1,\"Games\":[]}",File.ReadAllText(Path.Combine(tree.Folder,"games.json")));
        Assert.Equal(1800,store.State.Rewards.Feathers);
        Assert.True(store.State.LocalRecoveryPending);
    }

    [Fact]
    public void Damaged_snapshot_or_changed_selected_file_cannot_be_applied()
    {
        using var tree=new Tree();
        tree.Put("state.json",NumberState(1800));
        tree.Put("usage.json","[]");
        var root=ProfileCheckpoint.RecoveryRoot(tree.Folder,true);
        var snapshot=ProfileCheckpoint.Capture(tree.Folder,root)!;
        tree.Put("state.json",NumberState(800));
        var store=new Store(tree.Folder);store.Load();
        var selected=store.RecoveryCandidates().Single(c=>c.Snapshot==snapshot);
        File.WriteAllText(Path.Combine(snapshot,"usage.json"),"tampered");
        Assert.Null(ProfileCheckpoint.Validate(snapshot,true));
        Assert.False(store.RestoreProfile(selected,true));
        Assert.Equal(800,store.State.Rewards.Feathers);
        var path=tree.Put("backups/state-20261223.json",NumberState(1100));
        var old=store.RecoveryCandidates().Single(c=>c.StateFile==path);
        File.WriteAllText(path,NumberState(9000));
        Assert.False(store.RestoreProfile(old,true));
        Assert.Equal(800,store.State.Rewards.Feathers);
    }

    [Fact]
    public void Checkpoint_manifest_cannot_escape_profile_folder()
    {
        using var tree=new Tree();
        tree.Put("state.json",NumberState(100));
        var root=ProfileCheckpoint.RecoveryRoot(tree.Folder,true);
        var snapshot=ProfileCheckpoint.Capture(tree.Folder,root)!;
        File.AppendAllText(Path.Combine(snapshot,ProfileCheckpoint.Manifest),new string('a',64)+"  ../outside.json\n");
        Assert.Null(ProfileCheckpoint.Validate(snapshot,true));
        Assert.Null(ProfileCheckpoint.Validate(snapshot,false));
    }

    [Fact]
    public void Read_only_profile_never_restores_or_creates_checkpoint()
    {
        using var tree=new Tree();
        tree.Put("backups/state-20261223.json",NumberState(1800));
        var store=new Store(tree.Folder) { ReadOnly=true };store.Load();
        Assert.False(File.Exists(Path.Combine(tree.Folder,"state.json")));
        Assert.False(store.Checkpoint());
        Assert.False(Directory.Exists(ProfileCheckpoint.RecoveryRoot(tree.Folder,true)));
    }

    [Fact]
    public void Installer_checkpoint_archives_daily_copies_even_if_canonical_profile_is_newer_and_smaller()
    {
        using var tree=new Tree();
        var legacy=tree.Put("backups/state-20261223.json",NumberState(1800));
        tree.Put("state.json",NumberState(800));
        var root=ProfileCheckpoint.RecoveryRoot(tree.Folder,true);
        var snapshot=ProfileCheckpoint.Capture(tree.Folder,root)!;
        Assert.True(ProfileCheckpoint.VerifyEntry(snapshot,"backups/state-20261223.json"));
        File.Delete(legacy); // simulate older version removing its internal history
        var store=new Store(tree.Folder);store.Load();
        Assert.Equal(800,store.State.Rewards.Feathers);
        var old=store.RecoveryCandidates().Single(c=>c.State.Rewards.Feathers==1800);
        Assert.Null(old.Snapshot); // daily state never claims the matching history from a later checkpoint
        Assert.True(store.RestoreProfile(old,true));
        Assert.Equal(1800,store.State.Rewards.Feathers);
    }
}
