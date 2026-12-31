using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Shabpa.Core;

namespace Shabpa.Kit;

public sealed partial class ThemeScene
{
    // A main scene or explicit modal preview plays approved local motion art; gallery cards keep posters.
    private bool IsCinematicScene => CinematicVideoPolicy.Key(_scene) is not null;
    private bool IsCinematicPlayback => (Veiled || PreviewVideo) && IsCinematicScene;
    private string CinematicKey => CinematicVideoPolicy.Key(_scene)!;
    private DispatcherTimer? _cinematicCheck;
    private readonly CinematicVideoWatch _cinematicWatch = new();
    private readonly CinematicOpenGate _cinematicOpenGate = new();
    private Grid? _cinematicLayer;
    private Image? _cinematicVideo;
    private MediaPlayer? _cinematicPlayer;
    private VideoDrawing? _cinematicDrawing;
    private bool _cinematicOpened;
    private bool _cinematicFailed;
    private int _cinematicRetries;

    private bool CanPlayCinematic => CinematicVideoPolicy.Play(_scene, IsCinematicPlayback, CanDraw,
        MotionAllowed && Motion.RichEnabled, Motion.SoftwareRendering, Hub.I?.Settings.LowMemory == true, _inGame);

    private string CinematicFile(string extension) =>
        Path.Combine(AppContext.BaseDirectory, "Assets", $"{CinematicKey}-cinematic-v1.{extension}");

    // A locally supplied matching first frame is preferred. The original packaged JPEG is a fallback even if
    // the optional assets have not been supplied. No video or decoder is needed to draw the static picture.
    private BitmapSource? CinematicPoster(double width)
    {
        var file = Hub.I?.Store.Folder is { } folder && ThemeMediaAssets.Find(CinematicKey) is { } asset
            ? ThemeMediaAssets.LocalPoster(folder, asset) ?? CinematicFile("jpg") : CinematicFile("jpg");
        if (File.Exists(file))
        {
            try
            {
                using var stream = File.OpenRead(file);
                var img = new BitmapImage();
                img.BeginInit();
                img.StreamSource = stream;
                img.CacheOption = BitmapCacheOption.OnLoad;
                var decode = ArtworkBudget.PlateWidth(width, Hub.I?.Settings.LowMemory == true);
                if (decode > 0) img.DecodePixelWidth = decode;
                img.EndInit();
                img.Freeze();
                return img;
            }
            catch (Exception) { /* unreadable poster: use the original packaged artwork */ }
        }
        return Plate(CinematicKey, width);
    }

    private bool BuildCinematic(double w, double h)
    {
        double dpi = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice.M11 ?? 1;
        if (CinematicPoster(Math.Max(w, h * 2) * dpi) is not { } poster) return false;
        _cinematicLayer = new Grid { IsHitTestVisible = false, Focusable = false, ClipToBounds = true };
        _cinematicLayer.Children.Add(new Image { Source = poster, Stretch = Stretch.UniformToFill });
        Children.Add(_cinematicLayer);
        LayoutCinematic(w, h);
        return true;
    }

    private void LayoutCinematic(double w, double h)
    {
        _cinematicLayer!.Width = w;
        _cinematicLayer.Height = h;
        if (Children.Count > 1) Children.RemoveRange(1, Children.Count - 1);
        if (Veiled) Scrim(CinematicKey, w, h);
    }

    // The Settings switch and compatibility path already call RefreshRenderingMode directly.
    // Listen for OS motion preference changes rather than polling in a static/hidden cinematic scene.
    private void CinematicSystemMotionChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (null or "" or nameof(SystemParameters.ClientAreaAnimation))) return;
        if (Dispatcher.CheckAccess()) { if (IsLoaded) Refresh(); }
        else Dispatcher.BeginInvoke(() => { if (IsLoaded) Refresh(); });
    }

    private void RefreshCinematic()
    {
        if (!CanPlayCinematic || _cinematicLayer is null)
        {
            ReleaseCinematicPlayer();
            return;
        }
        if (!_cinematicFailed && _cinematicPlayer is null) OpenCinematic();
    }

    private async void OpenCinematic()
    {
        if (!CanPlayCinematic || _cinematicLayer is not { } layer || _cinematicPlayer is not null || _cinematicFailed) return;
        // The local package integrity check reads and SHA256-hashes the entire video. Do not
        // block the UI thread on it, especially after Alt+Tab or a rapid theme/page change.
        // The exact existing hash check still runs; this path never downloads or trusts metadata alone.
        if (ThemeMediaAssets.Find(CinematicKey) is not { } asset || Hub.I?.Store.Folder is not { } folder ||
            !_cinematicOpenGate.TryBegin(out var generation)) return;
        string? path = null;
        try { path = await Task.Run(() => ThemeMediaAssets.Local(folder, asset, AppContext.BaseDirectory)); }
        catch (Exception) { Log.Diagnostic("cinematic: local verification failed"); }
        var eligible = CanPlayCinematic && _cinematicLayer is not null && _cinematicPlayer is null && !_cinematicFailed;
        var sameContext = ReferenceEquals(layer, _cinematicLayer) && string.Equals(folder, Hub.I?.Store.Folder, StringComparison.Ordinal);
        if (!_cinematicOpenGate.Complete(generation, eligible && sameContext))
        {
            // A surface rebuilt during the check needs a fresh verified result. A hidden or
            // disabled surface must not create a decoder, even when the hash check succeeds.
            if (eligible && !sameContext) RefreshCinematic();
            return;
        }
        if (path is null) return;
        try
        {
            _cinematicOpened = false;
            _cinematicWatch.Start(Environment.TickCount64);
            var player = new MediaPlayer { IsMuted = true, Volume = 0 };
            _cinematicPlayer = player;
            player.MediaOpened += CinematicOpened;
            player.MediaEnded += CinematicEnded;
            player.MediaFailed += CinematicFailed;
            // Keep the poster visible until the clock begins advancing. One decoder only, never overlapped
            // to hide a loop seam; a real presentation/seek seam must be checked on Windows.
            var drawing = new VideoDrawing { Player = player, Rect = new Rect(0, 0, 1280, 640) };
            _cinematicDrawing = drawing;
            _cinematicVideo = new Image { Source = new DrawingImage(drawing), Stretch = Stretch.UniformToFill, Opacity = 0, IsHitTestVisible = false };
            layer.Children.Add(_cinematicVideo);
            player.Open(new Uri(path, UriKind.Absolute));
            player.Play();
            _cinematicCheck = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
            _cinematicCheck.Tick += CheckCinematic;
            _cinematicCheck.Start();
            TrayTrace.Signal("cinematic-open");
        }
        catch (Exception) { CinematicFallback("open"); }
    }

    private void CinematicOpened(object? sender, EventArgs e)
    {
        if (!ReferenceEquals(sender, _cinematicPlayer) || _cinematicPlayer is not { } player) return;
        if (!CanPlayCinematic) { ReleaseCinematicPlayer(); return; }
        if (player.NaturalVideoWidth <= 0 || player.NaturalVideoHeight <= 0) { CinematicFallback("not-video"); return; }
        if (_cinematicDrawing is { } drawing)
            drawing.Rect = new Rect(0, 0, player.NaturalVideoWidth, player.NaturalVideoHeight);
        _cinematicOpened = true;
    }

    private void CinematicEnded(object? sender, EventArgs e)
    {
        if (!ReferenceEquals(sender, _cinematicPlayer) || _cinematicPlayer is not { } player) return;
        if (!CanPlayCinematic) { ReleaseCinematicPlayer(); return; }
        try
        {
            _cinematicWatch.Loop(Environment.TickCount64);
            player.Position = TimeSpan.Zero;
            player.Play();
            TrayTrace.Signal("cinematic-loop");
        }
        catch (Exception) { CinematicFallback("loop"); }
    }

    private void CinematicFailed(object? sender, ExceptionEventArgs e)
    {
        if (ReferenceEquals(sender, _cinematicPlayer)) CinematicFallback("codec");
    }

    private void CheckCinematic(object? sender, EventArgs e)
    {
        if (!ReferenceEquals(sender, _cinematicCheck)) return; // a stopped timer's queued callback is stale
        if (!CanPlayCinematic || _cinematicPlayer is not { } player)
        {
            ReleaseCinematicPlayer();
            return;
        }
        try
        {
            var stalled = _cinematicWatch.Stalled(Environment.TickCount64, _cinematicOpened, player.Position.TotalMilliseconds);
            if (_cinematicWatch.Ready && _cinematicVideo is { Opacity: 0 } video)
            {
                video.Opacity = 1;
                if (_cinematicCheck is { } timer) timer.Interval = TimeSpan.FromSeconds(1);
            }
            if (!stalled) return;
            if (_cinematicRetries++ == 0)
            {
                ReleaseCinematicPlayer();
                OpenCinematic();
            }
            else CinematicFallback("stalled");
        }
        catch (Exception) { CinematicFallback("position"); }
    }

    private void CinematicFallback(string reason)
    {
        _cinematicFailed = true;
        ReleaseCinematicPlayer();
        Log.Diagnostic($"cinematic video {CinematicKey}: static fallback ({reason})");
    }

    private void ReleaseCinematicPlayer()
    {
        if (_cinematicCheck is { } timer)
        {
            _cinematicCheck = null;
            timer.Stop();
            timer.Tick -= CheckCinematic;
        }
        if (_cinematicVideo is { } video)
        {
            _cinematicLayer?.Children.Remove(video);
            video.Source = null;
            _cinematicVideo = null;
        }
        _cinematicDrawing = null;
        _cinematicOpened = false;
        if (_cinematicPlayer is not { } player) return;
        _cinematicPlayer = null; // ignore callbacks from the old decoder, even if queued before Close
        player.MediaOpened -= CinematicOpened;
        player.MediaEnded -= CinematicEnded;
        player.MediaFailed -= CinematicFailed;
        try { player.Close(); }
        catch (Exception) { Log.Diagnostic("cinematic: close failed"); }
        TrayTrace.Signal("cinematic-release");
    }

    private void ReleaseCinematic()
    {
        ReleaseCinematicPlayer();
        _cinematicLayer = null;
        _cinematicRetries = 0;
        _cinematicFailed = false;
    }
}
