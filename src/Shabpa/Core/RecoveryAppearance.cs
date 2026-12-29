using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;

namespace Shabpa.Core;

/// <summary>Safe startup only reads the two cosmetic preferences, never deserializes a normal profile or writes to disk.</summary>
internal sealed record RecoveryAppearance(bool English, string ThemeKey)
{
    internal const int FileLimit = 4 * 1024 * 1024;
    internal static readonly RecoveryAppearance Default = new(false, "night");

    // Even a slow/unavailable profile disk must not keep the safe-mode window from opening.
    internal static RecoveryAppearance ReadForStartup(string folder) => ReadWithDeadline(() => Read(folder), 750);

    internal static RecoveryAppearance ReadWithDeadline(Func<RecoveryAppearance> reader, int milliseconds)
    {
        try
        {
            var read = Task.Run(reader);
            return read.Wait(milliseconds) ? read.GetAwaiter().GetResult() : Default;
        }
        catch { return Default; }
    }

    internal static RecoveryAppearance Read(string folder)
    {
        try
        {
            using var file = new FileStream(Path.Combine(folder, "state.json"), FileMode.Open,
                FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.SequentialScan);
            var length = file.Length;
            if (length <= 0 || length > FileLimit) return Default;
            // Read at most the captured length plus one byte; never follow a concurrent file growth.
            var bytes = new byte[(int)length + 1];
            int count = 0;
            while (count < bytes.Length)
            {
                int read = file.Read(bytes, count, bytes.Length - count);
                if (read == 0) break;
                count += read;
            }
            if (count != length) return Default;
            int offset = count >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
            using var json = JsonDocument.Parse(bytes.AsMemory(offset, count - offset), new JsonDocumentOptions { MaxDepth = 64 });
            if (!TryProperty(json.RootElement, "Settings", out var settings)) return Default;
            string? ReadString(string name) =>
                TryProperty(settings, name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

            var key = ReadString("Theme");
            // Theme is an identifier for the compiled palette table, never a filename, URI or custom resource.
            if (string.IsNullOrEmpty(key) || key.Length > 64 || !ValidKey(key)) key = Default.ThemeKey;
            return new RecoveryAppearance(string.Equals(ReadString("Language"), "en", StringComparison.OrdinalIgnoreCase),
                key.ToLowerInvariant());
        }
        catch { return Default; }
    }

    private static bool ValidKey(string key)
    {
        foreach (char c in key)
            if (!char.IsAsciiLetterOrDigit(c) && c is not '-' and not '_') return false;
        return true;
    }

    private static bool TryProperty(JsonElement obj, string name, out JsonElement value)
    {
        value = default;
        if (obj.ValueKind != JsonValueKind.Object) return false;
        if (obj.TryGetProperty(name, out value)) return true;
        foreach (var property in obj.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }
        return false;
    }

    internal bool WithLanguageOverride(string? language) =>
        language switch { "en" => true, "fa" => false, _ => English };
}
