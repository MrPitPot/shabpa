using System.Windows;
using System.Windows.Controls;
using Shabpa.Core;
using Shabpa.Kit;

namespace Shabpa;

/// <summary>The animated backdrop of a bought premium theme: one layer behind the pages, swapped when the theme changes.</summary>
public partial class MainWindow
{
    private ThemeScene? _scene;

    internal void RefreshThemeMotion()
    {
        _scene?.RefreshRenderingMode();
        if (!Motion.RichEnabled) { FinishDrawerTransitions(); SettleDisclosureArrows(); StopDrawingProbes(); }
    }

    /// <summary>Test aid: which backdrop is on (None when the theme has none).</summary>
    public Scene SceneKind => _scene?.Kind ?? Scene.None;

    private void UpdateScene()
    {
        if (_startupVisuals.Pending) return; // use the current theme when the window first shows
        var want = PremiumTheme.Find(Ui.BaseTheme.Key)?.Scene ?? Scene.None;
        if (want == SceneKind) return;
        if (_scene is not null) { Root.Children.Remove(_scene); _scene = null; }
        // The departed scene and gallery cache must not retain old decoded artwork.
        // Visible gallery cards keep their own image sources; no forced GC or quality change.
        ThemeScene.TrimArtworkCache();
        ScheduleResourceSample("theme-switch");
        if (want == Scene.None) return;
        _scene = new ThemeScene(want) { Veiled = true };
        // above the Mica veil (which would wash it out) and below the frame with the sidebar and pages
        Root.Children.Insert(Math.Min(1, Root.Children.Count), _scene);
    }
}
