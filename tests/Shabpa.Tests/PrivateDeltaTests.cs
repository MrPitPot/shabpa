using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Shabpa.Tests;

// Test project ONLY. No production transport, update feed or release signing key.
public sealed class PrivateDeltaTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("shabpa-delta-");
    private readonly ECDsa _signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private string Key => Convert.ToBase64String(_signer.ExportSubjectPublicKeyInfo());
    private string Sign(byte[] bytes) => Convert.ToBase64String(_signer.SignData(bytes, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence));
    private string At(string name) => Path.Combine(_root.FullName, name);
    private static string Hash(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s))).ToLowerInvariant();
    private sealed record Entry(string Name, string Old, string Next);
    private sealed record Delta(string Base, string Version, Entry[] Files);
    private readonly List<string> _requested = [];
    private readonly byte[] _body;
    public PrivateDeltaTests()
    {
        foreach (var f in new[] { "a.dll", "b.dll", "same.dll", "state.json", "history.db" }) File.WriteAllText(At(f), f);
        _body = JsonSerializer.SerializeToUtf8Bytes(new Delta("3.20.5", "3.20.6",
            [new("a.dll",Hash("a.dll"),Hash("A")),new("b.dll",Hash("b.dll"),Hash("B")),new("same.dll",Hash("same.dll"),Hash("same.dll"))]));
        File.WriteAllText(At(Updater.SetupName), "full");
        var manifest = JsonSerializer.SerializeToUtf8Bytes(new { version = "3.20.6", sha256 = Hash("full"), size = 4 });
        File.WriteAllBytes(At(UpdateBundle.ManifestName), manifest);
        File.WriteAllText(At(UpdateBundle.SignatureName), Sign(manifest));
    }

    private string Apply(byte[]? signed, string signature, string fault = "", string current = "3.20.5")
    {
        string Full() => UpdateBundle.FromFolder(_root.FullName, Version.Parse(current), Key).InstallerPath;
        if (signed == null) return Full();
        if (!UpdateManifestReader.VerifySignature(signed, signature, Key)) throw new InvalidDataException();
        var delta = JsonSerializer.Deserialize<Delta>(signed)!;
        if (delta.Base != current || Version.Parse(delta.Version) <= Version.Parse(current)) return Full();
        var stage = Directory.CreateDirectory(At("stage"));
        var changed = new List<string>();
        foreach (var item in delta.Files)
        {
            if (item.Name is not ("a.dll" or "b.dll" or "same.dll")) throw new InvalidDataException();
            var old = UpdateManifestReader.Sha256Hex(At(item.Name));
            if (old == item.Next) continue;
            if (old != item.Old) return Full();
            var dest = Path.Combine(stage.FullName,item.Name);
            _requested.Add(item.Name);
            if (fault == "interrupt" && changed.Count == 1) throw new IOException("interrupted");
            File.WriteAllText(dest, fault == "corrupt" ? "bad" : item.Name[..1].ToUpperInvariant());
            if (UpdateManifestReader.Sha256Hex(dest) != item.Next) throw new IOException("bad sha");
            changed.Add(item.Name);
        }
        var done = new Stack<string>();
        try
        {
            foreach (var name in changed)
            {
                File.Replace(Path.Combine(stage.FullName, name), At(name), At(name + ".bak"));
                done.Push(name);
                if (fault == "replace") throw new IOException("replacement interrupted");
            }
            return "patched";
        }
        catch
        {
            while (done.TryPop(out var name)) File.Move(At(name + ".bak"),At(name),true);
            throw;
        }
    }

    [Theory]
    [InlineData("interrupt")]
    [InlineData("corrupt")]
    [InlineData("replace")]
    public void FaultKeepsOriginalAndProfile(string fault)
    {
        Assert.Throws<IOException>(() => Apply(_body,Sign(_body),fault));
        foreach (var f in new[] { "a.dll","b.dll","same.dll","state.json","history.db" }) Assert.Equal(f,File.ReadAllText(At(f)));
    }

    [Fact]
    public void OnlyChangesAfterSignature()
    {
        Assert.Throws<InvalidDataException>(() => Apply(_body,Sign([1])));
        Assert.Empty(_requested);
        Assert.Equal("patched",Apply(_body,Sign(_body)));
        Assert.Equal(["a.dll","b.dll"],_requested);
        Assert.Equal("B",File.ReadAllText(At("b.dll")));
    }

    [Fact]
    public void MissingOrWrongBaseChecksFullInstaller()
    {
        Assert.Equal(At(Updater.SetupName),Apply(null,""));
        Assert.Equal(At(Updater.SetupName),Apply(_body,Sign(_body),current:"3.20.4"));
        File.WriteAllText(At(Updater.SetupName),"evil");
        Assert.Throws<UpdateRejectedException>(() => Apply(null,""));
    }

    public void Dispose() { _signer.Dispose(); _root.Delete(true); }
}
