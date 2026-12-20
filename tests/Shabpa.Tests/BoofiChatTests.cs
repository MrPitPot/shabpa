using Shabpa.Core;
using Xunit;
namespace Shabpa.Tests;
public class BoofiChatTests
{
    [Theory]
    [InlineData("گزارش بازی‌ها","playtime")]
    [InlineData("زمان‌بندی","download")]
    [InlineData("  Game REPORT!","playtime")]
    [InlineData("open schedule","download")]
    [InlineData("shutdown",null)]
    [InlineData("زمان بندی و خاموش کن",null)]
    [InlineData("download steam",null)]
    [InlineData("رمز من",null)]
    public void AllowList(string phrase,string? expected)
    {
        foreach(bool en in new[]{true,false}) Assert.Equal(expected,new BoofiChat().Reply(phrase,en).Page);
    }
    [Fact] public void Variety()
    {
        var b=new BoofiChat();
        Assert.NotEqual(b.Reply("سلام",false).Text,b.Reply("درود",false).Text);
        Assert.Contains("جوک",b.Reply("help",false).Text);
        Assert.Contains("joke",b.Reply("کمک",true).Text);
    }
}
