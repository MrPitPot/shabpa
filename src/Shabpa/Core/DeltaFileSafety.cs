using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace Shabpa.Core;

// Shared by the updater, release packer and elevated installer. Never resolve a relative path through a junction/symlink.
internal static class DeltaFileSafety
{
    internal const int MaxFiles = 2048;
    internal const int MaxFileBytes = 128 * 1024 * 1024;
    internal const long MaxTotalBytes = 1024L * 1024 * 1024;
    internal static string Hex(byte[] bytes) => BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
    internal static byte[] Hash(byte[] bytes) { using var h = SHA256.Create(); return h.ComputeHash(bytes); }
    internal static byte[] Hash(Stream bytes) { using var h = SHA256.Create(); return h.ComputeHash(bytes); }
    internal static bool IsSha(string? s) => s != null && s.Length == 64 && s.All(Uri.IsHexDigit);
    internal static bool IsPath(string? path)
    {
        if (string.IsNullOrEmpty(path) || path!.Length > 240) return false;
        foreach (var part in path.Split('/'))
        {
            if (part.Length == 0 || part == "." || part == ".." || part.EndsWith(".") || !part.All(c =>
                (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_' || c == '-' || c == '.')) return false;
            var stem = part.Split('.')[0].ToUpperInvariant();
            if (stem == "CON" || stem == "PRN" || stem == "AUX" || stem == "NUL" ||
                (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal)) &&
                stem[3] >= '0' && stem[3] <= '9')) return false;
        }
        return true;
    }
    internal static string ResolveExisting(string root, string relative)
    {
        if (!IsPath(relative)) throw new InvalidDataException("Invalid delta file path.");
        var path = Path.GetFullPath(root);
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Delta root is redirected.");
        foreach (var part in relative.Split('/'))
        {
            path = Path.Combine(path, part);
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Delta file is redirected.");
        }
        return path;
    }
    internal static bool Matches(string root, string relative, long length, string hash)
    {
        if (length < 0 || length > MaxFileBytes || !IsSha(hash)) return false;
        try
        {
            var path = ResolveExisting(root, relative);
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return f.Length == length && string.Equals(Hex(Hash(f)), hash, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException or NotSupportedException) { return false; }
    }
}
