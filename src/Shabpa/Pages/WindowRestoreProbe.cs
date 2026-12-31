#if DEBUG || SHABPA_TESTHOOKS
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Shabpa.Kit;
using Shabpa.Core;
using WF = System.Windows.Forms;

namespace Shabpa.Pages;

internal static class WindowRestoreProbe
{
    public static async Task Run(App app, MainWindow window, string report, int rounds, int hiddenMs, int inspectMs, bool checkPresent, bool checkCompatibility)
    {
        int frames = 0;
        EventHandler onFrame = (_, _) => frames++;
        var start = Stopwatch.GetTimestamp();
        var heartbeat = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(50) };
        double maxGap = 0;
        heartbeat.Tick += (_, _) =>
        {
            var now = Stopwatch.GetTimestamp();
            maxGap = Math.Max(maxGap, Stopwatch.GetElapsedTime(start, now).TotalMilliseconds);
            start = now;
        };
        void Write(string line) => File.AppendAllText(report, line + Environment.NewLine);
        int exitCode = 1;
        try
        {
            await Task.Delay(1000);
            window.HideTourOfferNow();
            if (Environment.GetEnvironmentVariable("SHABPA_QA_STALL") == "1")
            {
                Core.UiWatchdog.CaptureStacks = false;
                Core.UiWatchdog.Start(window.Dispatcher, () => "test");
            }
            var root = (Grid)window.CaptureRoot;
            var scene = root.Children.OfType<ThemeScene>().SingleOrDefault();
            var tier = RenderCapability.Tier >> 16;
            Write($"START theme={Hub.I.Settings.Theme} tier={tier} active={window.IsActive} motion={Motion.Enabled} software={Hub.I.Settings.SoftwareRender} children={scene?.Children.Count ?? 0}");
            if (!window.IsActive || (scene is not null && scene.Children.Count == 0))
                throw new InvalidOperationException("The window or its theme did not become active.");

            if (Hub.I.Settings.Theme == "rainglass" && scene?.Kind != Core.Scene.Rain)
                throw new InvalidOperationException("Requested rain scene missing.");
            if (scene != null) await scene.VerifyRainMotion();

            Border? marker = null;
            Window? focusTarget = null;
            if (checkPresent)
            {
                marker = new Border
                {
                    Width = 18, Height = 18, Margin = new Thickness(48, 18, 48, 18),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
                    IsHitTestVisible = false,
                };
                root.Children.Add(marker);
                focusTarget = new Window
                {
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = window.Left + 32, Top = window.Top + 72,
                    WindowStyle = WindowStyle.ToolWindow, ResizeMode = ResizeMode.NoResize,
                    Width = 145, Height = 70, ShowInTaskbar = false, ShowActivated = false, Title = "Restore probe focus",
                };
                if (!await SamplePresented(marker, Colors.Orange, Write))
                    throw new InvalidOperationException("The marker was not visible on the desktop before the first tray restore.");
            }
            using var menu = checkCompatibility
                ? Tray.BuildMenu(app.ShowWindow, () => { }, new WF.ToolStripMenuItem(), app.ToggleDisplayCompatibility)
                : null;
            void ToggleFromMenu() => menu!.Items.OfType<WF.ToolStripMenuItem>().Single(item =>
                item.Text == L.T("تغییر حالت سازگاری تصویر", "Toggle display compatibility")).PerformClick();
            if (checkCompatibility)
            {
                if (PresentationSource.FromVisual(window) is not HwndSource { CompositionTarget: { } target } ||
                    target.RenderMode != RenderMode.Default || Motion.ProcessSoftwareRendering)
                    throw new InvalidOperationException("The compatibility check must start on the default render path.");

                // Interrupt automatic recovery with two real menu commands. No
                // driver, address or route is changed by the synthetic burst.
                window.RecoverSwapChain((1280, 720));
                if (!Motion.SoftwareRendering) throw new InvalidOperationException("No temporary recovery");
                ToggleFromMenu();
                if (Motion.SoftwareRendering) throw new InvalidOperationException("Manual default lost");
                ToggleFromMenu();
                await Task.Run(() => Parallel.For(0, 100000, _ => SensorHub.Changes.Notify(Environment.TickCount64)));
                await Task.Delay(2100);
                scene?.VerifySoftwarePoster();
                if (target.RenderMode != RenderMode.SoftwareOnly || !Motion.SoftwareRendering ||
                    marker is not null && !await SamplePresented(marker, Colors.DeepSkyBlue, Write))
                    throw new InvalidOperationException("Failed to render in window compatibility mode.");
                ToggleFromMenu();
                if (target.RenderMode != RenderMode.Default || Motion.SoftwareRendering ||
                    marker is not null && !await SamplePresented(marker, Colors.OrangeRed, Write))
                    throw new InvalidOperationException("Failed to render again on the default path.");
                window.RecoverSwapChain((1280, 720));
                if (Motion.SoftwareRendering) throw new InvalidOperationException("Manual default overridden");
                if (scene is not null) { await Task.Delay(900); await scene.VerifyRainMotion(); }
                Write("PASS tray command, stale retry cancellation, synthetic burst, software and default paths");
            }

            heartbeat.Start();
            start = Stopwatch.GetTimestamp();
            CompositionTarget.Rendering += onFrame;
            var title = (TextBlock)window.FindName("PageTitle");
            var firstModule = window.ShownKeys().FirstOrDefault(key => key != "home");
            if (firstModule is null) throw new InvalidOperationException("No enabled navigation module.");
            window.RevealFeatureNavigation(firstModule);
            await Task.Delay(150);
            var targets = new[] { window.NavigationButton("home"), window.NavigationButton(firstModule) };
            if (targets.Any(button => !button.IsVisible)) throw new InvalidOperationException("Navigation controls are missing.");
            for (var i = 0; i < rounds; i++)
            {
                var plate = scene is { Children.Count: > 0 } ? scene.Children[0] : null;
                var minimize = !checkPresent && i % 2 == 0;
                if (minimize) SystemCommands.MinimizeWindow(window);
                else window.Close(); // closing the window runs the normal hide-to-tray handler
                await Task.Delay(hiddenMs);
                if (minimize ? window.WindowState != WindowState.Minimized : window.IsVisible)
                    throw new InvalidOperationException("The requested hide operation did not take effect.");

                var before = frames;
                var restored = Stopwatch.StartNew();
                if (minimize) SystemCommands.RestoreWindow(window);
                else Tray.OpenFromIcon(app.ShowWindow, probe: true);
                if (Environment.GetEnvironmentVariable("SHABPA_QA_STALL") == "1" && i == 0) Thread.Sleep(3200);
                await Task.Delay(400);
                var foreground = Core.Native.GetForegroundWindow();
                bool local = Core.Native.GetWindowThreadProcessId(foreground, out var owner) != 0 && owner == Environment.ProcessId;
                Write($"FOCUS cycle={i+1} main={window.IsActive} local={local} owl={app.Windows.OfType<DesktopBoofi>().Any(o => o.IsActive)}");
                if (!window.IsVisible || !window.IsEnabled || window.WindowState == WindowState.Minimized ||
                    !window.IsActive || frames <= before || (scene is not null && scene.Children.Count == 0))
                    throw new InvalidOperationException($"Restore failed at cycle {i + 1}: visible={window.IsVisible}, enabled={window.IsEnabled}, active={window.IsActive}, state={window.WindowState}, frames={frames - before}, children={scene?.Children.Count ?? 0}.");

                if (scene != null) await scene.VerifyRainMotion();

                if (marker is not null && focusTarget is not null)
                {
                    // Record all three states even when the foreground pixels fail to update.
                    var presented = await SamplePresented(marker, Colors.Lime, Write);
                    focusTarget.Show();
                    focusTarget.Activate();
                    var background = await SamplePresented(marker, Colors.Cyan, Write);
                    var inactive = !window.IsActive && focusTarget.IsActive;
                    focusTarget.Hide();
                    window.Activate();
                    var refocused = await SamplePresented(marker, Colors.Magenta, Write);
                    Write($"PRESENT {i + 1} tray restored={presented} inactive={inactive && background} refocused={window.IsActive && refocused}");
                    if (!presented || !inactive || !background || !window.IsActive || !refocused)
                        throw new InvalidOperationException("The desktop pixels or focus did not update as expected.");
                }

                if (checkCompatibility)
                {
                    ToggleFromMenu();
                    await Task.Delay(350);
                    if (!Motion.SoftwareRendering) throw new InvalidOperationException("Expected software rendering");
                    scene?.VerifySoftwarePoster();
                }
                var previous = window.CurrentPageObject;
                var priorTitle = title.Text;
                var target = targets.First(button => button.IsChecked != true);
                RequireHit(window, target);
                using var oldTitle = marker is null ? null : CaptureTitle(title);
                var peer = new System.Windows.Automation.Peers.RadioButtonAutomationPeer(target);
                ((System.Windows.Automation.Provider.ISelectionItemProvider)peer).Select();
                await Task.Delay(1100);
                if (ReferenceEquals(previous, window.CurrentPageObject) ||
                    window.CurrentPageObject is not { IsVisible: true, ActualHeight: > 0 } ||
                    window.PageStackOpacity < 0.99 || title.Text == priorTitle)
                    throw new InvalidOperationException("The restored window did not finish navigation.");

                if (oldTitle is not null)
                {
                    using var nextTitle = CaptureTitle(title);
                    int changed = 0;
                    for (int x = 0; x < oldTitle.Width; x++)
                        for (int y = 0; y < oldTitle.Height; y++)
                            if (Math.Abs(oldTitle.GetPixel(x,y).G - nextTitle.GetPixel(x,y).G) > 60) changed++;
                    Write($"TITLE pixels-changed={changed} selected={target.IsChecked}");
                    if (changed < 20 || target.IsChecked != true) throw new InvalidOperationException("Stale title pixels");
                }
                if (checkCompatibility || checkPresent)
                {
                    var size = ((Panel)((Button)window.FindName("ThemeButton")).Parent)
                        .Children.OfType<Button>().Single(b => Equals(b.Tag, "max"));
                    var initial = window.WindowState;
                    for (var pass = 0; pass < 2; pass++)
                    {
                        RequireHit(window, size);
                        var button = new System.Windows.Automation.Peers.ButtonAutomationPeer(size);
                        ((System.Windows.Automation.Provider.IInvokeProvider)button).Invoke();
                        await Task.Delay(800);
                        var expected = pass == 1 ? initial :
                            initial == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
                        if (window.WindowState != expected || !window.IsActive || !window.IsEnabled)
                            throw new InvalidOperationException("Window button state or focus failed");
                        if (marker != null && !await SamplePresented(marker, pass == 0 ? Colors.Red : Colors.Blue, Write))
                            throw new InvalidOperationException("Stale desktop after size button");
                    }
                    Write($"PASS hit + automation tab and size button software={Motion.SoftwareRendering}");
                }
                if (checkCompatibility)
                {
                    ToggleFromMenu();
                    await Task.Delay(350);
                    if (Motion.SoftwareRendering) throw new InvalidOperationException("Failed to leave software rendering");
                    if (scene is not null) { await Task.Delay(800); await scene.VerifyRainMotion(); }
                }
                if (scene is not null && !ReferenceEquals(plate, scene.Children[0]))
                    throw new InvalidOperationException("The backdrop was rebuilt on restore.");
                Write($"PASS {i + 1} {(minimize ? "minimize" : "tray")} frames={frames - before} page={window.CurrentPage} reused={scene is not null} navigation={restored.ElapsedMilliseconds}ms gap={maxGap:F0}ms");
            }
            Write("PASS all restore cycles");
            exitCode = 0;
            if (inspectMs > 0) await Task.Delay(inspectMs);
        }
        catch (Exception ex) { Write($"FAIL {ex}"); }
        finally
        {
            heartbeat.Stop();
            CompositionTarget.Rendering -= onFrame;
            app.Shutdown(exitCode);
        }
    }

    private static void RequireHit(Window window, FrameworkElement control)
    {
        var center = control.TranslatePoint(new Point(control.ActualWidth / 2, control.ActualHeight / 2), window);
        if (!control.IsVisible || !control.IsEnabled || !control.IsHitTestVisible ||
            window.InputHitTest(center) is not DependencyObject hit || (hit != control && !control.IsAncestorOf(hit)))
            throw new InvalidOperationException("Control blocked or disabled");
    }

    private static System.Drawing.Bitmap CaptureTitle(FrameworkElement title)
    {
        var a = title.PointToScreen(new Point(0,0));
        var b = title.PointToScreen(new Point(title.ActualWidth, title.ActualHeight));
        var image = new System.Drawing.Bitmap(360, Math.Max(1, (int)Math.Abs(a.Y-b.Y)));
        using var graphics = System.Drawing.Graphics.FromImage(image);
        var left = Core.L.En ? Math.Min(a.X,b.X) : Math.Max(a.X,b.X) - image.Width;
        graphics.CopyFromScreen((int)left, (int)a.Y, 0, 0, image.Size);
        return image;
    }

    private static async Task<bool> SamplePresented(Border marker, Color expected, Action<string> write)
    {
        marker.Background = new SolidColorBrush(expected);
        using var bitmap = new System.Drawing.Bitmap(1, 1);
        using var graphics = System.Drawing.Graphics.FromImage(bitmap);
        var deadline = Stopwatch.StartNew();
        Point pixel;
        System.Drawing.Color actual;
        do
        {
            await Task.Delay(80);
            pixel = marker.PointToScreen(new Point(marker.ActualWidth / 2, marker.ActualHeight / 2));
            graphics.CopyFromScreen((int)pixel.X, (int)pixel.Y, 0, 0, bitmap.Size);
            actual = bitmap.GetPixel(0, 0);
            if (actual.R == expected.R && actual.G == expected.G && actual.B == expected.B) return true;
        } while (deadline.Elapsed < TimeSpan.FromSeconds(2));
        write($"PIXEL {pixel.X:F0},{pixel.Y:F0} expected={expected} actual=#{actual.ToArgb():X8} elapsed={deadline.ElapsedMilliseconds}ms");
        return false;
    }
}
#endif
