using System.Collections.Concurrent;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;

namespace Shabpa.Core;

internal sealed record ThemeMediaAsset(string Key, string Name, long Bytes, string Sha256, long MediaBytes, string MediaSha256, long PosterBytes, string PosterSha256)
{
    internal Uri Address => new(ThemeMediaAssets.BaseAddress + Name);
}

/// <summary>Immutable, build-pinned app assets. No remote catalog, executable content or dynamic URL.</summary>
internal static class ThemeMediaAssets
{
    internal const string BaseAddress = "https://shabpa-dl.s3.ir-central1.arvanstorage.ir/themes/v2/";
    internal static readonly IReadOnlyList<ThemeMediaAsset> All =
    [
        new("battlefield", "battlefield-1c98c5bed88d18c6.shabtheme", 3598274, "1c98c5bed88d18c61b24fda1df0fc95a7c22adb58049036f5f2ced78635d4e64", 3458101, "e6a009c73baaa27ff8837b76ba147cfbc0387f85c81ebf80dbfb1b60ee8cbcc5", 138716, "6db574061b27f908367ffa9282627913bfb4af97b0234723f9c4b06500a06f35"),
        new("christmas", "christmas-976f4c0545c4e3b4.shabtheme", 5271132, "976f4c0545c4e3b430b57f7008527535e5a60e6eccc9205f3516c62cf4d7404e", 5100575, "3673e6f08c42b8b4c711886b93cc92c5a3d30533af419736a0160d0dd70b27a0", 169130, "6af3d5ada3904a4e1db645cc196ab46240d2a2d31d931c5c4d40ed4e1c900326"),
        new("embers", "embers-ddd0fe1ce6d4577b.shabtheme", 4352874, "ddd0fe1ce6d4577b15a3aec03170af0551fd428522f81458699e9d8a01fa3795", 4304466, "810a91c0829456cf44827b245b5a65b9c54894f64ca3f9f70a538a9b19fab7a2", 47014, "4a71ca6d485cf15fe66635531ee844863506f6189c093461a5696105a0a6d44b"),
        new("fireflies", "fireflies-fd5a123fb275f0bd.shabtheme", 10374643, "fd5a123fb275f0bdad19b2b26cf8a9ecd3b9711866316ddcd34714ab238c03cb", 10084786, "58ac80ff981e24aff069bded0d4cd4587c57c7f364492853af60eebc8eee19d1", 288394, "e1a8c38a0a10fa3034a9359e1122cc8878d77a23cfbf61016751fdce7d1a158d"),
        new("galaxy", "galaxy-add1252ad0ac0671.shabtheme", 3775132, "add1252ad0ac06712647ce020e0676be129506a83ac7e0e5f03a4d2b045a211a", 3635658, "da14ea17d7e468a6a357f72217485f6423c2ef153645f0ce5813d5ee09432950", 138073, "ae5118fe4c9461b3461b63b611e350b52abaa45e8bb7b6fdd3a6af977d814ceb"),
        new("inkwash", "inkwash-4e2b2bbf05dbcdf6.shabtheme", 2084908, "4e2b2bbf05dbcdf64cce9c265d93133ccb8993410f7b6a8811745892ee4a3454", 2018980, "677d167ec5b8262fd560d0deac241cf297ecf7b1779f75e9361f71d9b6e21066", 64539, "aad69dafe33ea2102f37058855359540642324d071895616ff504fc23d83f061"),
        new("meteors", "meteors-24a613d025c2befd.shabtheme", 1703460, "24a613d025c2befd00ce9db14285c92b8e974280c36bd198c4fae0a245e15005", 1533135, "cc188492dbee37c050b4f3c2dd3b04d48e2f8a1a1f59976178b156597ae3855c", 168842, "50532b158e601211b65938ea7e7c646f48e52b049ca2474d58bebdb36705f2dd"),
        new("mistmorn", "mistmorn-78bee1053b5e66ec.shabtheme", 1419983, "78bee1053b5e66ec8a61109c83985517ca35b1335773cf432305f8167a3f7d79", 1323585, "d41a5f3055d65fe7eccd1c0f8198611890d0b4c5df2d38b056061c97339faaf4", 95011, "33302dd6160977b81291f3cb89806df4649834b1e701b279eeea2470c1103263"),
        new("orbit", "orbit-0d24f53015c4cbe3.shabtheme", 3419632, "0d24f53015c4cbe338819633d447094144577579b03a3d54b7f97fec82095d84", 3383276, "b3eaa5b1962c4bf617e9159eb744b2ce350c6c869e9b929a291b0ee9d8a3eae9", 34945, "b94124aefe4d00235a7b681a23066a775d2c9ff6e0255393eea8529d6245861a"),
        new("prism", "prism-3c094f431bd098c8.shabtheme", 1809507, "3c094f431bd098c81ee948bbd94d4f5f5b35e780e8afe9c5b549c38caf76bea3", 1762645, "e324252dc4015f41d5fda6c088475a20bdd99ec08b2fce3ed13f346ef000ac56", 45431, "9fe9812d8c48f515c869bc8079a82b80f43b13d09816180ed35b5b48fcedec25"),
        new("sakura", "sakura-815e4be159a1ab29.shabtheme", 2953497, "815e4be159a1ab290f46d275161a642b039f9065f4c08a4264269240ecb1b9de", 2917613, "11f276d764bbc5d96e87f526219c10155b3ce0c984785031a6793a9af20589d4", 34396, "b98b3be1f09b67be6b46764deec23b6cac5f5d3eb668a0a71b9c8ec93075eef2"),
        new("snowfall", "snowfall-4259f54cd7021f54.shabtheme", 3100343, "4259f54cd7021f542abe26c55bfc577cafbfdc89f58e5679ae0ae6a9c2d18400", 2975678, "3a9f8ecfbf36932c33d572fcb25f773754504c5c08ed7e044fb76ec7f41b8b0d", 123294, "07ff01d7711afbed62a3a7c1a7616cd54d49a90cacdbd5ec983c9f4eb44f1715"),
        new("storm", "storm-f025737031bba9d4.shabtheme", 4273071, "f025737031bba9d433b5738d608ac499ac04b6a968e9acb3246c84c97c3ef8a7", 4209411, "fc926e27042592c6d9ec1fc83ff8bd34513e6fd6b192dbaf55d4f0ce068ada8c", 62304, "708dc1e44675fc19c560eccc83adb69289031d32c7b92f3011f490f486d2bd46"),
        new("teahouse", "teahouse-3df1184957d0e809.shabtheme", 6577354, "3df1184957d0e80900e6a3d583bb5e8f6d1657b28225690c2c46b729f729a686", 6425893, "2de1de239383435019d1e7f520221b2efeedab078aca8b04566533b89363508a", 150033, "2562bd13f03973dc892caf009a5423d2ef0a12257ac9d059e219683348f2947e"),
        new("tropicalstorm", "tropicalstorm-ecb54493aa4e7bf1.shabtheme", 5847515, "ecb54493aa4e7bf1f1c26a3e2a152b96b92a425a2ffb54863d2a8061567428f0", 5755251, "5b7f79d8b18054d6220b20c4c5547c18babfce891b3e7c7cfb1f88c82bf5b391", 90775, "c013a3712ce6011905cbc726b7f0aebe9fdcae6e5700df06ec978c59fac72e26"),
    ];
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Gates = new();
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromMinutes(5) };

    internal static ThemeMediaAsset? Find(string? key) => All.FirstOrDefault(a => a.Key == key);
    internal static string CacheFolder(string profile) => Path.Combine(profile, "theme-media");
    internal static string CachedPath(string profile, ThemeMediaAsset asset) => Path.Combine(CacheFolder(profile), $"{asset.Key}-{asset.MediaSha256[..16]}.mp4");
    internal static string CachedPosterPath(string profile, ThemeMediaAsset asset) => Path.Combine(CacheFolder(profile), $"{asset.Key}-{asset.PosterSha256[..16]}.jpg");
    internal static string? LocalPoster(string profile, ThemeMediaAsset asset)
    {
        var path = CachedPosterPath(profile, asset);
        return CheckHash(path, asset.PosterBytes, asset.PosterSha256) ? path : null;
    }

    internal static bool Verify(string path, ThemeMediaAsset asset) => CheckHash(path, asset.MediaBytes, asset.MediaSha256);

    private static bool CheckHash(string path, long bytes, string hash)
    {
        try
        {
            if (new FileInfo(path).Length != bytes) return false;
            using var stream = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(stream)).Equals(hash, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    // Only a complete, hash-verified local file can reach the media decoder.
    internal static string? Local(string profile, ThemeMediaAsset asset, string? installation = null)
    {
        var file = CachedPath(profile, asset);
        if (Verify(file, asset)) return file;
        if (installation is not null)
        {
            var old = Path.Combine(installation, "Assets", $"{asset.Key}-cinematic-v1.mp4");
            if (Verify(old, asset)) return old;
        }
        return null;
    }

    internal static Task<string> DownloadAsync(string profile, ThemeMediaAsset asset, IProgress<long>? progress,
        CancellationToken cancellation, HttpClient? client = null)
    {
        var approved = Find(asset.Key);
        if (approved != asset) throw new InvalidDataException("Unknown theme asset.");
        return DownloadVerifiedAsync(profile, approved, progress, cancellation, client ?? Http);
    }

    // Internal transfer primitive: only callers with a trusted descriptor may use this.
    internal static async Task<string> DownloadVerifiedAsync(string profile, ThemeMediaAsset asset, IProgress<long>? progress,
        CancellationToken cancellation, HttpClient client)
    {
        if (Path.GetFileName(asset.Name) != asset.Name || !asset.Name.EndsWith(".shabtheme", StringComparison.Ordinal) ||
            asset.Bytes <= 0 || asset.Bytes > 32 * 1024 * 1024 || asset.Sha256.Length != 64 ||
            asset.MediaBytes <= 0 || asset.MediaBytes > asset.Bytes || asset.MediaSha256.Length != 64 ||
            asset.PosterBytes <= 0 || asset.PosterBytes > 2 * 1024 * 1024 || asset.PosterSha256.Length != 64)
            throw new InvalidDataException("Invalid theme asset descriptor.");
        var path = CachedPath(profile, asset);
        var gate = Gates.GetOrAdd(Path.GetFullPath(path), _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellation).ConfigureAwait(false);
        string? temp = null, mediaTemp = null, posterTemp = null;
        try
        {
            if (Local(profile, asset, AppContext.BaseDirectory) is { } existing)
            {
                progress?.Report(asset.Bytes);
                return existing;
            }
            Directory.CreateDirectory(CacheFolder(profile));
            temp = path + "." + Guid.NewGuid().ToString("N") + ".part";
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            deadline.CancelAfter(TimeSpan.FromMinutes(5));
            var ct = deadline.Token;
            using var response = await client.GetAsync(asset.Address, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.OK) throw new HttpRequestException("Theme download unavailable.");
            if (response.Content.Headers.ContentLength is { } advertised && advertised != asset.Bytes)
                throw new InvalidDataException("Theme size mismatch.");
            await using (var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true))
            {
                var buffer = new byte[65536];
                long received = 0;
                progress?.Report(0);
                while (true)
                {
                    var n = await source.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false);
                    if (n == 0) break;
                    received += n;
                    if (received > asset.Bytes) throw new InvalidDataException("Theme exceeds approved size.");
                    await output.WriteAsync(buffer.AsMemory(0,n), ct).ConfigureAwait(false);
                    progress?.Report(received);
                }
                if (received != asset.Bytes) throw new InvalidDataException("Incomplete theme download.");
                await output.FlushAsync(ct).ConfigureAwait(false);
            }
            ct.ThrowIfCancellationRequested();
            if (!CheckHash(temp, asset.Bytes, asset.Sha256)) throw new InvalidDataException("Theme component integrity check failed.");
            mediaTemp = path + "." + Guid.NewGuid().ToString("N") + ".part";
            var posterPath = CachedPosterPath(profile, asset);
            posterTemp = posterPath + "." + Guid.NewGuid().ToString("N") + ".part";
            await ExtractComponentAsync(temp, asset, mediaTemp, posterTemp, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            File.Move(posterTemp, posterPath, overwrite: true);
            posterTemp = null;
            File.Move(mediaTemp, path, overwrite: true);
            mediaTemp = null;
            return path;
        }
        finally
        {
            foreach (var part in new[] { temp, mediaTemp, posterTemp })
                if (part != null) { try { File.Delete(part); } catch { } }
            gate.Release();
        }
    }
    // App data only: never extract arbitrary paths, executable code or unpinned bytes.
    private static async Task ExtractComponentAsync(string package, ThemeMediaAsset asset, string media, string poster, CancellationToken ct)
    {
        using var archive = ZipFile.OpenRead(package);
        if (archive.Entries.Count != 3 || archive.Entries.Select(e => e.FullName).Distinct().Count() != 3)
            throw new InvalidDataException("Unexpected theme component entries.");
        var descriptor = archive.GetEntry("theme.json");
        var clip = archive.GetEntry("motion.mp4");
        var still = archive.GetEntry("poster.jpg");
        if (descriptor is null || descriptor.Length <= 0 || descriptor.Length > 32768 || clip is null || still is null ||
            clip.Length != asset.MediaBytes || still.Length != asset.PosterBytes)
            throw new InvalidDataException("Invalid theme component contents.");
        using (var stream = descriptor.Open())
        using (var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false))
        {
            var root = doc.RootElement;
            if (root.GetProperty("format").GetString() != "shabpa-theme-component" ||
                root.GetProperty("version").GetInt32() != 1 ||
                root.GetProperty("key").GetString() != asset.Key ||
                root.GetProperty("motionBytes").GetInt64() != asset.MediaBytes ||
                root.GetProperty("motionSha256").GetString() != asset.MediaSha256 ||
                root.GetProperty("posterBytes").GetInt64() != asset.PosterBytes ||
                root.GetProperty("posterSha256").GetString() != asset.PosterSha256)
                throw new InvalidDataException("Theme component does not match the installed app.");
        }
        await CopyEntry(clip, media, asset.MediaBytes, ct).ConfigureAwait(false);
        await CopyEntry(still, poster, asset.PosterBytes, ct).ConfigureAwait(false);
        if (!Verify(media, asset) || !CheckHash(poster, asset.PosterBytes, asset.PosterSha256))
            throw new InvalidDataException("Theme component content integrity check failed.");
    }

    private static async Task CopyEntry(ZipArchiveEntry entry, string destination, long expected, CancellationToken ct)
    {
        await using var input = entry.Open();
        await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true);
        var buffer = new byte[65536];
        long total = 0;
        while (true)
        {
            var n = await input.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false);
            if (n == 0) break;
            total += n;
            if (total > expected) throw new InvalidDataException("Theme component entry too large.");
            await output.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
        }
        if (total != expected) throw new InvalidDataException("Incomplete theme component entry.");
    }

}
