using Shabpa.Core;
using System.Windows.Input;

namespace Shabpa.Tests;

public class PrintScreenFallbackTests
{
    [Theory]
    [InlineData(0, 22631, false)]
    [InlineData(0, 26100, false)]
    [InlineData(1, 19045, true)]
    [InlineData(1, 22621, true)]
    [InlineData(1, 26100, true)]
    [InlineData(null, 19045, false)]
    [InlineData(null, 22621, false)]
    [InlineData(null, 22631, true)]
    [InlineData(null, 26100, true)]
    [InlineData(2, 26100, false)]
    [InlineData("1", 26100, false)]
    public void The_windows_preference_is_respected(object? preference, int build, bool expected)
        => Assert.Equal(expected, PrintScreenFallback.SnippingEnabled(preference, build));

    [Theory]
    [InlineData(PrintScreenFallback.KeyUp, PrintScreenFallback.Snapshot, true, true, true, false, false, false, true)]
    [InlineData(PrintScreenFallback.KeyDown, PrintScreenFallback.Snapshot, true, true, true, false, false, false, false)]
    [InlineData(PrintScreenFallback.SysKeyUp, PrintScreenFallback.Snapshot, true, true, true, false, false, false, false)]
    [InlineData(PrintScreenFallback.KeyUp, 0x41, true, true, true, false, false, false, false)]
    [InlineData(PrintScreenFallback.KeyUp, PrintScreenFallback.Snapshot, false, true, true, false, false, false, false)]
    [InlineData(PrintScreenFallback.KeyUp, PrintScreenFallback.Snapshot, true, false, true, false, false, false, false)]
    [InlineData(PrintScreenFallback.KeyUp, PrintScreenFallback.Snapshot, true, true, false, false, false, false, false)]
    [InlineData(PrintScreenFallback.KeyUp, PrintScreenFallback.Snapshot, true, true, true, true, false, false, false)]
    [InlineData(PrintScreenFallback.KeyUp, PrintScreenFallback.Snapshot, true, true, true, false, true, false, false)]
    [InlineData(PrintScreenFallback.KeyUp, PrintScreenFallback.Snapshot, true, true, true, false, false, true, false)]
    public void Only_the_focused_elevated_bare_key_release_needs_the_fallback(int message, int key,
        bool elevated, bool foreground, bool enabled, bool modifiers, bool alt, bool modifiedPress, bool expected)
        => Assert.Equal(expected, PrintScreenFallback.ShouldOpenSnip(message, key, elevated, foreground, enabled, modifiers, alt, modifiedPress));

    [Fact]
    public void Bare_snapshot_still_cannot_be_a_global_shabpa_hotkey()
        => Assert.Null(Hotkey.From(ModifierKeys.None, Key.Snapshot));
}
