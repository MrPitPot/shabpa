namespace Shabpa.Core;

internal static class RestorePolicy
{
    internal static bool Animate(bool allowed, bool game, bool poster, bool rich,
        bool mainRain, bool animatedArt, bool automaticFallback) =>
        allowed && !game && !poster && (rich || (mainRain && animatedArt && automaticFallback));

    internal static bool Advanced(int pixels, double elapsedMs) =>
        pixels >= 30 && Math.Abs(elapsedMs) > 40;

    internal static bool RetryStalledPlayer(int attempts) => attempts == 0;
}

internal static class HistoryBatch
{
    internal static int End(int start, int count) => start + Math.Min(40, count - start);
}
