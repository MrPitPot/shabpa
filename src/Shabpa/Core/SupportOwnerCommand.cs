namespace Shabpa.Core;

/// <summary>Recognizes only the owner sign-in action, never parses or returns a password. If a password
/// was mistakenly typed after a command, don't send, retain or echo it: offer a masked field instead.</summary>
internal static class SupportOwnerCommand
{
    internal const string Kind = "support-owner";
    internal static bool Matches(string? text) => !string.IsNullOrWhiteSpace(text) &&
        System.Text.RegularExpressions.Regex.IsMatch(text.Trim(),
            @"^(?:support\s+(?:owner|admin|administrator)|admin\s+support|(?:ورود\s+)?(?:ادمین|مدیر)\s+پشتیبانی)(?:\s|:|$)",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
}
