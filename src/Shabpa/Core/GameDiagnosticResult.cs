using System.Collections.Generic;

namespace Shabpa.Core;

public sealed record GameDiagnosticResult(string? Game, IReadOnlyList<GameWindow> Windows, double? MedianFrameMs, IReadOnlyList<SlowWindow> Slow, int CapturedSamples, int OtherSamples);
