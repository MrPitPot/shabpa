using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Shabpa.Core;

namespace Shabpa.Kit;

public sealed partial class ThemeScene
{
    private Hub? _rainHub;
    private bool _inGame;
    private Grid? _rainLayer;
    private MediaPlayer? _rain;

    private void RainGameChanged(SensorSnapshot snapshot)
    {
        var game = snapshot.GameRunning || (IsCinematicPlayback && snapshot.GameIdentity is not null);
        if (_inGame == game) return;
        _inGame = game;
        Refresh();
    }

    private bool BuildRain(double w, double h)
    {
        // A matching poster stays underneath while the local codec opens, and
        // is the only layer in reduced motion, process-wide software mode or codec failure.
        if (Plate("rainglass", 1280) is not { } poster) return false;
        _rainLayer = new Grid { IsHitTestVisible = false, Focusable = false };
        _rainLayer.Children.Add(new Image { Source = poster, Stretch = Stretch.UniformToFill });
        Children.Add(_rainLayer);
        LayoutRain(w, h);
        _rainRetries = 0;
        if (_animateArt && ShouldAnimate) OpenRain();
        return true;
    }

    // The WPF timeline can keep ticking while the media clock remains pinned
    // just after a loop. Keep transport independent of the animation clock.
    private readonly DispatcherTimer _rainCheck = new(DispatcherPriority.Background)
        { Interval = TimeSpan.FromSeconds(1) };
    private int _rainRetries;
    private double _lastPosition;
    private long _lastAdvance;
    private bool _rainFallback;
    private bool _rainResumeDeferred, _rainResumeQueued;

    private void OpenRain()
    {
        if (_rain != null || _rainLayer == null || _rainFallback) return;
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", "rainglass-v3-fa2e0593.mp4");
        if (!File.Exists(path)) { RainPoster("missing"); return; }
        try
        {
            _rain = new MediaPlayer { IsMuted = true, Volume = 0 };
            _rain.MediaFailed += RainFailed;
            _rain.MediaEnded += RainEnded;
            var drawing = new VideoDrawing { Player = _rain, Rect = new Rect(0,0,1280,720) };
            _rainLayer.Children.Add(new Image { Source = new DrawingImage(drawing), Stretch = Stretch.UniformToFill });
            _rain.Open(new Uri(path, UriKind.Absolute));
            RainTransport(true);
        }
        catch (Exception) { RainPoster("open"); }
    }

    private void RainTransport(bool play)
    {
        if (_rainLayer == null || !_animateArt || _rainFallback) return;
        TrayTrace.Signal(play ? "rain-play-request" : "rain-pause-request");
        _rainCheck.Stop();
        if (_rain == null)
        {
            if (!play) return;
            if (!_rainResumeDeferred) { OpenRain(); return; }
            if (_rainResumeQueued) return;
            _rainResumeQueued = true;
            // Let the already-laid-out poster and main page appear before reopening the decoder.
            Dispatcher.BeginInvoke(() =>
            {
                _rainResumeQueued = false;
                if (!_rainResumeDeferred || !_playing || !CanDraw || !ShouldAnimate) return;
                _rainResumeDeferred = false;
                OpenRain();
            }, DispatcherPriority.ContextIdle);
            return;
        }
        try
        {
            if (!play) { _rain.Pause(); return; }
            _rain.Play();
            _lastPosition = _rain.Position.TotalMilliseconds;
            _lastAdvance = Environment.TickCount64;
            _rainCheck.Start();
        }
        catch (Exception) { RainPoster("transport"); }
    }

    private void RainEnded(object? sender, EventArgs e)
    {
        if (sender != _rain || _rain == null) return;
        try
        {
            TrayTrace.Signal("rain-loop");
            _rain.Position = TimeSpan.Zero;
            if (_playing && CanDraw && ShouldAnimate) _rain.Play();
        }
        catch (Exception) { RainPoster("loop"); }
    }

    private void CheckRain(object? sender, EventArgs e)
    {
        if (!_playing || !CanDraw || !ShouldAnimate || _rain == null)
        {
            _rainCheck.Stop();
            Refresh();
            return;
        }
        try
        {
            // Position is a stall signal, never proof that pixels were presented.
            var now = Environment.TickCount64;
            var pos = _rain.Position.TotalMilliseconds;
            TrayTrace.Signal($"rain-ms={(long)pos}");
            if (Math.Abs(pos - _lastPosition) > 40)
            {
                _lastPosition = pos;
                _lastAdvance = now;
            }
            else if (now - _lastAdvance >= 2800)
            {
                if (!RestorePolicy.RetryStalledPlayer(_rainRetries++)) { RainPoster("stalled"); return; }
                Log.Diagnostic("rain: playback stalled, reopening once");
                ReleaseRainPlayer();
                OpenRain();
            }
        }
        catch (Exception) { RainPoster("position"); }
    }

    private void RainPoster(string reason)
    {
        TrayTrace.Signal("rain-poster-" + reason);
        _rainFallback = true;
        ReleaseRainPlayer();
        _playing = false;
        Log.Diagnostic($"rain: static fallback ({reason})");
    }

    private void LayoutRain(double w, double h)
    {
        // Keep the player and its clock across resizes. Only the scrim depends on layout.
        _rainLayer!.Width = w;
        _rainLayer.Height = h;
        if (Children.Count > 1) Children.RemoveRange(1, Children.Count - 1);
        if (Veiled) Scrim("rainglass", w, h);
        else if (PremiumTheme.Find("rainglass") is { } rain)
        {
            // Match the main scene's central tint. Sidebar and title gradients are window-only.
            var (r,g,b) = rain.Palette.Rgb("Bg");
            Children.Add(new System.Windows.Shapes.Rectangle {
                Width = w, Height = h, IsHitTestVisible = false,
                Fill = Freeze(new SolidColorBrush(Color.FromArgb((byte)Math.Round(255 * DimFor(rain.Key)), r, g, b)))
            });
        }
    }

    private void RainFailed(object? sender, ExceptionEventArgs e)
    {
        if (ReferenceEquals(sender, _rain)) RainPoster("codec");
    }

    private void ReleaseRainPlayer()
    {
        _rainCheck.Stop();
        if (_rain is not { } player) return;
        TrayTrace.Signal("rain-release");
        _rain = null;
        player.MediaFailed -= RainFailed;
        player.MediaEnded -= RainEnded;
        if (_rainLayer?.Children.Count > 1)
        {
            if (_rainLayer.Children[1] is Image video) video.Source = null;
            _rainLayer.Children.RemoveAt(1);
        }
        try { player.Close(); }
        catch (Exception) { Log.Diagnostic("rain: close failed"); }
    }

    private void ReleaseRain()
    {
        ReleaseRainPlayer();
        _rainLayer = null;
        _rainFallback = false;
        _rainResumeDeferred = false;
    }
}
