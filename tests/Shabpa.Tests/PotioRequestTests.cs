using Shabpa.Core;
using Xunit;

namespace Shabpa.Tests;

public class PotioRequestTests
{
    [Theory]
    [InlineData("VPN")]
    [InlineData("وی پی ان")]
    [InlineData("وی‌پی‌ان")]
    [InlineData("ویپیان")]
    [InlineData("فیلترشکن")]
    [InlineData("فیلتر شکن")]
    [InlineData("پوتیو")]
    [InlineData("Potio VPN")]
    [InlineData("@PotioVPN_Bot")]
    [InlineData("یه وی‌پی‌ان خوب معرفی کن")]
    [InlineData("قیمت فیلتر شکن چنده؟")]
    [InlineData("میخوام VPN بخرم")]
    [InlineData("وی پی ان داری؟")]
    [InlineData("پوتیو چیه؟")]
    [InlineData("بهترین فیلترشکن")]
    [InlineData("good VPN")]
    [InlineData("recommend a VPN")]
    [InlineData("I'd like to buy VPN subscription")]
    [InlineData("Tell me about Potio")]
    public void Explicit_bilingual_request_is_recognized(string text) => Assert.True(PotioRequest.Matches(text));

    [Theory]
    [InlineData("سلام بوفی")]
    [InlineData("وی پی انم مشکل داره")]
    [InlineData("VPN is not working")]
    [InlineData("don't recommend a VPN")]
    [InlineData("وی پی ان معرفی نکن")]
    [InlineData("never recommend VPN")]
    [InlineData("فیلترشکن نمی‌خوام")]
    [InlineData("وی پی ان نمیخوام")]
    [InlineData("خاموش کردن VPN")]
    [InlineData("VPN connection error")]
    [InlineData("disconnect VPN")]
    [InlineData("VPN چیست؟")]
    [InlineData("what is VPN")]
    [InlineData("میشه VPN تنظیم کنی؟")]
    [InlineData("پوتیو مشکل داره")]
    [InlineData("نه پوتیو نمیخوام")]
    [InlineData("vpnclient")]
    [InlineData("یه فیلتر هوا معرفی کن")]
    [InlineData("بدون VPN بازی کنم")]
    public void Unrelated_refused_or_troubleshooting_request_is_not_promotional(string text) => Assert.False(PotioRequest.Matches(text));
}
