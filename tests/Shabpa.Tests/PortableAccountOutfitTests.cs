using Shabpa.Core;
using Xunit;

namespace Shabpa.Tests;

public sealed class PortableAccountOutfitTests
{
    [Fact]
    public void VerifiedAccountLookIsSessionOnlyAndCannotGrantUnownedOrMismatchedItems()
    {
        var original=BoofiOutfit.Current.ToDictionary(x=>x.Key,x=>x.Value);
        var local=new Dictionary<string,string>{{"fur",BoofiCatalog.DefaultFur}};
        var wallet=new PortableWallet(true,new string('a',32),100,["hat-earflap"],"3.20.27-wallet-preview-1");
        try
        {
            BoofiOutfit.Set(local);
            var bad=new PortableLookSnapshot(wallet.WalletId,1,new(new(){{"hat","hat-cap"}},null));
            Assert.False(BoofiOutfit.UseVerifiedAccount(wallet,bad));
            var wrong=new PortableLookSnapshot(new string('b',32),1,new(new(){{"hat","hat-earflap"}},null));
            Assert.False(BoofiOutfit.UseVerifiedAccount(wallet,wrong));
            var good=new PortableLookSnapshot(wallet.WalletId,1,new(new(){{"hat","hat-earflap"}},null));
            Assert.True(BoofiOutfit.UseVerifiedAccount(wallet,good));
            Assert.Equal("hat-earflap",BoofiOutfit.Current["hat"]);
            Assert.False(local.ContainsKey("hat"));
            Assert.Equal(100,wallet.Balance);
            BoofiOutfit.ClearVerifiedAccount();
            Assert.Equal(BoofiCatalog.DefaultFur,BoofiOutfit.Current["fur"]);
            Assert.False(BoofiOutfit.Current.ContainsKey("hat"));
            Assert.True(BoofiOutfit.UseVerifiedAccount(wallet,good));
            BoofiOutfit.Set(local);
            Assert.False(BoofiOutfit.Current.ContainsKey("hat"));
        }
        finally {BoofiOutfit.ClearVerifiedAccount();BoofiOutfit.Set(original);}
    }
}
