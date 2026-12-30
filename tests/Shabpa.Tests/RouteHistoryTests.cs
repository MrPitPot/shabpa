using System.Windows.Input;
using Shabpa.Core;
using Xunit;

namespace Shabpa.Tests;

public class RouteHistoryTests
{
    [Theory]
    [InlineData(Key.BrowserBack, ModifierKeys.None, true)]
    [InlineData(Key.Left, ModifierKeys.Alt, true)]
    [InlineData(Key.Back, ModifierKeys.None, false)]
    [InlineData(Key.Left, ModifierKeys.None, false)]
    [InlineData(Key.Right, ModifierKeys.Alt, false)]
    [InlineData(Key.Left, ModifierKeys.Control | ModifierKeys.Alt, false)]
    public void Only_explicit_back_gestures(Key key, ModifierKeys modifiers, bool expected)
        => Assert.Equal(expected, MainWindow.IsBackGesture(key, modifiers));

    [Theory]
    [InlineData(Key.Enter,ModifierKeys.None,false,false,false,true)]
    [InlineData(Key.Enter,ModifierKeys.None,true,false,false,false)]
    [InlineData(Key.Enter,ModifierKeys.Shift,false,false,false,false)]
    [InlineData(Key.Enter,ModifierKeys.None,false,true,false,false)]
    [InlineData(Key.Enter,ModifierKeys.None,false,false,true,false)]
    [InlineData(Key.Space,ModifierKeys.None,false,false,false,false)]
    [InlineData(Key.ImeProcessed,ModifierKeys.None,false,false,false,false)]
    [InlineData(Key.DeadCharProcessed,ModifierKeys.None,false,false,false,false)]
    public void Enter_only_single_line_plain_nonrepeat_editable_field(Key key,ModifierKeys mods,bool repeat,bool multiline,bool readOnly,bool expected)
        => Assert.Equal(expected,TextCommit.CanCommit(key,mods,repeat,multiline,readOnly));

    [Fact]
    public void Enter_is_not_a_commit_during_IME_composition()
        => Assert.False(TextCommit.CanCommit(Key.Enter,ModifierKeys.None,false,false,false,composing:true));
}
