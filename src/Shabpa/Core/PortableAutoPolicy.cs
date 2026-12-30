namespace Shabpa.Core;

internal static class PortableAutoPolicy
{
    internal const int DailyAttempts = 4;
    internal static string Day(DateTime utc) => utc.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
    internal static int Attempts(string day,int attempts,DateTime utc)=>day==Day(utc)?Math.Clamp(attempts,0,DailyAttempts):0;
    internal static TimeSpan? Wake(bool enabled,bool dirty,bool paused,bool running,string day,int previousAttempts,DateTime utc)
    {
        if (!enabled || !dirty || paused || running) return null;
        var attempts=Attempts(day,previousAttempts,utc);
        return attempts>=DailyAttempts?utc.Date.AddDays(1).AddMinutes(15)-utc:
            TimeSpan.FromMinutes(attempts==0?15:Math.Min(240,15*(1<<attempts)));
    }
}
