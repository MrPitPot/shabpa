namespace Shabpa.Core;

/// <summary>Shared, side-effect-free gating for the two owl hosts.</summary>
internal static class BoofiInteraction
{
    internal static bool CanChat(bool visible, bool closed, bool paused, bool sulking) => visible && !closed && !paused && !sulking;
    internal static bool MainDockAllowed(bool setting, bool desktopVisible) => setting && !desktopVisible;
}
