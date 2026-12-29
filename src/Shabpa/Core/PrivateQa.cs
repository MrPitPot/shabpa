using System.IO;
namespace Shabpa.Core;

/// <summary>Build-time isolation for our private experimental packages. Production builds use their usual paths and IPC.</summary>
internal static class PrivateQa
{
    internal static bool Enabled
    {
        get
        {
#if SHABPA_PRIVATE_QA
            return true;
#else
            return false;
#endif
        }
    }

    internal const string Tag = ".DiagnosticsQA2";
    // Based on the actual installed binary's location, not the environment of the launching shell or elevation.
    internal static string? DataFolder => Enabled ? Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "qa-profile")) : null;
    internal static string UpdateDisabled => L.T("به‌روزرسانی در نسخهٔ آزمایشی خصوصی غیرفعال است.", "Updates are disabled in this private experimental build.");
}
