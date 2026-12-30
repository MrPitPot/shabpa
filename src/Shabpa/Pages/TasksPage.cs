using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Shabpa.Core;
using Shabpa.Kit;

namespace Shabpa.Pages;

/// <summary>«کارها و تمرکز»: the to-do list, a focus timer and the weekly report. Everything stays on this PC.</summary>
public sealed class TasksPage : TabsPage
{
    public static readonly string[] TabKeys = ["focus", "todo", "report"];

    public override string PageTitle => L.T("کارها و تمرکز", "Tasks & focus");

    public TasksPage()
    {
        Add("focus", L.T("تمرکز و استراحت", "Focus & breaks"), () => new FocusPage(), "tools-focus");
        Add("todo", L.T("کارها و یادآورها", "Tasks & reminders"), () => new TodoPage(), "tools-tasks");
        Add("report", L.T("فعالیت هفتگی", "Weekly activity"), () => new WeeklyReportPage(), "tools-weekly");
    }
}

/// <summary>The task list: add, edit, finish and delete, with deadlines, reminders and categories.</summary>
public sealed class TodoPage : PageBase
{
    private static readonly (string fa, string en, int days)[] Days =
    [
        ("بدون موعد", "No date", -1), ("امروز", "Today", 0), ("فردا", "Tomorrow", 1), ("پس‌فردا", "In 2 days", 2), ("هفته‌ی بعد", "Next week", 7), ("تاریخ قبلی", "Existing date", TaskPanel.KeepExisting),
    ];

    private static readonly (string fa, string en, int minutes)[] Reminders =
    [
        ("بدون یادآور", "No reminder", -1), ("سر موعد", "At the time", 0), ("۱۰ دقیقه قبل", "10 min before", 10), ("یک ساعت قبل", "1 hour before", 60), ("یک روز قبل", "1 day before", 1440), ("یادآور قبلی", "Existing reminder", TaskPanel.KeepExisting),
    ];

    private static readonly (TaskView view, string fa, string en)[] ViewDefs =
    [
        (TaskView.Open, "باز", "Open"), (TaskView.Upcoming, "پیش‌رو", "Upcoming"), (TaskView.Done, "انجام‌شده", "Done"),
    ];

    private readonly TextBox _title = new() { Style = St("Input"), MaxLength = TaskBook.MaxTitle };
    private readonly TextBox _category = new() { Style = St("Input"), MaxLength = 40, Width = 170 };
    private readonly TextBox _hour = new() { Style = St("Input"), Width = 56, Padding = new Thickness(8, 6, 8, 6), FlowDirection = FlowDirection.LeftToRight, TextAlignment = TextAlignment.Center, Text = "09" };
    private readonly TextBox _minute = new() { Style = St("Input"), Width = 56, Padding = new Thickness(8, 6, 8, 6), FlowDirection = FlowDirection.LeftToRight, TextAlignment = TextAlignment.Center, Text = "00" };
    private readonly CheckBox _important = new() { Style = St("Check"), Content = L.T("مهمه", "Important") };
    private readonly WrapPanel _dayChips = new();
    private readonly WrapPanel _remindChips = new();
    private readonly TextBox _notes = new() { Style = St("Input"), MaxLength = TaskBook.MaxNotes, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 60 };
    private readonly StackPanel _details = new() { Visibility = Visibility.Collapsed };
    private readonly Button _detailsButton = new() { Style = St("Btn"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
    private DateTime? _originalDue;
    private int _originalReminder = -1;
    private readonly Segmented _views = new(ViewDefs.Select(v => L.T(v.fa, v.en)).ToList(), 0, compact: true) { Margin = new Thickness(0, 12, 0, 4) };
    private readonly StackPanel _list = new();
    private readonly TextBlock _hint = new() { Style = St("Label"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
    private readonly Button _save = new() { Style = St("BtnPrimary"), Padding = new Thickness(20, 9, 20, 9) };
    private readonly TextBlock _saveText = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Icon _saveIcon = new("plus", 18) { Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button _cancelEdit = new() { Style = St("Btn"), Padding = new Thickness(18, 9, 18, 9), Content = L.T("انصراف از ویرایش", "Cancel editing"), Visibility = Visibility.Collapsed, Margin = new Thickness(8, 0, 0, 0) };
    private readonly Switch _remindersOn = new();
    private readonly Switch _alarmOn = new();
    private readonly CMo.Memo _rows;

    private int _dayOffset = TaskPanel.NoDate;
    private int _remind = -1;
    private TaskView _view = TaskView.Open;
    private int _page;
    private Guid? _editing;
    private bool _loading;

    public override string PageTitle => L.T("کارها و تمرکز", "Tasks & focus");
    public override string PageSubtitle => L.T("کارهای بازی و سیستم رو سریع یادداشت کن؛ نصب آپدیت، تمدید اشتراک یا هر یادآور دیگه. جزئیات اختیاری‌ان و همه‌چی محلی می‌مونه.",
        "Quickly note game and PC tasks, update installs, subscription renewals or other reminders. Details are optional and everything stays on this PC.");

    public TodoPage()
    {
        var root = new StackPanel();
        _rows = new CMo.Memo(_list);

        // ---- new task ---------------------------------------------------------------------------
        var (card, body) = Ui2.Card(L.T("کار جدید", "New task"));
        card.Padding = new Thickness(24, 20, 24, 20);
        _title.Margin = new Thickness(0, 12, 0, 0);

        body.Children.Add(_title);

        var form = new Grid { Margin = new Thickness(0, 4, 0, 0) };
        form.ColumnDefinitions.Add(new ColumnDefinition());
        form.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
        form.ColumnDefinitions.Add(new ColumnDefinition());
        form.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        form.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var left = new StackPanel();
        left.Children.Add(Ui2.Label(L.T("موعد", "Due"), 12, 4));
        BuildChips(_dayChips, Days.Select(d => (L.T(d.fa, d.en), d.days)).ToList(), () => _dayOffset, v =>
        {
            _dayOffset = v;
            _hour.IsEnabled = _minute.IsEnabled = _remindChips.IsEnabled = v != TaskPanel.NoDate;
        });
        left.Children.Add(_dayChips);
        var timeRow = new StackPanel { Orientation = Orientation.Horizontal, FlowDirection = FlowDirection.LeftToRight, Margin = new Thickness(0, 4, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        timeRow.Children.Add(_hour);
        timeRow.Children.Add(new TextBlock { Text = ":", FontSize = 18, FontWeight = FontWeights.Bold, Foreground = Res("Muted"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) });
        timeRow.Children.Add(_minute);
        TimeBoxes.Wire(_hour, _minute);
        left.Children.Add(Ui2.Label(L.T("ساعت", "Time"), 8, 4));
        left.Children.Add(timeRow);

        var right = new StackPanel();
        right.Children.Add(Ui2.Label(L.T("یادآور", "Reminder"), 12, 4));
        BuildChips(_remindChips, Reminders.Select(r => (L.T(r.fa, r.en), r.minutes)).ToList(), () => _remind, v => _remind = v);
        right.Children.Add(_remindChips);
        var more = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        var catCell = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
        catCell.Children.Add(new TextBlock { Text = L.T("دسته (اختیاری)", "Category (optional)"), Style = St("Label"), Margin = new Thickness(0, 4, 0, 0) });
        _category.Margin = new Thickness(0, 4, 0, 0);
        catCell.Children.Add(_category);
        more.Children.Add(catCell);
        _important.VerticalAlignment = VerticalAlignment.Bottom;
        _important.Margin = new Thickness(0, 0, 0, 3);
        more.Children.Add(_important);
        right.Children.Add(more);

        Grid.SetColumn(left, 0);
        Grid.SetColumn(right, 2);
        form.Children.Add(left);
        form.Children.Add(right);
        bool? wide = null;
        void Arrange(bool w)
        {
            if (wide == w) return;
            wide = w;
            Grid.SetRow(right, w ? 0 : 1);
            Grid.SetColumn(right, w ? 2 : 0);
            Grid.SetColumnSpan(left, w ? 1 : 3);
            Grid.SetColumnSpan(right, w ? 1 : 3);
            if (w) Grid.SetColumn(left, 0);
        }
        card.SizeChanged += (_, e) => Arrange(e.NewSize.Width > 760);
        Arrange(true);
        _details.Children.Add(form);
        _details.Children.Add(Ui2.Label(L.T("یادداشت (اختیاری)", "Notes (optional)"), 10, 4));
        _details.Children.Add(_notes);
        _detailsButton.Click += (_, _) => ShowDetails(_details.Visibility != Visibility.Visible);
        body.Children.Add(_detailsButton);
        body.Children.Add(_details);
        ShowDetails(false);

        var saveRow = new StackPanel { Orientation = Orientation.Horizontal };
        saveRow.Children.Add(_saveIcon);
        saveRow.Children.Add(_saveText);
        _save.Content = saveRow;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 16, 0, 0) };
        _save.Click += (_, _) => Save();
        TextCommit.Bind(_title, _save); TextCommit.Bind(_category, _save);
        TextCommit.Bind(_hour, _save); TextCommit.Bind(_minute, _save);
        _cancelEdit.Click += (_, _) => ResetForm();
        buttons.Children.Add(_save);
        buttons.Children.Add(_cancelEdit);
        body.Children.Add(buttons);
        body.Children.Add(_hint);
        SectionArtwork.Card(card, body, "tasks", "HueB");
        root.Children.Add(card);

        // ---- filters + reminder switch -----------------------------------------------------------
        var (listCard, list) = Ui2.Card(L.T("کارهات", "Your tasks"));
        listCard.Padding = new Thickness(24, 20, 24, 12);
        _views.Changed += i =>
        {
            _view = ViewDefs[i].view;
            _page = 0;
            _rows.Reset();
            RefreshList();
        };
        list.Children.Add(_views);
        var reminderSettings = new StackPanel { Visibility = Visibility.Collapsed };
        var showSettings = new Button { Style = St("Btn"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0), Content = L.T("تنظیمات یادآور", "Reminder settings") };
        showSettings.Click += (_, _) => reminderSettings.Visibility = reminderSettings.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        list.Children.Add(showSettings);
        list.Children.Add(reminderSettings);
        _remindersOn.Click += (_, _) =>
        {
            if (_loading) return;
            Hub.Settings.TaskReminders = _remindersOn.IsChecked == true;
            Hub.Store.Save();
        };
        reminderSettings.Children.Add(K.SettingRow(L.T("وقتی زمان یادآور رسید اعلان بده", "Show a notice when a reminder is due"), _remindersOn));
        _alarmOn.Click += (_, _) =>
        {
            if (_loading) return;
            Hub.Settings.AlarmSound = _alarmOn.IsChecked == true;
            Hub.Store.Save();
        };
        reminderSettings.Children.Add(K.SettingRow(L.T("زنگ و پنجرهٔ یادآور (تنظیم عمومی)", "Alarm sound and reminder window (global setting)"), _alarmOn));
        root.Children.Add(listCard);

        // ---- the task rows (one lifting card each) ------------------------------------------------
        _list.Margin = new Thickness(0, 12, 0, 0);
        root.Children.Add(_list);
        Content = root;
        CMo.CascadeOnLoad(this, root);

        While<Action>(h => Hub.TasksChanged += h, h => Hub.TasksChanged -= h, () => Dispatcher.BeginInvoke(() =>
        {
            if (IsVisible) RefreshList();
        }));
        ResetForm();
    }

    private static void BuildChips(WrapPanel panel, List<(string text, int value)> items, Func<int> get, Action<int> set)
    {
        var group = "chips" + Guid.NewGuid().ToString("N");
        foreach (var (text, value) in items)
        {
            var chip = new RadioButton { Style = St("Chip"), GroupName = group, Content = text, Margin = new Thickness(0, 0, 8, 6), IsChecked = get() == value };
            chip.Checked += (_, _) =>
            {
                set(value);
                if (chip.IsLoaded) Motion.Pop(chip);
            };
            panel.Children.Add(chip);
        }
    }

    private void SelectChip(WrapPanel panel, int index)
    {
        if (index >= 0 && index < panel.Children.Count) ((RadioButton)panel.Children[index]).IsChecked = true;
    }

    private void ResetForm()
    {
        _editing = null;
        _title.Text = "";
        _category.Text = "";
        _notes.Text = "";
        _originalDue = null;
        _originalReminder = -1;
        _important.IsChecked = false;
        _dayOffset = TaskPanel.NoDate;
        _remind = -1;
        SelectChip(_dayChips, 0);
        SelectChip(_remindChips, 0);
        _dayChips.Children[^1].Visibility = Visibility.Collapsed;
        _remindChips.Children[^1].Visibility = Visibility.Collapsed;
        _hour.IsEnabled = _minute.IsEnabled = _remindChips.IsEnabled = false;
        ShowDetails(false);
        var soon = DateTime.Now.AddHours(1);
        _hour.Text = soon.Hour.ToString("00");
        _minute.Text = "00";
        _saveText.Text = L.T("افزودن کار", "Add task");
        if (_saveIcon.Glyph != "plus" && _save.IsLoaded) Motion.Pop(_saveIcon);
        _saveIcon.Glyph = "plus";
        _cancelEdit.Visibility = Visibility.Collapsed;
        _hint.Text = "";
    }

    private void ShowDetails(bool shown)
    {
        _details.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        _detailsButton.Content = shown ? L.T("بستن جزئیات", "Hide details") : L.T("موعد، یادآور و جزئیات (اختیاری)", "Due date, reminder & details (optional)");
    }

    /// <summary>The line under the form: new text fades in; an error also nudges the save button.</summary>
    private void Hint(string text, string brush)
    {
        _hint.Foreground = Res(brush);
        _hint.Text = text;
        CMo.Flash(_hint);
        if (brush == "Red" && _save.IsLoaded) Motion.Pop(_save);
    }

    private void Save()
    {
        var title = _title.Text.Trim();
        if (title.Length == 0)
        {
            Hint(L.T("اول بنویس چه کاری باید انجام بشه.", "Write what has to be done first."), "Red");
            _title.Focus();
            return;
        }
        DateTime? due = null;
        if (_dayOffset != TaskPanel.NoDate)
        {
            if (!TimeBoxes.TryRead(_hour, _minute, out var h, out var m))
            {
                Hint(L.T("ساعت درست نیست.", "The time is not valid."), "Red");
                return;
            }
            due = TaskPanel.Due(_dayOffset, DateTime.Now, _originalDue, h, m);
        }
        var book = Hub.Tasks;
        var reminder = TaskPanel.Reminder(_remind, _originalReminder);
        var ok = _editing is { } id
            ? book.Update(id, title, due, reminder, _category.Text, _notes.Text, _important.IsChecked == true)
            : book.Add(title, due, reminder, _category.Text, _notes.Text, _important.IsChecked == true) is not null;
        if (!ok)
        {
            Hint(L.T("ذخیره نشد؛ احتمالاً لیست پر شده.", "Could not save; the list may be full."), "Red");
            return;
        }
        var wasEditing = _editing is not null;
        ResetForm();
        _page = 0;
        if (_view != TaskView.Open) { _view = TaskView.Open; _views.Select(0, raise: false); }
        Hint(wasEditing ? L.T("ذخیره شد.", "Saved.") : L.T("اضافه شد.", "Added."), "Muted");
        _title.Focus();
    }

    private void Edit(TodoItem item)
    {
        _editing = item.Id;
        _title.Text = item.Title;
        _category.Text = item.Category;
        _notes.Text = item.Notes;
        _originalDue = item.Due;
        _originalReminder = item.RemindBefore;
        _dayChips.Children[^1].Visibility = Visibility.Collapsed;
        _remindChips.Children[^1].Visibility = Visibility.Collapsed;
        _important.IsChecked = item.Important;
        ShowDetails(true);
        if (item.Due is { } due)
        {
            _hour.IsEnabled = _minute.IsEnabled = _remindChips.IsEnabled = true;
            // The original absolute date must not drift if the user edits across midnight.
            _dayOffset = TaskPanel.KeepExisting;
            if (_dayOffset == TaskPanel.KeepExisting)
            {
                var oldDate = (RadioButton)_dayChips.Children[^1];
                oldDate.Content = Fa.Date(due);
                oldDate.Visibility = Visibility.Visible;
            }
            SelectChip(_dayChips, Array.FindIndex(Days, d => d.days == _dayOffset));
            _hour.Text = due.Hour.ToString("00");
            _minute.Text = due.Minute.ToString("00");
        }
        else
        {
            _dayOffset = -1;
            _hour.IsEnabled = _minute.IsEnabled = _remindChips.IsEnabled = false;
            SelectChip(_dayChips, 0);
        }
        var r = Array.FindIndex(Reminders, x => x.minutes == item.RemindBefore);
        _remind = r >= 0 ? item.RemindBefore : TaskPanel.KeepExisting;
        if (_remind == TaskPanel.KeepExisting)
        {
            var oldReminder = (RadioButton)_remindChips.Children[^1];
            oldReminder.Content = L.T($"{Fa.Digits(item.RemindBefore.ToString())} دقیقه قبل", $"{item.RemindBefore} min before");
            oldReminder.Visibility = Visibility.Visible;
        }
        SelectChip(_remindChips, r >= 0 ? r : Reminders.Length - 1);
        _saveText.Text = L.T("ذخیره‌ی تغییرات", "Save changes");
        _saveIcon.Glyph = "chk";
        _cancelEdit.Visibility = Visibility.Visible;
        _hint.Text = "";
        if (_save.IsLoaded)
        {
            Motion.Pop(_saveIcon);
            CMo.Appear(_cancelEdit, 0, 8, 0.45);
            Motion.Pop(_title);
        }
        _title.Focus();
        _title.CaretIndex = _title.Text.Length;
    }

    internal void EditForTest(TodoItem item) => Edit(item);
    internal void SaveTitleForTest(string title) { _title.Text = title; Save(); }
    internal bool DetailsVisible => _details.Visibility == Visibility.Visible;

    public override void Refresh()
    {
        _loading = true;
        _remindersOn.IsChecked = Hub.Settings.TaskReminders;
        _alarmOn.IsChecked = Hub.Settings.AlarmSound;
        _loading = false;
        RefreshList();
    }

    private void RefreshList()
    {
        var now = DateTime.Now;
        var book = Hub.Tasks;

        // the segmented control keeps its sliding thumb; only the counts in its labels change
        for (var i = 0; i < ViewDefs.Length; i++)
        {
            var count = book.View(ViewDefs[i].view, now).Count();
            _views.SetLabel(i, $"{L.T(ViewDefs[i].fa, ViewDefs[i].en)} ({Fa.Digits(count.ToString())})");
        }
        _views.Select(Array.FindIndex(ViewDefs, v => v.view == _view), raise: false);

        _list.Children.Clear();
        _rows.Begin();
        var ordered = book.View(_view, now).ToList();
        _page = TaskPanel.BoundedPage(_page, ordered.Count);
        var items = TaskPanel.Page(ordered, _page);
        if (items.Count == 0)
        {
            var text = _view switch
            {
                TaskView.Open => L.T("کاری نمونده. از بالا یه کار اضافه کن.", "No open tasks. Add one above."),
                TaskView.Upcoming => L.T("کار پیش‌رویی نیست.", "Nothing coming up."),
                TaskView.NoDate => L.T("کاری بدون موعد نداری.", "No tasks without a date."),
                _ => L.T("هنوز کاری انجام نشده.", "Nothing finished yet."),
            };
            var empty = new StackPanel { Orientation = Orientation.Horizontal };
            empty.Children.Add(new IconBadge("tasks", "HueA", 40, 20, 12) { Margin = new Thickness(0, 0, 14, 0) });
            empty.Children.Add(new TextBlock { Text = text, Style = St("Body"), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
            var emptyCard = new GlassCard { Padding = new Thickness(24, 18, 24, 18), Child = empty };
            _list.Children.Add(_rows.Item("empty:" + _view, emptyCard));
            _rows.End();
            return;
        }
        foreach (var item in items) _list.Children.Add(_rows.Item(item.Id.ToString(), Row(item, now, false)));
        if (TaskPanel.Pages(ordered.Count) > 1)
        {
            var nav = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            var back = ListUi.Btn(null, L.T("قبلی", "Previous"), "Btn", () => { _page--; RefreshList(); });
            var next = ListUi.Btn(null, L.T("بعدی", "Next"), "Btn", () => { _page++; RefreshList(); });
            back.IsEnabled = _page > 0;
            next.IsEnabled = _page + 1 < TaskPanel.Pages(ordered.Count);
            nav.Children.Add(back);
            nav.Children.Add(new TextBlock { Text = $"{Fa.Digits((_page + 1).ToString())} / {Fa.Digits(TaskPanel.Pages(ordered.Count).ToString())}", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10,0,10,0) });
            nav.Children.Add(next);
            _list.Children.Add(nav);
        }
        _rows.End();
        if (_view == TaskView.Done)
        {
            var clear = new Button { Style = St("Btn"), Padding = new Thickness(16, 9, 16, 9), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) };
            var clearRow = new StackPanel { Orientation = Orientation.Horizontal };
            clearRow.Children.Add(new Icon("trash", 16) { Margin = new Thickness(0, 0, 8, 0) });
            clearRow.Children.Add(new TextBlock { Text = L.T("پاک کردن انجام‌شده‌های قدیمی‌تر از یک ماه", "Clear finished tasks older than a month"), VerticalAlignment = VerticalAlignment.Center });
            clear.Content = clearRow;
            clear.Click += (_, _) =>
            {
                var cutoff = DateTime.Now.AddMonths(-1);
                var n = Hub.Tasks.All.Count(t => t.Done && (t.DoneAt ?? t.Created) < cutoff);
                if (n == 0) return;
                if (!ConfirmWindow.AskAlways(L.T("پاک کردن کارهای انجام‌شده", "Clear finished tasks"),
                        L.T($"{Fa.Digits(n.ToString())} کار انجام‌شده‌ی قدیمی‌تر از یک ماه برای همیشه پاک می‌شن.", $"{n} finished task(s) older than a month will be deleted for good."),
                        L.T("پاک کن", "Delete"), danger: true)) return;
                Hub.Tasks.ClearDone(cutoff);
            };
            _list.Children.Add(clear);
        }
    }

    private FrameworkElement Row(TodoItem item, DateTime now, bool elevated)
    {
        var overdue = TaskBook.IsOverdue(item, now);
        var card = new GlassCard { Padding = new Thickness(16, 12, 12, 12), Margin = new Thickness(0, 0, 0, 10), Lift = false, Elevated = false };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var done = new CheckBox
        {
            Style = St("Check"), IsChecked = item.Done, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0),
            ToolTip = item.Done ? L.T("برگردوندن به کارهای باز", "Mark as not done") : L.T("انجام شد", "Mark as done"),
        };
        System.Windows.Automation.AutomationProperties.SetName(done, item.Title);
        done.Click += (_, _) =>
        {
            var finished = done.IsChecked == true;
            // the row springs out first (it leaves this view either way), then the list changes
            CMo.Leave(card, () =>
            {
                if (finished) Hub.Tasks.Complete(item.Id);
                else Hub.Tasks.Reopen(item.Id);
            });
        };
        grid.Children.Add(done);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        var title = new TextBlock
        {
            Text = (item.Important ? "★ " : "") + item.Title, FontSize = 14.5, FontWeight = FontWeights.Bold, Foreground = Res("Text"), TextWrapping = TextWrapping.Wrap,
            TextDecorations = item.Done ? TextDecorations.Strikethrough : null, Opacity = item.Done ? 0.55 : 1,
        };
        text.Children.Add(title);
        var parts = new List<string>();
        if (item.Due is { } due) parts.Add(Fa.DayOf(due, now));
        else if (!item.Done) parts.Add(L.T("بدون موعد", "No date"));
        if (item.Done && item.DoneAt is { } at) parts.Add(L.T($"انجام شد: {Fa.DayOf(at, now)}", $"Done: {Fa.DayOf(at, now)}"));
        if (item.Category.Length > 0) parts.Add(item.Category);
        if (!item.Done && item.RemindBefore >= 0 && item.RemindedAt is null) parts.Add(L.T("⏰ یادآور", "⏰ reminder"));
        if (overdue) parts.Insert(0, L.T("گذشته", "Overdue"));
        text.Children.Add(new TextBlock
        {
            Text = string.Join("  ·  ", parts), Style = St("Label"), Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap,
            Foreground = overdue ? Res("Red") : Res("Muted"),
        });
        Grid.SetColumn(text, 2);
        grid.Children.Add(text);

        if (item.Due is { } when)
        {
            var time = new TextBlock
            {
                Text = Fa.Clock(when), FontSize = 17, FontWeight = FontWeights.Bold, FontFamily = (FontFamily)Application.Current.Resources["Num"], FlowDirection = FlowDirection.LeftToRight,
                Foreground = overdue ? Res("Red") : item.Done ? Res("Muted") : Res("Text"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0),
            };
            Grid.SetColumn(time, 3);
            grid.Children.Add(time);
        }

        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        Button Small(string glyph, string tip, Action click, string? brush = null)
        {
            var b = IconButton(glyph, tip, click);
            System.Windows.Automation.AutomationProperties.SetName(b, tip);
            if (brush is not null) b.Foreground = Res(brush);
            return b;
        }
        if (!item.Done)
        {
            if (overdue || item.RemindedAt is not null)
                actions.Children.Add(Small("bell", L.T("یک ساعت دیگه یادم بنداز", "Remind me in an hour"), () => Hub.Tasks.Snooze(item.Id, 60, DateTime.Now)));
            actions.Children.Add(Small("edit", L.T("ویرایش", "Edit"), () => Edit(item)));
        }
        actions.Children.Add(Small("trash", L.T("حذف", "Delete"), () =>
        {
            if (!ConfirmWindow.Ask(L.T("حذف کار", "Delete task"), L.T($"«{item.Title}» حذف می‌شه.", $"“{item.Title}” will be deleted."), L.T("حذف کن", "Delete"), danger: true)) return;
            CMo.Leave(card, () => Hub.Tasks.Remove(item.Id));
        }, "Red"));
        Grid.SetColumn(actions, 4);
        grid.Children.Add(actions);
        card.Child = grid;
        return card;
    }
}

/// <summary>A focus and break timer with optional task name, and today's focus time.</summary>
public sealed class FocusPage : PageBase
{
    private readonly RingGauge _ring = new() { Width = 188, Height = 188 };
    private readonly TextBlock _phase = new() { FontSize = 13, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _clock = new() { FontSize = 46, FontWeight = FontWeights.Bold, FontFamily = (FontFamily)Application.Current.Resources["Num"], HorizontalAlignment = HorizontalAlignment.Center, FlowDirection = FlowDirection.LeftToRight, LineHeight = 54, LineStackingStrategy = LineStackingStrategy.BlockLineHeight };
    private readonly TextBlock _round = new() { Style = St("Label"), HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 150 };
    private readonly TextBox _task = new() { Style = St("Input"), MaxLength = TaskBook.MaxTitle, Margin = new Thickness(0, 4, 0, 0) };
    private readonly Button _start = new() { Style = St("BtnPrimary"), Padding = new Thickness(22, 10, 22, 10), Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button _pause = new() { Style = St("Btn"), Padding = new Thickness(18, 10, 18, 10), Margin = new Thickness(0, 0, 8, 0) };
    private readonly Icon _pauseIcon = new("pause", 17) { Margin = new Thickness(0, 0, 8, 0) };
    private readonly TextBlock _pauseText = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _skip = new() { Style = St("Btn"), Padding = new Thickness(18, 10, 18, 10), Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button _stop = new() { Style = St("BtnDanger"), Padding = new Thickness(18, 10, 18, 10) };
    private readonly TextBlock _today = new() { Style = St("Body"), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _sessionsValue = new() { FontSize = 26, FontWeight = FontWeights.Bold, FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _minutesValue = new() { FontSize = 26, FontWeight = FontWeights.Bold, FlowDirection = FlowDirection.LeftToRight, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly StackPanel _recent = new();
    private bool _loading;
    private Slider _focus = null!, _short = null!, _long = null!, _rounds = null!;
    private readonly Switch _auto = new();
    private readonly Blocks _root = new();
    private readonly CMo.Memo _recentRows;
    private readonly StackPanel _durations = new();
    private readonly TextBlock _durationSummary = new() { Style = St("Label"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,3,0,6) };
    private readonly StackPanel _advanced = new() { Visibility = Visibility.Collapsed };
    private IReadOnlyList<FocusSession>? _historySource;
    private FocusSession? _lastHistoryItem;
    private int _historyCount = -1;
    private DateTime _historyDate;
    internal int HistoryRefreshes { get; private set; }
    private bool? _wasRunning;
    private FocusPhase? _lastPhase;
    private bool _lastPaused;

    public override string PageTitle => L.T("کارها و تمرکز", "Tasks & focus");
    public override string PageSubtitle => L.T("برای بازی یا کار روی سیستم یک تایمر اختیاری راه بنداز و به‌موقع استراحت کن. هیچ بازی بسته نمی‌شه.", "Use an optional timer for gaming or desktop work and take a break when ready. It never closes your game.");

    public FocusPage()
    {
        GroupC.EnsureIcons();

        // ---- hero: ring with the clock, the task box and the buttons ---------------------------------
        var hero = new GlassCard { Padding = new Thickness(0), Background = Res("HeroGradient") };
        var decor = new Border { Background = Res("HeroGlow"), IsHitTestVisible = false };
        var inner = new Grid { Margin = new Thickness(24, 20, 24, 20) };
        inner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        inner.ColumnDefinitions.Add(new ColumnDefinition());

        var ringBox = new Grid { Width = 188, Height = 188, Margin = new Thickness(0, 0, 20, 0), VerticalAlignment = VerticalAlignment.Center };
        ringBox.Children.Add(_ring);
        var mid = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        _phase.Foreground = Res("Accent");
        _clock.Foreground = Res("Text");
        mid.Children.Add(_phase);
        mid.Children.Add(_clock);
        mid.Children.Add(_round);
        ringBox.Children.Add(mid);
        inner.Children.Add(ringBox);

        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(info, 1);
        var eyebrow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        eyebrow.Children.Add(new IconBadge("clk", "HueA", 36, 19, 11) { Margin = new Thickness(0, 0, 12, 0) });
        eyebrow.Children.Add(new TextBlock { Text = L.T("تایمر بازی و تمرکز", "Gaming & focus timer"), FontSize = 19, FontWeight = FontWeights.Bold, Foreground = Res("Text"), VerticalAlignment = VerticalAlignment.Center });
        info.Children.Add(eyebrow);
        info.Children.Add(new TextBlock { Text = L.T("اسم بازی یا کار (اختیاری)", "Game or task (optional)"), Style = St("Label") });
        info.Children.Add(_task);
        var row = new WrapPanel { Margin = new Thickness(0, 18, 0, 0) };
        var startRow = new StackPanel { Orientation = Orientation.Horizontal };
        startRow.Children.Add(new Icon("play", 17) { Margin = new Thickness(0, 0, 8, 0) });
        startRow.Children.Add(new TextBlock { Text = L.T("شروع تایمر", "Start timer"), VerticalAlignment = VerticalAlignment.Center });
        _start.Content = startRow;
        var pauseRow = new StackPanel { Orientation = Orientation.Horizontal };
        pauseRow.Children.Add(_pauseIcon);
        pauseRow.Children.Add(_pauseText);
        _pause.Content = pauseRow;
        var skipRow = new StackPanel { Orientation = Orientation.Horizontal };
        skipRow.Children.Add(new Icon("skip", 17) { Margin = new Thickness(0, 0, 8, 0) });
        skipRow.Children.Add(new TextBlock { Text = L.T("رد کردن", "Skip"), VerticalAlignment = VerticalAlignment.Center });
        _skip.Content = skipRow;
        var stopRow = new StackPanel { Orientation = Orientation.Horizontal };
        stopRow.Children.Add(new Icon("stop", 17) { Margin = new Thickness(0, 0, 8, 0) });
        stopRow.Children.Add(new TextBlock { Text = L.T("توقف", "Stop"), VerticalAlignment = VerticalAlignment.Center });
        _stop.Content = stopRow;
        row.Children.Add(_start);
        row.Children.Add(_pause);
        row.Children.Add(_skip);
        row.Children.Add(_stop);
        info.Children.Add(row);
        inner.Children.Add(info);
        inner.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        inner.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        void Adapt(double width)
        {
            bool narrow = width < 500;
            Grid.SetRow(info, narrow ? 1 : 0);
            Grid.SetColumn(info, narrow ? 0 : 1);
            Grid.SetColumnSpan(info, narrow ? 2 : 1);
            Grid.SetColumnSpan(ringBox, narrow ? 2 : 1);
            ringBox.HorizontalAlignment = narrow ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            ringBox.Margin = narrow ? new Thickness(0,0,0,14) : new Thickness(0,0,20,0);
        }
        inner.SizeChanged += (_, e) => Adapt(e.NewSize.Width);
        _start.Click += (_, _) => { if (Hub.Focus.Phase == FocusPhase.Idle) Hub.Focus.Start(DateTime.Now, _task.Text); Update(); };
        TextCommit.Bind(_task, _start);
        _pause.Click += (_, _) =>
        {
            if (Hub.Focus.Paused) Hub.Focus.Resume(DateTime.Now);
            else Hub.Focus.Pause(DateTime.Now);
            Hub.Store.Save();
            Update();
        };
        _skip.Click += (_, _) =>
        {
            Hub.Focus.Skip(DateTime.Now);
            Hub.Store.Save();
        };
        _stop.Click += (_, _) =>
        {
            Hub.Focus.Stop(DateTime.Now);
            Hub.Store.Save();
        };
        var outer = new Grid();
        outer.Children.Add(decor);
        outer.Children.Add(inner);
        outer.SizeChanged += (_, e) => outer.Clip = new RectangleGeometry(new Rect(0, 0, e.NewSize.Width, e.NewSize.Height), 17, 17);
        hero.Child = outer;
        _root.Add(SectionArtwork.Apply(hero, "focus", .49), Blocks.At(0, 0, 12));

        // ---- durations ---------------------------------------------------------------------------
        var (setCard, set) = Ui2.Card(L.T("مدت بازی و استراحت", "Session & break length"));
        setCard.Padding = new Thickness(24, 20, 24, 18);
        var presets = new WrapPanel { Margin = new Thickness(0,8,0,8) };
        set.Children.Add(new TextBlock { Text = L.T("پیشنهاد سریع (دقیقه: بازی / استراحت)", "Quick choices (minutes: play / break)"), Style = St("Label") });
        set.Children.Add(_durationSummary);
        set.Children.Add(_durations);
        _durations.Children.Add(presets);
        for (int i = 0; i < TaskPanel.Presets.Length; i++)
        {
            int index = i; var preset = TaskPanel.Presets[i];
            var button = ListUi.Btn(null, $"{Fa.Digits(preset.Play.ToString())} / {Fa.Digits(preset.Break.ToString())}", "Btn",
                () =>
                {
                    if (Hub.Focus.Phase != FocusPhase.Idle) return;
                    TaskPanel.ApplyPreset(Hub.Settings.Focus, index);
                    Hub.Store.Save();
                    Refresh();
                });
            button.Margin = new Thickness(0,0,8,6);
            presets.Children.Add(button);
        }
        var toggleAdvanced = new Button { Style = St("Btn"), HorizontalAlignment = HorizontalAlignment.Left, Content = L.T("مدت دلخواه و تنظیمات بیشتر", "Custom timing & options") };
        toggleAdvanced.Click += (_, _) => _advanced.Visibility = _advanced.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        _durations.Children.Add(toggleAdvanced);
        _durations.Children.Add(_advanced);
        Slider SliderRow(string label, double min, double max, Func<double, string> format, out TextBlock value)
        {
            var r = Ui2.SliderRow(label, min, max, 1, format);
            r.row.Margin = new Thickness(0, 10, 0, 0);
            _advanced.Children.Add(r.row);
            value = r.value;
            return r.slider;
        }
        string Min(double v) => L.T($"{Fa.Digits(((int)v).ToString())} دقیقه", $"{(int)v} min");
        _focus = SliderRow(L.T("بازی / تمرکز", "Play / focus"), 1, 240, Min, out _);
        _short = SliderRow(L.T("استراحت کوتاه", "Short break"), 1, 60, Min, out _);
        _long = SliderRow(L.T("استراحت بلند", "Long break"), 1, 120, Min, out _);
        _rounds = SliderRow(L.T("دور تا استراحت بلند", "Rounds before long break"), 1, 12, v => Fa.Digits(((int)v).ToString()), out _);
        _advanced.Children.Add(K.SettingRow(L.T("بعد از هر مرحله خودکار ادامه بده", "Continue to the next step by itself"), _auto, hint: null));
        ((FrameworkElement)_advanced.Children[^1]).Margin = new Thickness(0, 12, 0, 0);
        void Save()
        {
            if (_loading || Hub.Focus.Phase != FocusPhase.Idle) return;
            var f = Hub.Settings.Focus;
            f.FocusMinutes = (int)_focus.Value;
            f.ShortBreakMinutes = (int)_short.Value;
            f.LongBreakMinutes = (int)_long.Value;
            f.RoundsBeforeLongBreak = (int)_rounds.Value;
            f.AutoContinue = _auto.IsChecked == true;
            Hub.Store.Save();
        }
        foreach (var s in new[] { _focus, _short, _long, _rounds }) s.ValueChanged += (_, _) => Save();
        _auto.Click += (_, _) => Save();
        SectionArtwork.Heading(set, "focus", "HueD");
        _root.Add(setCard, Blocks.At(1, 0, 7));

        // ---- today -------------------------------------------------------------------------------
        var (todayCard, today) = Ui2.Card(L.T("امروز", "Today"));
        todayCard.Padding = new Thickness(24, 20, 24, 18);
        var stats = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        stats.ColumnDefinitions.Add(new ColumnDefinition());
        stats.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        stats.ColumnDefinitions.Add(new ColumnDefinition());
        var sessionsTile = MiniStat(_sessionsValue, L.T("جلسه‌ی کامل", "complete sessions"), "HueB");
        var minutesTile = MiniStat(_minutesValue, L.T("دقیقه تمرکز", "focus minutes"), "HueA");
        Grid.SetColumn(minutesTile, 2);
        stats.Children.Add(sessionsTile);
        stats.Children.Add(minutesTile);
        today.Children.Add(stats);
        _today.Margin = new Thickness(0, 12, 0, 0);
        today.Children.Add(_today);
        _recent.Margin = new Thickness(0, 6, 0, 0);
        today.Children.Add(_recent);
        _root.Add(todayCard, Blocks.At(1, 7, 5));

        Content = _root;
        _recentRows = new CMo.Memo(_recent);
        CMo.CascadeOnLoad(this, _root);
        While<Action>(h => Hub.TasksChanged += h, h => Hub.TasksChanged -= h, () => Dispatcher.BeginInvoke(() => { if (IsVisible) Update(); }));
    }

    private static Border MiniStat(TextBlock value, string caption, string tint)
    {
        value.Foreground = Res("Text");
        var box = new StackPanel();
        box.Children.Add(value);
        box.Children.Add(new TextBlock { Text = caption, Style = St("Label"), Margin = new Thickness(0, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
        var tile = new Border { Style = St("Card"), Padding = new Thickness(16, 12, 16, 12), Child = box, Background = Res(tint + "Soft") };
        return tile;
    }

    public override void Refresh()
    {
        _loading = true;
        var f = Hub.Settings.Focus;
        _focus.Value = Math.Clamp(f.FocusMinutes, 1, 240);
        _short.Value = Math.Clamp(f.ShortBreakMinutes, 1, 60);
        _long.Value = Math.Clamp(f.LongBreakMinutes, 1, 120);
        _rounds.Value = Math.Clamp(f.RoundsBeforeLongBreak, 1, 12);
        _auto.IsChecked = f.AutoContinue;
        _loading = false;
        Update();
    }

    public override void OnSecond() => Update();

    private void Update()
    {
        var focus = Hub.Focus;
        var now = DateTime.Now;
        var lengths = Hub.Settings.Focus;
        var lengthText = L.T($"{Fa.Digits(lengths.FocusMinutes.ToString())} دقیقه بازی / تمرکز · {Fa.Digits(lengths.ShortBreakMinutes.ToString())} دقیقه استراحت",
            $"{lengths.FocusMinutes} min play / focus · {lengths.ShortBreakMinutes} min break");
        if (_durationSummary.Text != lengthText) _durationSummary.Text = lengthText;
        var running = focus.Phase != FocusPhase.Idle;
        var phaseText = focus.Phase switch
        {
            FocusPhase.Focus => L.T("تمرکز", "Focus") + (focus.Paused ? L.T(" (مکث)", " (paused)") : ""),
            FocusPhase.ShortBreak => L.T("استراحت کوتاه", "Short break") + (focus.Paused ? L.T(" (مکث)", " (paused)") : ""),
            FocusPhase.LongBreak => L.T("استراحت بلند", "Long break") + (focus.Paused ? L.T(" (مکث)", " (paused)") : ""),
            _ => L.T("آماده‌ای؟", "Ready?"),
        };
        if (_phase.Text != phaseText) _phase.Text = phaseText;
        var left = running ? focus.Remaining(now) : TimeSpan.FromMinutes(Math.Clamp(Hub.Settings.Focus.FocusMinutes, 1, 240));
        var clock = Fa.Digits($"{(int)left.TotalMinutes:00}:{left.Seconds:00}");
        if (_clock.Text != clock) _clock.Text = clock;
        // The ring follows the clock, with a different color for a break or pause.
        // No animation clock or history rebuild is needed during a normal timer tick.
        var fraction = running ? Math.Clamp(1 - focus.Progress(now), 0, 1) : 1;
        var stepChanged = _wasRunning != running || _lastPhase != focus.Phase || _lastPaused != focus.Paused;
        if (stepChanged)
        {
            _ring.ArcBrush = !running ? null : focus.Paused ? Res("HueC") : focus.Phase == FocusPhase.Focus ? null : Res("HueB");
            _ring.Fraction = fraction;
        }
        else if (running && !focus.Paused && Math.Abs(_ring.Fraction - fraction) > .00001) _ring.Fraction = fraction;
        _durations.IsEnabled = !running;
        var round = running ? L.T($"دور {Fa.Digits(focus.Round.ToString())}", $"Round {focus.Round}") + (focus.Task.Length > 0 ? " · " + focus.Task : "") : "";
        if (_round.Text != round) _round.Text = round;
        _task.IsEnabled = !running;
        _start.Visibility = running ? Visibility.Collapsed : Visibility.Visible;
        _pause.Visibility = _skip.Visibility = _stop.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        _pauseText.Text = focus.Paused ? L.T("ادامه", "Resume") : L.T("مکث", "Pause");
        if (_pauseIcon.Glyph != (focus.Paused ? "play" : "pause") && _pause.IsLoaded) Motion.Pop(_pauseIcon);
        _pauseIcon.Glyph = focus.Paused ? "play" : "pause";
        if (_wasRunning is { } before && before != running && IsLoaded)
        {
            // the buttons that just appeared spring in one after another
            var shown = running ? new FrameworkElement[] { _pause, _skip, _stop } : [_start];
            for (var i = 0; i < shown.Length; i++) CMo.Appear(shown[i], i, 8, 0.45);
        }
        _wasRunning = running;
        _lastPhase = focus.Phase;
        _lastPaused = focus.Paused;

        var source = Hub.State.FocusLog;
        var last = source.LastOrDefault();
        if (ReferenceEquals(source, _historySource) && source.Count == _historyCount && ReferenceEquals(last, _lastHistoryItem) && now.Date == _historyDate)
            return;
        _historySource = source;
        _historyCount = source.Count;
        _lastHistoryItem = last;
        _historyDate = now.Date;
        HistoryRefreshes++;
        var sessions = source.Where(s => s.Start.Date == now.Date).ToList();
        var minutes = sessions.Sum(s => s.Minutes);
        CMo.CountInt(_sessionsValue, sessions.Count(s => s.Completed));
        CMo.CountInt(_minutesValue, (int)Math.Round((double)minutes));
        _today.Text = sessions.Count == 0
            ? L.T("امروز هنوز جلسه‌ی تمرکزی نداشتی.", "No focus session yet today.")
            : L.T($"امروز {Fa.Digits(sessions.Count(s => s.Completed).ToString())} جلسه‌ی کامل و {Fa.Duration(TimeSpan.FromMinutes(minutes))} تمرکز داشتی.",
                $"Today: {sessions.Count(s => s.Completed)} complete session(s), {Fa.Duration(TimeSpan.FromMinutes(minutes))} of focus.");
        _recent.Children.Clear();
        _recentRows.Begin();
        foreach (var s in sessions.AsEnumerable().Reverse().Take(6))
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            line.Children.Add(new IconBadge(s.Completed ? "chk" : "clk", s.Completed ? "HueB" : "HueC", 26, 14, 8) { Margin = new Thickness(0, 0, 10, 0) });
            line.Children.Add(new TextBlock
            {
                Style = St("Label"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
                Text = $"{Fa.Clock(s.Start)} · {Fa.Duration(TimeSpan.FromMinutes(s.Minutes))}" + (s.Completed ? "" : L.T(" · ناتمام", " · stopped early")) + (s.Task.Length > 0 ? " · " + s.Task : ""),
            });
            _recent.Children.Add(_recentRows.Item(s.Start.Ticks + ":" + s.Completed, line));
        }
        _recentRows.End();
    }
}

/// <summary>A compact weekly activity view. Detailed history remains available without filling the main view with charts.</summary>
public sealed class WeeklyReportPage : PageBase
{
    private readonly TextBlock _weekTitle = new() { Style = St("H2"), TextWrapping = TextWrapping.Wrap };
    private readonly Segmented _weekPick = new([L.T("این هفته", "This week"), L.T("هفته‌ی قبل", "Last week")], 0, compact: true) { Margin = new Thickness(0, 12, 0, 8) };
    private readonly StackPanel _summary = new(), _details = new() { Visibility = Visibility.Collapsed };
    private readonly Button _showDetails = new() { Style = St("Btn"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0), Content = L.T("جزئیات بیشتر", "More details") };
    private bool _previous;

    public override string PageTitle => L.T("کارها و تمرکز", "Tasks & focus");
    public override string PageSubtitle => L.T("خلاصهٔ بازی، تمرکز و کارها در هفته؛ بدون هدف اجباری یا رتبه‌بندی.", "Weekly gaming, focus and tasks at a glance. No targets or rankings.");

    public WeeklyReportPage()
    {
        var root = new StackPanel();
        var (card, body) = Ui2.Card(L.T("فعالیت هفتگی", "Weekly activity"));
        body.Children.Add(_weekTitle);
        body.Children.Add(_weekPick);
        body.Children.Add(_summary);
        body.Children.Add(_showDetails);
        body.Children.Add(_details);
        root.Children.Add(card);
        Content = root;
        _weekPick.Changed += i => { _previous = i == 1; Refresh(); };
        _showDetails.Click += (_, _) =>
        {
            _details.Visibility = _details.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            _showDetails.Content = _details.Visibility == Visibility.Visible ? L.T("بستن جزئیات", "Hide details") : L.T("جزئیات بیشتر", "More details");
            if (_details.Visibility == Visibility.Visible) Refresh(); else _details.Children.Clear();
        };
        While<Action>(h => Hub.TasksChanged += h, h => Hub.TasksChanged -= h, () =>
        {
            if (IsVisible) Dispatcher.BeginInvoke(() => { if (IsVisible) Refresh(); });
        });
    }

    private static void AddLine(StackPanel panel, string icon, string color, string title, string sub)
    {
        if (panel.Children.Count > 0) panel.Children.Add(Divider());
        panel.Children.Add(Row(icon, color, title, sub));
    }

    public override void Refresh()
    {
        var now = DateTime.Now;
        var week = WeekMath.StartOf(now, persianWeek: !L.En);
        var start = _previous ? week.AddDays(-7) : week;
        var from = start.ToDateTime(TimeOnly.MinValue);
        var to = from.AddDays(7);
        var report = WeekReport.Build(Hub.Tasks.All, Hub.State.FocusLog, start, now);
        _weekTitle.Text = $"{Fa.Date(from)} – {Fa.Date(to.AddDays(-1))}";
        _weekPick.Select(_previous ? 1 : 0, raise: false);
        var games = Hub.State.GameHistory.Where(g => g.Start >= from && g.Start < to).ToList();
        _summary.Children.Clear();
        AddLine(_summary, "mon", "HueD", L.T("زمان بازی ثبت‌شده", "Logged gaming time"),
            $"{Fa.Duration(TimeSpan.FromMinutes(games.Sum(g => g.Minutes)))} · {L.T($"{Fa.Digits(games.Count.ToString())} جلسه", $"{games.Count} session(s)")}");
        AddLine(_summary, "clk", "HueA", L.T("تایمر تمرکز و استراحت", "Focus & break timer"),
            $"{Fa.Duration(TimeSpan.FromMinutes(report.FocusMinutes))} · {L.T($"{Fa.Digits(report.FocusSessions.ToString())} جلسهٔ کامل", $"{report.FocusSessions} complete session(s)")}");
        AddLine(_summary, "chk", "HueB", L.T("کارهای انجام‌شده", "Tasks completed"),
            $"{Fa.Digits(report.Completed.ToString())}");
        if (_details.Visibility != Visibility.Visible) return;
        _details.Children.Clear();
        var (down, up) = Hub.Usage.Total(start, start.AddDays(6));
        var energy = Hub.State.Energy.Where(e => e.Date >= start && e.Date < start.AddDays(7)).ToList();
        AddLine(_details, "net", "HueB", L.T("اینترنت مصرف‌شده", "Internet used"), $"↓{Fa.Bytes(down)} ↑{Fa.Bytes(up)}");
        AddLine(_details, "bolt", "HueC", L.T("مصرف برق ثبت‌شده", "Recorded power use"),
            energy.Count == 0 ? L.T("هنوز اندازه‌گیری نشده", "Not measured yet") : L.T($"حدود {Fa.N(energy.Sum(e => e.TotalWh) / 1000, 1)} کیلووات‌ساعت", $"About {Fa.N(energy.Sum(e => e.TotalWh) / 1000, 1)} kWh"));
        AddLine(_details, "clk", "HueA", L.T("کارهای انجام‌شده سر موعد یا بی‌موعد", "Tasks completed on time or without a due date"), Fa.Digits(report.CompletedOnTime.ToString()));
        AddLine(_details, "alarm", "HueE", L.T("کارهای گذشتهٔ باز (اکنون)", "Overdue open tasks (now)"), Fa.Digits(report.OverdueNow.ToString()));
        for (int i = 0; i < 7; i++)
        {
            var day = start.AddDays(i);
            AddLine(_details, "clk", "HueD", Fa.DayName(day.DayOfWeek),
                L.T($"{Fa.Digits(report.CompletedPerDay[i].ToString())} کار · {Fa.Duration(TimeSpan.FromMinutes(report.FocusPerDay[i]))} تمرکز",
                    $"{report.CompletedPerDay[i]} tasks · {Fa.Duration(TimeSpan.FromMinutes(report.FocusPerDay[i]))} focus"));
        }
    }
}
