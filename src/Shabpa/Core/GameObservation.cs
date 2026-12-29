using System;

namespace Shabpa.Core;

public sealed record GameObservation(DateTime Time, bool InGame, string Game, string FpsProcess, double FrameMs, double Low1Fps, double? CpuLoad, double? GpuLoad, double? RamPercent, double? VramPercent);
