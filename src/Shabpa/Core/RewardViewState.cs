namespace Shabpa.Core;

internal sealed record BoofiShopState(string Slot = "", string Rarity = "", string Status = "", string Sort = "rarity");
internal sealed record BoofiWardrobeState(string Slot = "hat", string? PreviewId = null);

internal static class RewardViewLifetime
{
    internal const long IdleMs = 60_000;

    internal static bool CanRelease(bool selected, bool visible, bool busy, bool longHidden, long? leftAt, long now) =>
        !visible && !busy && (longHidden || (!selected && leftAt is { } left && now - left >= IdleMs));
}


// A tiny value snapshot of the content actually painted by an existing medal tile.
// Re-evaluation is cheap; rebuilding a long WPF tree on every unchanged rewards tick is not.
internal readonly record struct MedalVisualKey(string Id, DateTime? EarnedAt, double Progress, double Target)
{
    internal static MedalVisualKey Of(string id, DateTime? earnedAt, bool hidden, double progress, double target) =>
        earnedAt.HasValue || hidden || target <= 1
            ? new(id, earnedAt, 0, 0)
            : new(id, null, progress, target);
}

// Sprite-only retention policy. The plate stays in the existing visual tree.
internal sealed class SceneSpriteRestore
{
    internal bool Pending { get; private set; }
    internal bool MarkReleased(int sprites)
    {
        if (sprites <= 0 || Pending) return false;
        Pending = true;
        return true;
    }
    internal int BuildDelay(int existing) => Pending ? Math.Max(existing, 200) : existing;
    internal bool TakeBuild()
    {
        var pending = Pending;
        Pending = false;
        return pending;
    }
    internal void Reset() => Pending = false;
}
