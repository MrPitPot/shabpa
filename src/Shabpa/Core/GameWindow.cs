using System;

namespace Shabpa.Core;

public sealed record GameWindow(DateTime Time, double FrameMs, double? SlowFrameMs, double? Cpu, double? Gpu, double? Ram, double? Vram);
