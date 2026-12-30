using System.Windows.Controls;
using System.Windows.Input;

namespace Shabpa.Core;

/// <summary>Opt-in, form-local Enter: only a single-line editable field with an explicit harmless commit.</summary>
internal static class TextCommit
{
    internal static bool CanCommit(Key key, ModifierKeys modifiers, bool repeat, bool multiline, bool readOnly, bool composing = false) =>
        TextCommitPolicy.Allows(key == Key.Enter, modifiers == ModifierKeys.None, repeat, multiline, readOnly, composing);

    internal static void Bind(TextBox field, Button button) =>
        Bind(field, () => button.RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent, button)),
            () => button.IsEnabled && button.IsVisible);

    // A button-less search may opt in to the same localized gesture; its existing
    // pending/deduplication policy is supplied by the caller, never a global Submit.
    internal static void Bind(TextBox field, Action commit, Func<bool> available)
    {
        bool composing = false;
        field.AddHandler(TextCompositionManager.PreviewTextInputStartEvent,
            new TextCompositionEventHandler((_, _) => composing = true), true);
        field.AddHandler(TextCompositionManager.PreviewTextInputUpdateEvent,
            new TextCompositionEventHandler((_, _) => composing = true), true);
        field.AddHandler(TextCompositionManager.PreviewTextInputEvent,
            new TextCompositionEventHandler((_, _) => composing = false), true);
        field.LostKeyboardFocus += (_, _) => composing = false;

        field.PreviewKeyDown += (_, e) =>
        {
            // Do not unwrap Key.ImeProcessed or Key.DeadCharProcessed into Enter.
            // While composing, Enter belongs to the IME candidate editor, not our action.
            if (e.Handled || !field.IsKeyboardFocused || !field.IsEnabled || !field.IsVisible ||
                !CanCommit(e.Key, Keyboard.Modifiers, e.IsRepeat, field.AcceptsReturn, field.IsReadOnly, composing) ||
                !available()) return;
            e.Handled = true;
            commit();
        };
    }
}
