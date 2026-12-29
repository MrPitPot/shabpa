using System.Text.RegularExpressions;

namespace Shabpa.Core;

internal static class ReportPrivacy
{
    private static readonly Regex UserFolder = new Regex("(?i)([A-Z]:[\\\\/]+Users[\\\\/]+)[^\\\\/\\r\\n\"':<>|*?]+", RegexOptions.Compiled);

    internal static string Scrub(string text)
    {
        return UserFolder.Replace(text, "$1<user>");
    }
}
