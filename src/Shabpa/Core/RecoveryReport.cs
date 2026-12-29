using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Shabpa.Core;

public static class RecoveryReport
{
    private sealed class RecoveryMark
    {
        public string? Page { get; set; }

        public DateTime Heartbeat { get; set; }

        public int Pid { get; set; }
    }

    public sealed record Summary(IReadOnlyList<string> Lines, string? LastPage, DateTime? LastHeartbeat, int? Pid, bool Incomplete);

    internal const int Limit = 524288;

    internal static IReadOnlyList<string> Filter(string text)
    {
        DateTime result;
        return (from l in (from l in text.Split('\n')
                select l.TrimEnd('\r') into l
                where l.Length >= 20 && DateTime.TryParseExact(l.Substring(0, 19), "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out result)
                select l).Where(delegate(string l)
            {
                string text2 = l.Substring(20);
                return text2.StartsWith("ui stall:", StringComparison.Ordinal) || text2.StartsWith("ui stall evidence:", StringComparison.Ordinal) || text2.StartsWith("previous run ended unexpectedly:", StringComparison.Ordinal) || text2.StartsWith("previous run was ended by ", StringComparison.Ordinal);
            }).TakeLast(60)
            select ReportPrivacy.Scrub(l.Substring(0, Math.Min(l.Length, 1000)))).ToArray();
    }

    private static string Tail(string path)
    {
        using FileStream file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        long length = Math.Min(file.Length, 524288L);
        file.Seek(-length, SeekOrigin.End);
        using StreamReader reader = new StreamReader(file, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        if (file.Position > 0)
        {
            reader.ReadLine();
        }
        char[] chars = new char[524288];
        int n = reader.ReadBlock(chars, 0, chars.Length);
        return new string(chars, 0, n);
    }

    public static Summary Read(string folder)
    {
        List<string> lines = new List<string>();
        bool incomplete = false;
        string[] array = new string[2] { "shabpa.log.old", "shabpa.log" };
        foreach (string name in array)
        {
            try
            {
                lines.AddRange(Filter(Tail(Path.Combine(folder, name))));
            }
            catch (FileNotFoundException)
            {
            }
            catch (DirectoryNotFoundException)
            {
            }
            catch (Exception ex3) when (ex3 is IOException || ex3 is UnauthorizedAccessException)
            {
                incomplete = true;
            }
        }
        string? page = null;
        DateTime? heartbeat = null;
        int? pid = null;
        try
        {
            using FileStream f = new FileStream(Path.Combine(folder, "running.flag"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (f.Length <= 8192 && JsonSerializer.Deserialize<RecoveryMark>(f) is { } mark)
            {
                if (mark.Page is { Length: > 0 and <= 100 } p && p.All(c => char.IsLetterOrDigit(c) || c is '-' or ':' or '_'))
                    page = p;
                heartbeat = mark.Heartbeat == default ? null : mark.Heartbeat;
                pid = mark.Pid > 0 ? mark.Pid : null;
            }
            else incomplete = true;
        }
        catch (FileNotFoundException)
        {
        }
        catch (DirectoryNotFoundException)
        {
        }
        catch (Exception ex6) when (ex6 is IOException || ex6 is UnauthorizedAccessException || ex6 is JsonException)
        {
            incomplete = true;
        }
        return new Summary(lines.TakeLast(60).ToArray(), page, heartbeat, pid, incomplete);
    }

    public static string Text(Summary s)
    {
        return "Shabpa / local recovery evidence\nLast recorded heartbeat: " + (s.LastHeartbeat?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) ?? "unavailable") + "\nLast recorded page: " + (s.LastPage ?? "unavailable") + "\nA missing clean exit can also mean power loss or a forced close. These observations do not prove a cause.\n" + (s.Incomplete ? "Some evidence could not be read.\n" : "") + ((s.Lines.Count == 0) ? "No matching recent log entries available." : string.Join(Environment.NewLine, s.Lines));
    }
}
