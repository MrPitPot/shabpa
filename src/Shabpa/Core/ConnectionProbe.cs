namespace Shabpa.Core;

public sealed record ConnectionProbe(ProbeOutcome Outcome, double? Ms = null, string Detail = "");
