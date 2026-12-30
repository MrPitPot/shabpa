using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Shabpa.Setup;

public sealed record PayloadFile(string Path, byte[] Data);

/// <summary>The app's files as one solid compressed stream: compressing them together lets content shared
/// across DLLs shrink, which per-file zip entries cannot do. Deflate, because the installer runs on
/// .NET Framework 4.8 (built into Windows) and that is what it can read.</summary>
public static class Payload
{
    private const string Magic = "SHPK3", LzmaMagic = "SHPK4";

    public static byte[] Pack(string version, IEnumerable<PayloadFile> files, bool maximumCompression = false)
    {
        var raw = new MemoryStream();
        using (var writer = new BinaryWriter(raw, Encoding.UTF8, leaveOpen: true))
        {
            var list = files.ToList();
            writer.Write(version);
            writer.Write(list.Count);
            foreach (var file in list)
            {
                writer.Write(file.Path.Replace('\\', '/'));
                writer.Write(file.Data.Length);
                writer.Write(file.Data);
            }
        }
        var plain = raw.ToArray();

        var output = new MemoryStream();
        using (var writer = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(Magic);
            writer.Write(plain.Length);
            writer.Write(Hash(plain));
        }
#if NET6_0_OR_GREATER
        const CompressionLevel level = CompressionLevel.SmallestSize;
#else
        const CompressionLevel level = CompressionLevel.Optimal;
#endif
        using (var deflate = new DeflateStream(output, level, leaveOpen: true))
            deflate.Write(plain, 0, plain.Length);
        var best = output.ToArray();
#if NET6_0_OR_GREATER
        if (maximumCompression)
        {
            using var candidate = new MemoryStream();
            using (var writer = new BinaryWriter(candidate, Encoding.UTF8, leaveOpen: true))
            {
                writer.Write(LzmaMagic); writer.Write(plain.Length); writer.Write(Hash(plain));
            }
            LzmaPack.Encode(candidate, plain);
            if (candidate.Length < best.Length) best = candidate.ToArray();
        }
#endif
        return best;
    }

    public static (string version, List<PayloadFile> files) Unpack(byte[] payload, Action<InstallStage, double>? progress = null)
    {
        try
        {
            return UnpackUnchecked(payload, progress);
        }
        catch (Exception ex) when (ex is EndOfStreamException or ArgumentException or OverflowException or OutOfMemoryException)
        {
            throw new InvalidDataException("the installer is damaged", ex);
        }
    }

    private static (string version, List<PayloadFile> files) UnpackUnchecked(byte[] payload, Action<InstallStage, double>? progress)
    {
        var input = new MemoryStream(payload);
        var reader = new BinaryReader(input, Encoding.UTF8);
        var magic=reader.ReadString();
        if (magic != Magic && magic != LzmaMagic) throw new InvalidDataException("not a Shabpa payload");
        var length = reader.ReadInt32();
        if (length < 0 || length > 1 << 30) throw new InvalidDataException("the installer is damaged");
        var hash = reader.ReadBytes(32);

        progress?.Invoke(InstallStage.Extract, 0);
        var plain = new byte[length];
        if (magic==LzmaMagic) LzmaPack.Decode(input,plain,p=>progress?.Invoke(InstallStage.Extract,p));
        else using (var deflate = new DeflateStream(input, CompressionMode.Decompress))
        {
            var read = 0;
            while (read < length)
            {
                var n = deflate.Read(plain, read, Math.Min(256 * 1024, length - read));
                if (n <= 0) throw new InvalidDataException("the installer is damaged (truncated)");
                read += n;
                progress?.Invoke(InstallStage.Extract, (double)read / length);
            }
        }
        progress?.Invoke(InstallStage.Verify, 0);
        using (var sha = SHA256.Create())
        {
            for (int offset = 0; offset < length;)
            {
                var chunk = Math.Min(256 * 1024, length - offset);
                sha.TransformBlock(plain, offset, chunk, plain, offset);
                offset += chunk;
                progress?.Invoke(InstallStage.Verify, Math.Min(.999, (double)offset / length));
            }
            sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            if (!sha.Hash!.SequenceEqual(hash)) throw new InvalidDataException("the installer is damaged (checksum mismatch)");
        }
        progress?.Invoke(InstallStage.Verify, 1);
        progress?.Invoke(InstallStage.Index, 0);

        var body = new BinaryReader(new MemoryStream(plain), Encoding.UTF8);
        var version = body.ReadString();
        var count = body.ReadInt32();
        var files = new List<PayloadFile>(count);
        for (var i = 0; i < count; i++)
        {
            var path = body.ReadString();
            // Never write outside the install folder, whatever the archive says.
            if (path.Length == 0 || System.IO.Path.IsPathRooted(path) || path.IndexOf(':') >= 0 || path.IndexOf((char)92) >= 0 || path.Split('/').Contains(".."))   // a backslash separates folders on Windows: a path like dotdot-backslash-x must not slip through
                throw new InvalidDataException($"bad path in payload: {path}");
            var size = body.ReadInt32();
            if (size < 0 || size > body.BaseStream.Length - body.BaseStream.Position)
                throw new InvalidDataException("the installer is damaged (file length)");
            var data = new byte[size];
            for (int offset = 0; offset < size;)
            {
                var read = body.Read(data, offset, Math.Min(256 * 1024, size - offset));
                if (read <= 0) throw new InvalidDataException("the installer is damaged (file truncated)");
                offset += read;
                progress?.Invoke(InstallStage.Index, Math.Min(.999, (double)body.BaseStream.Position / length));
            }
            files.Add(new PayloadFile(path, data));
        }
        progress?.Invoke(InstallStage.Index, 1);
        return (version, files);
    }

    private static byte[] Hash(byte[] data)
    {
        using var sha = SHA256.Create();
        return sha.ComputeHash(data);
    }
}
