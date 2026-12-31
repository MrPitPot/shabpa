namespace Shabpa.Core;

/// <summary>Only the approved cinematic backgrounds may use the experimental local video path.
/// Store cards use stills; an explicit modal preview may play while the main window is inactive.</summary>
internal static class SceneArtworkPolicy
{
    /// <summary>Approved illustrations with no video, moving layers or motion clock.</summary>
    internal static bool IsStatic(Scene scene) => scene is Scene.Yalda or Scene.Cyrus or Scene.Tiles;
}

internal static class CinematicVideoPolicy
{
    internal static string? Key(Scene scene) => scene switch { Scene.Christmas => "christmas", Scene.Snow => "snowfall", Scene.Storm => "storm", Scene.TropicalStorm => "tropicalstorm", Scene.Galaxy => "galaxy", Scene.Steam => "teahouse", Scene.Orbit => "orbit", Scene.Petals => "sakura", Scene.Smoke => "battlefield", Scene.Meteors => "meteors", Scene.Mist => "mistmorn", Scene.Prism => "prism", Scene.Ink => "inkwash", Scene.Embers => "embers", Scene.Fireflies => "fireflies", _ => null };

    internal static bool PreviewMotionAllowed(bool? stillChecked) => stillChecked != true;

    internal static bool Play(Scene scene, bool playbackSurface, bool visibleActive, bool motion, bool software, bool lowMemory, bool game) =>
        Key(scene) is not null && playbackSurface && visibleActive && motion && !software && !lowMemory && !game;
}

/// <summary>Only one local integrity check may be in flight per scene. A completion is
/// useful only when the same surface and profile are still eligible on the UI thread.</summary>
internal sealed class CinematicOpenGate
{
    private long _generation;
    private bool _pending;

    internal bool TryBegin(out long generation)
    {
        generation = 0;
        if (_pending) return false;
        _pending = true;
        generation = ++_generation;
        return true;
    }

    internal bool Complete(long generation, bool eligible)
    {
        if (!_pending || generation != _generation) return false;
        _pending = false;
        return eligible;
    }
}

/// <summary>Tracks media-clock progress without a per-frame handler. Progress is not proof of pixel presentation.
/// A seek at MediaEnded resets the timeout but deliberately keeps the last presented layer in place.</summary>
internal sealed class CinematicVideoWatch
{
    internal bool Ready { get; private set; }
    private long _lastAdvance;
    private double _position;
    internal void Start(long now)
    {
        Ready = false;
        _lastAdvance = now;
        _position = 0;
    }

    internal void Loop(long now)
    {
        _lastAdvance = now;
        _position = 0;
    }

    internal bool Stalled(long now, bool opened, double positionMs)
    {
        if (opened && double.IsFinite(positionMs) && Math.Abs(positionMs - _position) >= 40)
        {
            Ready = true;
            _position = positionMs;
            _lastAdvance = now;
        }
        return now - _lastAdvance >= (Ready ? 3000 : 8000);
    }
}
