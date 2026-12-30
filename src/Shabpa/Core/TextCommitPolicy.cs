namespace Shabpa.Core;

/// <summary>Pure keyboard policy shared by the form-local WPF bindings and portable tests.</summary>
internal static class TextCommitPolicy
{
    internal static bool Allows(bool enter, bool unmodified, bool repeat, bool multiline, bool readOnly, bool composing) =>
        enter && unmodified && !repeat && !multiline && !readOnly && !composing;
}
