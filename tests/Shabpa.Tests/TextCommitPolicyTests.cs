using System.IO;
using Shabpa.Core;
using Xunit;

namespace Shabpa.Tests;

public sealed class TextCommitPolicyTests
{
    [Theory]
    [InlineData(true,true,false,false,false,false,true)]
    [InlineData(false,true,false,false,false,false,false)]
    [InlineData(true,false,false,false,false,false,false)]
    [InlineData(true,true,true,false,false,false,false)]
    [InlineData(true,true,false,true,false,false,false)]
    [InlineData(true,true,false,false,true,false,false)]
    [InlineData(true,true,false,false,false,true,false)]
    public void Only_plain_single_editable_noncomposing_Enter_commits(bool enter,bool unmodified,bool repeat,bool multiline,bool readOnly,bool composing,bool expected)
        => Assert.Equal(expected,TextCommitPolicy.Allows(enter,unmodified,repeat,multiline,readOnly,composing));

    private static string Source(string file)
    {
        var dir=new DirectoryInfo(AppContext.BaseDirectory);
        while(dir is not null && !File.Exists(Path.Combine(dir.FullName,"Shabpa.slnx")))dir=dir.Parent;
        return File.ReadAllText(Path.Combine(dir!.FullName,"src","Shabpa",file));
    }

    [Fact]
    public void Connection_hostname_uses_same_validating_and_cancellable_start_as_button()
    {
        var page=Source("Pages/ConnectionDiagnosticsPage.cs");
        Assert.Contains("_start.Click += async (_, _) => await Run();",page);
        Assert.Contains("TextCommit.Bind(_host, _start);",page);
        Assert.Contains("if (_job is not null) return;",page);
        Assert.Contains("ConnectionDiagnostics.Host(Latin(_host.Text))",page);
        Assert.Contains("_start.IsEnabled = false; _cancel.IsEnabled = true; _host.IsEnabled = false;",page);
        Assert.Contains("_cancel.Click += (_, _) => _job?.Cancel();",page);
        Assert.Contains("CancellationTokenSource(TimeSpan.FromSeconds(10))",page);
    }

    [Fact]
    public void Weather_search_only_flushes_pending_debounce_and_focus_uses_local_timer_button()
    {
        var weather=Source("Pages/WeatherPage.cs");
        Assert.Contains("TextCommit.Bind(_search, async () =>",weather);
        Assert.Contains("}, () => !_disabled && _debounce.IsEnabled && _search.Text.Trim().Length >= 2);",weather);
        Assert.Contains("_debounce.Stop();",weather);
        var task=Source("Pages/TasksPage.cs");
        Assert.Contains("if (Hub.Focus.Phase == FocusPhase.Idle) Hub.Focus.Start(DateTime.Now, _task.Text)",task);
        Assert.Contains("TextCommit.Bind(_task, _start);",task);
    }

    [Fact]
    public void Field_binding_checks_IME_and_button_availability_without_global_submit()
    {
        var helper=Source("Core/TextCommit.cs");
        Assert.Contains("button.IsEnabled && button.IsVisible",helper);
        Assert.Contains("!field.IsKeyboardFocused || !field.IsEnabled || !field.IsVisible",helper);
        Assert.Contains("TextCompositionManager.PreviewTextInputStartEvent",helper);
        Assert.Contains("TextCompositionManager.PreviewTextInputUpdateEvent",helper);
        Assert.Contains("TextCompositionManager.PreviewTextInputEvent",helper);
        Assert.Contains("button.RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent, button))",helper);
        Assert.DoesNotContain("Application.Current",helper);
    }
}
