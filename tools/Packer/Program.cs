using Shabpa.Setup;
using System.Text.Json;

static List<PayloadFile> Files(string folder) => Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
    .Order(StringComparer.Ordinal)
    .Select(f => new PayloadFile(Path.GetRelativePath(folder, f).Replace('\\','/'), File.ReadAllBytes(f))).ToList();

// Packer delta <base app folder> <base version> <target app folder> <target version> <output payload.bin> <base-files.json>
if (args.Length == 7 && args[0] == "delta")
{
    var from = Files(args[1]); var to = Files(args[3]);
    // Compare complete, compressed delta artifacts. A smaller raw patch is not
    // necessarily smaller on the wire. Keep legacy 4 KiB as the fallback and
    // never weaken exact hash/inventory verification. The delta exe contains its own decoder.
    DeltaPayload.Built? delta = null;
    byte[]? deltaBytes = null;
    foreach (bool residual in new[] { false, true })
    foreach (int block in new[] { 4096, 2048, 1024, 512, 256, 128, 64, 32, 16 })
    {
        var attempted = DeltaPayload.Build(args[2], args[4], from, to, block, residual);
        var packed = Payload.Pack(args[4], [new(DeltaPayload.Marker, attempted.Data)]);
        Console.WriteLine($"Delta block {block:N0} residual={residual}: {packed.Length:N0} bytes");
        if (deltaBytes is null || packed.Length < deltaBytes.Length)
        {
            delta = attempted;
            deltaBytes = packed;
        }
    }
    if (delta is null || deltaBytes is null) throw new InvalidDataException("No delta candidates.");
    if (Environment.GetEnvironmentVariable("SHABPA_PACK_LZMA") == "1")
        deltaBytes = Payload.Pack(args[4], [new(DeltaPayload.Marker, delta.Data)], maximumCompression: true);
    var identical = DeltaPayload.Expand(args[1], args[2], Payload.Unpack(deltaBytes));
    if (identical.files.Count != to.Count || identical.files.Any(f => !to.Single(t => t.Path == f.Path).Data.SequenceEqual(f.Data)))
        throw new InvalidDataException("Delta self-test failed.");
    File.WriteAllBytes(args[5], deltaBytes);
    File.WriteAllText(args[6], JsonSerializer.Serialize(delta.BaseFiles, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true }));
    Console.WriteLine($"Verified {to.Count} target files; delta payload {deltaBytes.Length:N0} bytes");
    return 0;
}
// Packer <published app folder> <version> <output payload.bin>
if (args.Length != 3)
{
    Console.Error.WriteLine("usage: Packer <app folder> <version> <payload.bin> OR Packer delta <base folder> <base version> <target folder> <target version> <payload.bin> <base-files.json>");
    return 2;
}
var files = Files(args[0]);
var payload = Payload.Pack(args[1], files, maximumCompression: Environment.GetEnvironmentVariable("SHABPA_PACK_LZMA") == "1");
var fullCheck = Payload.Unpack(payload);
if (fullCheck.version != args[1] || fullCheck.files.Count != files.Count || fullCheck.files.Any(f => !files.Single(t => t.Path == f.Path).Data.SequenceEqual(f.Data)))
    throw new InvalidDataException("Full payload self-test failed.");
File.WriteAllBytes(args[2], payload);
var raw = files.Sum(f => (long)f.Data.Length);
Console.WriteLine($"{files.Count} files, {raw / 1024.0 / 1024:0.00} MB -> {payload.Length / 1024.0 / 1024:0.00} MB ({100.0 * payload.Length / raw:0}%)");
return 0;
