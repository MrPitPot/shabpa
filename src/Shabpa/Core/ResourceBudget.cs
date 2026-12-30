namespace Shabpa.Core;

/// <summary>Small LRU budget for decoded UI assets, owned by the UI thread. Visible controls can retain their own
/// references, but this cache never retains unbounded old themes, previews, or resize variants.</summary>
internal sealed class ResourceBudget<TKey, TValue> where TKey : notnull
{
    private readonly Dictionary<TKey, LinkedListNode<(TKey Key, TValue Value, long Bytes)>> _items = [];
    private readonly LinkedList<(TKey Key, TValue Value, long Bytes)> _recent = [];
    public long Bytes { get; private set; }
    public int Count => _items.Count;

    public bool TryGet(TKey key, out TValue value)
    {
        if (!_items.TryGetValue(key, out var node)) { value = default!; return false; }
        _recent.Remove(node);
        _recent.AddFirst(node);
        value = node.Value.Value;
        return true;
    }

    public void Put(TKey key, TValue value, long bytes, long limit)
    {
        if (_items.TryGetValue(key, out var old)) Remove(old);
        limit = Math.Max(0, limit);
        bytes = Math.Max(1, bytes);
        Trim(limit);
        if (bytes > limit) return; // the current view may still use it; don't retain an oversized asset globally
        Trim(limit - bytes);
        _items.Add(key, _recent.AddFirst((key, value, bytes)));
        Bytes += bytes;
    }

    public void Trim(long limit)
    {
        while (_recent.Last is { } last && Bytes > Math.Max(0, limit)) Remove(last);
    }

    private void Remove(LinkedListNode<(TKey Key, TValue Value, long Bytes)> node)
    {
        Bytes -= node.Value.Bytes;
        _items.Remove(node.Value.Key);
        _recent.Remove(node);
    }
}

internal static class ArtworkBudget
{
    public const long StandardBytes = 32L * 1024 * 1024;
    public const long LowBytes = 6L * 1024 * 1024;
    internal const long DashboardBytes = 24L * 1024 * 1024;
    internal const long BoofiLayerBytes = 24L * 1024 * 1024;
    internal const long BoofiCompositeBytes = 12L * 1024 * 1024;
    internal const long ShadowBytes = 12L * 1024 * 1024;

    internal static int DashboardWidth(bool low) => low ? 640 : 0;
    internal static long DashboardCache(bool low) => low ? 4L * 1024 * 1024 : DashboardBytes;
    internal static long BoofiLayerCache(bool low) => low ? 6L * 1024 * 1024 : BoofiLayerBytes;
    internal static long BoofiCompositeCache(bool low) => low ? 3L * 1024 * 1024 : BoofiCompositeBytes;
    internal static int BoofiDecode(int normal, bool low) => low ? Math.Min(normal, 448) : normal;
    internal static double BoofiDpi(double normal, bool low) => low ? Math.Min(normal, 1.0) : normal;

    // A 960-pixel wide 16:9 RGBA plate needs about 2 MiB, vs 16+ MiB for a full-resolution 4K texture.
    internal static int PlateWidth(double pixels, bool lowMemory)
    {
        if (!double.IsFinite(pixels) || pixels <= 0) pixels = 320;
        if (lowMemory) return Math.Min(960, Math.Max(320, (int)Math.Ceiling(Math.Min(pixels, 960) / 320) * 320));
        return pixels >= 2000 ? 0 : Math.Max(320, (int)Math.Ceiling(pixels / 320) * 320);
    }

    internal static int ThumbWidth(bool lowMemory) => lowMemory ? 320 : 0;
    internal static long CacheBytes(bool lowMemory) => lowMemory ? LowBytes : StandardBytes;
    // WPF can expand decoded pixel formats to a 32-bit rendering surface.
    internal static long DecodedBytes(int width, int height, int bitsPerPixel) =>
        Math.Max(1L, (long)width * height * ((Math.Max(32, bitsPerPixel) + 7L) / 8));
}
