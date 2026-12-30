using System.Text;
using System.Text.RegularExpressions;

namespace Shabpa.Core;

/// <summary>Local explicit request gate. Avoid routing ambiguous troubleshooting or refusal to a promotion.</summary>
internal static class PotioRequest
{
    private static string Normalize(string text)
    {
        var normalized = text.Normalize(NormalizationForm.FormKC).ToLowerInvariant()
            .Replace('ي', 'ی').Replace('ك', 'ک');
        return Regex.Replace(normalized, @"[^\p{L}\p{N}]+", " ").Trim();
    }

    private static bool Has(string padded, params string[] phrases) =>
        phrases.Any(p => padded.Contains(" " + p + " ", StringComparison.Ordinal));

    internal static bool Matches(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var normalized = Normalize(text);
        var padded = " " + normalized + " ";
        if (Has(padded, "نمیخوام", "نمی خوام", "نمیخواهم", "نمی خواهم", "نمیخام", "نمی خوامش",
                "نه", "نکن", "نگو", "نخر", "نیست", "بدون", "خاموش", "قطع", "غیرفعال", "غیر فعال", "حذف", "مشکل", "خراب", "ارور",
                "no", "not", "never", "dont", "don t", "without", "disable", "disconnect", "turn off", "remove", "error",
                "problem", "broken", "slow", "leak", "troubleshoot")) return false;
        if (!Has(padded, "vpn", "v p n", "وی پی ان", "ویپیان", "فیلترشکن", "فیلتر شکن", "پوتیو", "potio", "potiovpn")) return false;

        if (normalized is "vpn" or "v p n" or "وی پی ان" or "ویپیان" or "فیلترشکن" or "فیلتر شکن" or
            "پوتیو" or "پوتیو وی پی ان" or "potio" or "potio vpn" or "potiovpn" or "potiovpn bot" or "potio vpn bot") return true;

        if (Has(padded, "معرفی", "پیشنهاد", "خرید", "بخرم", "بخر", "قیمت", "تعرفه", "اشتراک",
                "میخوام", "می خوام", "میخواهم", "می خواهم", "دارید", "داری", "بهترین", "خوب", "مناسب",
                "recommend", "suggest", "introduce", "buy", "purchase", "price", "prices", "plan", "plans", "subscription", "need", "want", "best", "good", "show me")) return true;
        // Educational questions about VPN in general are not promotional requests.
        return Has(padded, "پوتیو", "potio", "potiovpn") &&
            Has(padded, "چیه", "چیست", "در مورد", "درباره", "راجب", "بگو", "about", "what is", "tell me");
    }
}
