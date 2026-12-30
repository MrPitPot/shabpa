using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Shabpa.Core;
using Shabpa.Pages;

namespace Shabpa.Tests;

/// <summary>Drives the real tab control inside a real WPF window on an STA thread.</summary>
[Collection("Wpf")]
public class TabsTests
{
    private sealed class Dummy(string title) : PageBase
    {
        public override string PageTitle => title;
        public override string PageSubtitle => "sub-" + title;
        public int Refreshed;
        public override void Refresh() => Refreshed++;
        public Dummy Init()
        {
            Content = new TextBlock { Text = title };
            return this;
        }
    }

    private sealed class Tabs : TabsPage
    {
        public readonly Dummy A = new Dummy("A").Init(), B = new Dummy("B").Init(), C = new Dummy("C").Init();
        public override string PageTitle => "T";

        public Tabs()
        {
            Add("a", "A", A);
            Add("b", "B", B);
            Add("c", "C", C);
        }
    }

    private sealed class NestedTabs : TabsPage
    {
        public readonly Tabs Inner = new();
        public override string PageTitle => "Outer";
        public NestedTabs()
        {
            Add("first", "First", new Dummy("First").Init());
            Add("diagnostics", "Diagnostics", Inner);
            Aliases["legacy"] = "diagnostics";
        }
    }

    [Fact]
    public void Nested_routes_and_legacy_aliases_select_and_preserve_the_intended_tab()
    {
        OnSta(() =>
        {
            EnsureApp();
            var tabs = new NestedTabs();
            Assert.Equal("first", tabs.SelectedKey);
            tabs.SelectPath(["legacy", "b"]);
            Assert.Equal("diagnostics", tabs.SelectedKey);
            Assert.Equal("b", tabs.Inner.SelectedKey);
            tabs.Select("first");
            tabs.Select("diagnostics");
            Assert.Equal("b", tabs.Inner.SelectedKey);
            tabs.SelectPath(["diagnostics", "missing"]);
            Assert.Equal("b", tabs.Inner.SelectedKey);
            tabs.SelectPath(["missing", "a"]);
            Assert.Equal("diagnostics", tabs.SelectedKey);
            Assert.Equal("b", tabs.Inner.SelectedKey);
        });
    }

    private sealed class LazyProbe : TabsPage
    {
        internal int FirstBuilt, DraftBuilt, GalleryBuilt;
        internal LazyProbe()
        {
            Add("first", "First", () => { FirstBuilt++; return new Dummy("First").Init(); });
            Add("draft", "Draft", () => { DraftBuilt++; return new Dummy("Draft").Init(); });
            Add("gallery", "Gallery", () => { GalleryBuilt++; return new Dummy("Gallery").Init(); }, discardable: true);
        }
    }

    [Fact]
    public void Real_tab_control_only_builds_the_selected_factory_and_preserves_drafts_when_trimming()
    {
        OnSta(() =>
        {
            EnsureApp();
            var tabs = new LazyProbe();
            Assert.Equal(1, tabs.FirstBuilt);
            Assert.Equal(0, tabs.DraftBuilt);
            Assert.Equal(0, tabs.GalleryBuilt);
            tabs.Select("draft");
            Assert.Equal(1, tabs.DraftBuilt);
            tabs.Select("gallery");
            Assert.Equal(1, tabs.GalleryBuilt);
            tabs.Select("first");
            tabs.TrimInactiveTabs(Environment.TickCount64 + 60_000);
            tabs.Select("draft");
            Assert.Equal(1, tabs.DraftBuilt);
            tabs.Select("gallery");
            Assert.Equal(2, tabs.GalleryBuilt);
            tabs.TrimInactiveTabs(Environment.TickCount64 + 60_000);
            Assert.Equal(2, tabs.GalleryBuilt); // current page cannot be evicted
        });
    }

    private static void OnSta(Action test)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { test(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) throw new Exception("STA test failed", error);
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    private static Application EnsureApp()
    {
        StaRunner.EnsureApp(); // every test thread gets its own live brushes (see there)
        return Application.Current;
    }

    [Fact]
    public void Clicking_a_tab_shows_that_tab_and_only_that_tab()
    {
        OnSta(() =>
        {
            EnsureApp();
            // Pages reach the hub for the sensor snapshot when a tab is shown.
            _ = new Hub(new Store(Path.Combine(Path.GetTempPath(), "shabpa-tabs-" + Guid.NewGuid().ToString("N"))), dryRun: true, demo: true);
            var tabs = new Tabs();
            var window = new Window { Content = tabs, Width = 600, Height = 400 };
            window.Show();
            window.UpdateLayout();
            try
            {
                var host = Descendants<ContentControl>(tabs).First(c => c.Content is PageBase);
                Assert.Same(tabs.A, host.Content);

                var radios = Descendants<RadioButton>(tabs).ToList();
                Assert.Equal(3, radios.Count);
                Assert.True(radios[0].IsChecked);

                radios[2].IsChecked = true; // what a click does
                window.UpdateLayout();
                Assert.Same(tabs.C, host.Content);
                Assert.False(radios[0].IsChecked);

                radios[0].IsChecked = true;
                window.UpdateLayout();
                Assert.Same(tabs.A, host.Content);
                Assert.Equal("sub-A", tabs.PageSubtitle);

                tabs.Select("b");
                Assert.Same(tabs.B, host.Content);
                Assert.True(radios[1].IsChecked);
                Assert.False(radios[0].IsChecked);
            }
            finally
            {
                window.Close();
            }
        });
    }
}
