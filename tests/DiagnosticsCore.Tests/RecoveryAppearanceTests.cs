using System;
using System.IO;
using Shabpa.Core;
using Xunit;

namespace Shabpa.Tests;

public sealed class RecoveryAppearanceTests
{
    [Fact]
    public void RecoveryOnlyReadsCosmeticSettingsAndDoesNotModifyProfile()
    {
        WithFolder(folder =>
        {
            string file = Path.Combine(folder, "state.json");
            string json = """{"settings":{"language":"EN","theme":"RainGlass","background":"C:/untrusted/theme","Animations":true},"untrusted":"ignore"}""";
            File.WriteAllText(file, json);
            var style = RecoveryAppearance.Read(folder);
            Assert.True(style.English); Assert.Equal("rainglass", style.ThemeKey);
            Assert.Equal(json, File.ReadAllText(file));
            Assert.Single(Directory.GetFiles(folder));
            Assert.False(style.WithLanguageOverride("fa"));
            Assert.True(style.WithLanguageOverride("en"));
            Assert.True(style.WithLanguageOverride("unknown"));
        });
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("{\"Settings\":false}")]
    [InlineData("{\"Settings\":{\"Theme\":\"../unsafe.xaml\",\"Language\":false}}")]
    [InlineData("{\"Settings\":{\"Theme\":42}}")]
    public void InvalidOrUntrustedSettingFallsBackWithoutCreatingFiles(string json)
    {
        WithFolder(folder =>
        {
            string file = Path.Combine(folder, "state.json");
            File.WriteAllText(file, json);
            Assert.Equal(RecoveryAppearance.Default, RecoveryAppearance.Read(folder));
            Assert.Equal(json, File.ReadAllText(file));
            Assert.Single(Directory.GetFiles(folder));
        });
    }

    [Theory]
    [InlineData("white", true)]
    [InlineData("night", false)]
    [InlineData("rainglass", false)]
    public void SavedKnownPaletteKeysRemainCosmeticAndLanguageOverrideWorks(string theme, bool english)
    {
        WithFolder(folder =>
        {
            File.WriteAllText(Path.Combine(folder, "state.json"),
                "{\"Settings\":{\"Theme\":\"" + theme + "\",\"Language\":\"" + (english ? "en" : "fa") + "\"}}");
            var style = RecoveryAppearance.Read(folder);
            Assert.Equal(theme, style.ThemeKey);
            Assert.Equal(english, style.English);
            Assert.Equal(english, style.WithLanguageOverride(null));
        });
    }

    [Fact]
    public void MissingAndOversizedStateAreBoundedAndReadOnly()
    {
        WithFolder(folder =>
        {
            Assert.Equal(RecoveryAppearance.Default, RecoveryAppearance.Read(folder));
            Assert.Empty(Directory.GetFiles(folder));
            var file = Path.Combine(folder, "state.json");
            using (var stream = File.Create(file)) stream.SetLength(RecoveryAppearance.FileLimit + 1);
            Assert.Equal(RecoveryAppearance.Default, RecoveryAppearance.Read(folder));
            Assert.Equal(RecoveryAppearance.FileLimit + 1, new FileInfo(file).Length);
            Assert.Single(Directory.GetFiles(folder));
        });
    }

    [Fact]
    public void SlowAppearanceReadCannotHoldRecoveryStartup()
    {
        using var blocked = new System.Threading.ManualResetEventSlim(false);
        using var complete = new System.Threading.ManualResetEventSlim(false);
        try
        {
            var result = RecoveryAppearance.ReadWithDeadline(() =>
            {
                try { blocked.Wait(); return new RecoveryAppearance(true, "white"); }
                finally { complete.Set(); }
            }, 20);
            Assert.Equal(RecoveryAppearance.Default, result);
            Assert.False(complete.IsSet);
        }
        finally
        {
            blocked.Set();
            Assert.True(complete.Wait(TimeSpan.FromSeconds(3)));
        }
        Assert.Equal(RecoveryAppearance.Default, RecoveryAppearance.ReadWithDeadline(() => throw new IOException(), 1000));
    }

    private static void WithFolder(Action<string> run)
    {
        var folder = Path.Combine(Path.GetTempPath(), "shabpa-recovery-appearance-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try { run(folder); }
        finally { Directory.Delete(folder, true); }
    }
}
