using Shabpa.Core;
using Xunit;

namespace Shabpa.Tests;

public class VisualLifetimeTests
{
    [Fact]
    public void Subtabs_do_not_allocate_until_first_open_and_keep_drafts()
    {
        var creations = 0;
        var page = new LazyTab<object>(() => { creations++; return new object(); });
        Assert.Null(page.Value);
        Assert.Equal(0, creations);
        var initial = page.Get(100);
        page.Select();
        page.Leave(200);
        Assert.Null(page.TakeIdle(600_000, false)); // stateful even hours later
        Assert.Same(initial, page.Get(600_000));
        Assert.Equal(1, creations);
    }

    [Fact]
    public void Stateful_page_can_trim_derived_visuals_without_losing_instance_or_selection()
    {
        var page = new LazyTab<object>(() => new object());
        var state = page.Get(0);
        page.Select();
        Assert.False(page.IsDetachedIdle(600_000, false));
        page.Leave(100);
        Assert.False(page.IsDetachedIdle(30_099, false));
        Assert.False(page.IsDetachedIdle(30_100, true));
        Assert.True(page.IsDetachedIdle(30_100, false));
        Assert.Null(page.TakeIdle(30_100, false));
        Assert.Same(state, page.Get(30_100));
        page.Select();
        Assert.False(page.IsDetachedIdle(100_000, false));
    }

    [Fact]
    public void Only_audited_detached_subtab_is_recreated_after_idle()
    {
        var creations = 0;
        var page = new LazyTab<object>(() => { creations++; return new object(); }, true);
        var initial = page.Get(0);
        page.Select();
        Assert.Null(page.TakeIdle(60_000, false)); // selected
        page.Leave(60_000);
        Assert.Null(page.TakeIdle(89_999, false));
        Assert.Null(page.TakeIdle(90_000, true)); // still in visual tree
        Assert.Same(initial, page.TakeIdle(90_000, false));
        Assert.Null(page.Value);
        Assert.NotSame(initial, page.Get(91_000));
        Assert.Equal(2, creations);
    }

    [Theory]
    [InlineData(true, false, 200000, false)]
    [InlineData(false, true, 200000, false)]
    [InlineData(false, false, 149999, false)]
    [InlineData(false, false, 150000, true)]
    public void Long_hidden_release_never_runs_when_visible_busy_or_too_soon(bool shown, bool busy, long age, bool expected)
        => Assert.Equal(expected, VisualLifetime.CanReleaseHidden(shown, busy, age));

    [Theory]
    [InlineData(true, true, true, true, 60000, false)]
    [InlineData(false, false, false, false, 30000, true)]
    [InlineData(false, true, true, false, 30000, true)] // collapsed but loaded card
    [InlineData(false, true, false, false, 60000, false)] // wait for deep-hidden
    [InlineData(false, true, false, true, 150000, true)]
    [InlineData(false, true, true, true, 29999, false)]
    public void Decoration_release_respects_visibility_idle_and_host(bool visible, bool loaded, bool shown, bool deep, long age, bool expected)
        => Assert.Equal(expected, VisualLifetime.CanReleaseArt(visible, loaded, shown, deep, age));

    [Theory]
    [InlineData(true, true, true, true, true, true)]
    [InlineData(true, true, true, false, true, false)] // a covered RGB preview
    [InlineData(true, true, true, false, false, true)] // visible on another monitor
    [InlineData(true, true, false, true, false, false)] // minimized, even if still loaded
    [InlineData(true, false, true, true, false, false)] // hidden subpage
    [InlineData(false, true, true, true, false, false)] // a detached control
    public void Page_visual_work_requires_a_displayed_page(bool loaded, bool visible, bool shown, bool active,
        bool foregroundOnly, bool expected)
        => Assert.Equal(expected, VisualLifetime.CanRunPageVisualWork(loaded, visible, shown, active, foregroundOnly));

    [Fact]
    public void Visual_operation_scope_guards_nested_download_and_modal_lifetimes()
    {
        var gate = new VisualOperationGate();
        Assert.False(gate.Busy);
        var outer = gate.Enter();
        var inner = gate.Enter();
        Assert.True(gate.Busy);
        inner.Dispose();
        inner.Dispose(); // an old cancellation/finally cannot prematurely drop the outer guard
        Assert.True(gate.Busy);
        outer.Dispose();
        Assert.False(gate.Busy);
    }

    [Theory]
    [InlineData("home", true, false, true, true, true, true)]
    [InlineData("playtime", true, false, true, false, false, true)]
    [InlineData("home", false, false, true, true, true, false)]
    [InlineData("home", true, true, true, true, true, false)]
    [InlineData("home", true, false, false, true, true, false)]
    [InlineData("playtime", true, false, true, false, true, false)]
    [InlineData("settings", true, false, true, true, true, false)]
    [InlineData("rewards", true, false, true, true, true, true)]
    [InlineData("rewards", true, true, true, true, true, false)]
    [InlineData("rewards", true, false, false, false, false, false)]
    [InlineData("ping", true, false, true, false, false, true)]
    [InlineData("ping", true, false, false, false, false, false)]
    [InlineData("ping", false, false, true, true, true, false)]
    public void Root_hibernation_only_accepts_audited_snapshot_after_hidden_gate(string key, bool hidden,
        bool busy, bool snapshot, bool active, bool attached, bool expected)
        => Assert.Equal(expected, VisualLifetime.CanHibernateRoot(key, hidden, busy, snapshot, active, attached));

    [Theory]
    [InlineData("donate", true)]
    [InlineData("kit", true)]
    [InlineData("home", false)]
    [InlineData("settings", false)]
    [InlineData("tasks", false)]
    [InlineData("files", false)]
    [InlineData("support", false)]
    [InlineData("rgb", false)]
    [InlineData("update", false)]
    [InlineData("system", false)]
    public void Background_trimming_does_not_discard_page_drafts(string key, bool expected)
        => Assert.Equal(expected, VisualLifetime.CanDiscardMainPage(key));
}
