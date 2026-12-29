using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using Shabpa.Core;

namespace Shabpa.Tests;

public class ThemeMediaAssetsTests : IDisposable
{
    private readonly string _profile = Path.Combine(Path.GetTempPath(), "shabpa-theme-" + Guid.NewGuid().ToString("N"));
    private static readonly byte[] Data = [0,1,2,3,4,5,6];
    private static readonly byte[] Poster = [9, 8, 7];
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    private static byte[] MakePackage(string key = "fixture", bool extraEntry = false)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            var descriptor = new { format = "shabpa-theme-component", version = 1, key,
                motionBytes = Data.Length, motionSha256 = Hash(Data),
                posterBytes = Poster.Length, posterSha256 = Hash(Poster) };
            void Add(string name, byte[] bytes)
            {
                var entry = zip.CreateEntry(name, CompressionLevel.NoCompression);
                entry.LastWriteTime = new DateTimeOffset(2026,12,29,0,0,0,TimeSpan.Zero);
                using var stream = entry.Open();
                stream.Write(bytes);
            }
            Add("theme.json", JsonSerializer.SerializeToUtf8Bytes(descriptor));
            Add("motion.mp4", Data);
            Add("poster.jpg", Poster);
            if (extraEntry) Add("../bad.exe", [1]);
        }
        return buffer.ToArray();
    }
    private static readonly byte[] Package = MakePackage();
    private static ThemeMediaAsset ForPackage(byte[] package) => new("fixture", "fixture-test.shabtheme", package.Length, Hash(package), Data.Length, Hash(Data), Poster.Length, Hash(Poster));
    private static ThemeMediaAsset Fixture => ForPackage(Package);
    private sealed class Fake(Func<HttpRequestMessage, HttpResponseMessage> get) : HttpMessageHandler
    {
        internal int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested(); Calls++;
            return Task.FromResult(get(request));
        }
    }
    private sealed class Capture : IProgress<long>
    {
        public readonly List<long> Values = [];
        public void Report(long n) => Values.Add(n);
    }
    [Fact]
    public void All_assets_have_immutable_https_urls_and_pinned_lengths()
    {
        Assert.Equal(15, ThemeMediaAssets.All.Count);
        Assert.Equal(15, ThemeMediaAssets.All.Select(a => a.Key).Distinct().Count());
        Assert.All(ThemeMediaAssets.All, a =>
        {
            Assert.Equal("https", a.Address.Scheme);
            Assert.Equal("shabpa-dl.s3.ir-central1.arvanstorage.ir", a.Address.Host);
            Assert.Equal("/themes/v2/" + a.Name, a.Address.AbsolutePath);
            Assert.Equal(a.Key + "-" + a.Sha256[..16] + ".shabtheme", a.Name);
            Assert.Matches("^[0-9a-f]{64}$",a.Sha256);
            Assert.InRange(a.Bytes,1,32*1024*1024);
        });
        Assert.Null(ThemeMediaAssets.Find("warzone"));
        Assert.Null(ThemeMediaAssets.Find("tilework"));
    }
    [Fact]
    public async Task Valid_transfer_reports_bytes_and_is_reused_without_network()
    {
        using var handler = new Fake(r => new(HttpStatusCode.OK) { Content = new ByteArrayContent(Package) });
        using var http = new HttpClient(handler);
        var progress = new Capture();
        var file = await ThemeMediaAssets.DownloadVerifiedAsync(_profile, Fixture, progress, CancellationToken.None, http);
        Assert.True(ThemeMediaAssets.Verify(file, Fixture));
        Assert.Equal(0, progress.Values[0]);
        Assert.Equal(Package.Length, progress.Values[^1]);
        Assert.NotNull(ThemeMediaAssets.LocalPoster(_profile, Fixture));
        Assert.Equal(file, await ThemeMediaAssets.DownloadVerifiedAsync(_profile, Fixture, null, CancellationToken.None, http));
        Assert.Equal(1, handler.Calls);
        Assert.Empty(Directory.GetFiles(ThemeMediaAssets.CacheFolder(_profile), "*.part"));
    }
    [Fact]
    public async Task Wrong_hash_or_length_never_becomes_playable()
    {
        foreach (var content in new[] { new byte[Package.Length], new byte[Package.Length + 1], new byte[Package.Length - 1] })
        {
            using var http = new HttpClient(new Fake(_ => new(HttpStatusCode.OK) { Content = new ByteArrayContent(content) }));
            await Assert.ThrowsAsync<InvalidDataException>(() => ThemeMediaAssets.DownloadVerifiedAsync(_profile, Fixture, null, CancellationToken.None, http));
            Assert.Null(ThemeMediaAssets.Local(_profile, Fixture));
            Assert.Empty(Directory.GetFiles(ThemeMediaAssets.CacheFolder(_profile), "*.part"));
        }
    }
    [Fact]
    public async Task Http_failure_and_cancellation_do_not_create_cache()
    {
        using var http = new HttpClient(new Fake(_ => new(HttpStatusCode.NotFound)));
        await Assert.ThrowsAsync<HttpRequestException>(() => ThemeMediaAssets.DownloadVerifiedAsync(_profile, Fixture, null, CancellationToken.None, http));
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ThemeMediaAssets.DownloadVerifiedAsync(_profile, Fixture, null, cancelled.Token, http));
        Assert.Null(ThemeMediaAssets.Local(_profile, Fixture));
    }
    [Fact]
    public async Task Valid_hash_but_wrong_theme_or_extra_entry_is_rejected()
    {
        foreach (var package in new[] { MakePackage("other"), MakePackage(extraEntry: true) })
        {
            var asset = ForPackage(package);
            using var http = new HttpClient(new Fake(_ => new(HttpStatusCode.OK) { Content = new ByteArrayContent(package) }));
            await Assert.ThrowsAsync<InvalidDataException>(() => ThemeMediaAssets.DownloadVerifiedAsync(_profile, asset, null, CancellationToken.None, http));
            Assert.Null(ThemeMediaAssets.Local(_profile, asset));
            Assert.Empty(Directory.GetFiles(ThemeMediaAssets.CacheFolder(_profile), "*.part"));
        }
    }
    [Fact]
    public void Unlisted_asset_rejected_before_any_request()
    {
        Assert.Throws<InvalidDataException>(() => { _ = ThemeMediaAssets.DownloadAsync(_profile, Fixture, null, CancellationToken.None); });
    }
    [Fact]
    public void Corrupt_local_asset_is_not_resolved()
    {
        Directory.CreateDirectory(ThemeMediaAssets.CacheFolder(_profile));
        File.WriteAllBytes(ThemeMediaAssets.CachedPath(_profile, Fixture), new byte[Data.Length]);
        Assert.Null(ThemeMediaAssets.Local(_profile, Fixture));
    }
    public void Dispose() { if (Directory.Exists(_profile)) Directory.Delete(_profile, recursive: true); }
}
