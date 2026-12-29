namespace Shabpa.Core;

public static partial class GameDiagnostics
{
    internal static bool Valid(GameObservation s)
    {
        if (s.InGame && !string.IsNullOrEmpty(s.Game) && string.Equals(s.Game, s.FpsProcess, StringComparison.OrdinalIgnoreCase) && double.IsFinite(s.FrameMs))
        {
            return s.FrameMs > 0.0;
        }
        return false;
    }

    private static double? Positive(double value)
    {
        if (!double.IsFinite(value) || !(value > 0.0))
        {
            return null;
        }
        return value;
    }

    internal static GameDiagnosticResult Analyze(IReadOnlyList<GameObservation> captured, IReadOnlyList<NearbyResources> resources)
    {
        IGrouping<string, GameObservation>? group = (from g in captured.Where(Valid).GroupBy<GameObservation, string>((GameObservation s) => s.Game, StringComparer.OrdinalIgnoreCase)
            orderby g.Count() descending
            select g).FirstOrDefault();
        if (group == null)
        {
            return new GameDiagnosticResult(null, Array.Empty<GameWindow>(), null, Array.Empty<SlowWindow>(), captured.Count, captured.Count);
        }
        GameWindow[] windows = group.OrderBy((GameObservation s) => s.Time).Select(delegate(GameObservation s)
        {
            DateTime time = s.Time;
            double frameMs = s.FrameMs;
            double? num = Positive(s.Low1Fps);
            double? slowFrameMs;
            if (num.HasValue)
            {
                double valueOrDefault = num.GetValueOrDefault();
                slowFrameMs = 1000.0 / valueOrDefault;
            }
            else
            {
                slowFrameMs = null;
            }
            return new GameWindow(time, frameMs, slowFrameMs, s.CpuLoad, s.GpuLoad, s.RamPercent, s.VramPercent);
        }).ToArray();
        if (windows.Length < 8)
        {
            return new GameDiagnosticResult(group.Key, windows, null, Array.Empty<SlowWindow>(), captured.Count, captured.Count - windows.Length);
        }
        double[] ordered = windows.Select((GameWindow w) => w.FrameMs).Order().ToArray();
        int mid = ordered.Length / 2;
        double median = ((ordered.Length % 2 == 1) ? ordered[mid] : ((ordered[mid - 1] + ordered[mid]) / 2.0));
        SlowWindow[] slow = windows.Where((GameWindow w) => w.FrameMs >= Math.Max(24.0, median * 1.6) || w.SlowFrameMs >= Math.Max(25.0, median * 2.5)).Select(delegate(GameWindow w)
        {
            NearbyResources? nearbyResources = resources.OrderBy((NearbyResources r) => Math.Abs((r.Time - w.Time).TotalMilliseconds)).FirstOrDefault();
            return new SlowWindow(w, (nearbyResources != null && Math.Abs((nearbyResources.Time - w.Time).TotalSeconds) <= 3.0) ? nearbyResources : null);
        }).ToArray();
        return new GameDiagnosticResult(group.Key, windows, median, slow, captured.Count, captured.Count - windows.Length);
    }

}
