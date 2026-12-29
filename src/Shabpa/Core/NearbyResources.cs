using System;

namespace Shabpa.Core;

public sealed record NearbyResources(DateTime Time, double? DiskMbPerSecond, string? TopProcess, double? TopProcessCpu);
