using Shabpa.Core;
using System.Text.Json;

namespace Shabpa.Tests;

public class TaskPanelTests
{
    private static readonly DateTime Now = new(2026, 12, 29, 1, 0, 0);

    [Fact]
    public void Open_list_includes_overdue_today_upcoming_and_undated_without_finished_items()
    {
        var book = new TaskBook([]);
        book.Add("undated", now: Now);
        book.Add("tomorrow", Now.AddDays(1), now: Now);
        book.Add("overdue", Now.AddDays(-1), now: Now);
        book.Add("today", Now.AddHours(1), now: Now);
        var done = book.Add("done", now: Now)!;
        book.Complete(done.Id, Now);
        Assert.Equal(new[] { "overdue", "today", "tomorrow", "undated" }, book.View(TaskView.Open, Now).Select(t => t.Title));
        Assert.Single(book.View(TaskView.Done, Now));
        // Existing enum values are not remapped.
        Assert.Equal(0, (int)TaskView.Today);
        Assert.Equal(3, (int)TaskView.Done);
    }

    [Fact]
    public void Every_saved_item_is_accessible_on_a_bounded_page()
    {
        var book = new TaskBook([]);
        for (int i = 0; i < TaskBook.MaxTasks; i++) book.Add("item " + i, now: Now.AddSeconds(i));
        var all = book.View(TaskView.Open, Now).ToList();
        var pages = Enumerable.Range(0, TaskPanel.Pages(all.Count)).Select(i => TaskPanel.Page(all, i)).ToList();
        Assert.All(pages, p => Assert.InRange(p.Count, 1, TaskPanel.PageSize));
        Assert.Equal(all.Select(t => t.Id), pages.SelectMany(p => p).Select(t => t.Id));
        Assert.Equal(TaskPanel.Pages(all.Count) - 1, TaskPanel.BoundedPage(int.MaxValue, all.Count));
        Assert.Equal(0, TaskPanel.BoundedPage(-1, 0));
    }

    [Fact]
    public void Editing_a_date_keeps_the_absolute_value_even_after_midnight_and_preserves_custom_reminder()
    {
        var due = Now.AddDays(40).AddSeconds(35);
        var book = new TaskBook([]);
        var old = book.Add("saved", due, 43, "gaming", "keep this note", true, Now)!;
        var edited = TaskPanel.Due(TaskPanel.KeepExisting, Now.AddDays(1), old.Due, due.Hour, due.Minute);
        Assert.Equal(due, edited);
        Assert.Equal(43, TaskPanel.Reminder(TaskPanel.KeepExisting, old.RemindBefore));
        Assert.True(book.Update(old.Id,"new title",edited,TaskPanel.Reminder(TaskPanel.KeepExisting,old.RemindBefore),old.Category,old.Notes,old.Important));
        var copy = JsonSerializer.Deserialize<TodoItem>(JsonSerializer.Serialize(old))!;
        Assert.Equal(due, copy.Due);
        Assert.Equal("keep this note",copy.Notes);
        Assert.Equal("gaming",copy.Category);
        Assert.Equal(43,copy.RemindBefore);
        Assert.True(copy.Important);
        Assert.Equal(due.Date.AddHours(12).AddMinutes(5), TaskPanel.Due(TaskPanel.KeepExisting,Now,old.Due,12,5));
        Assert.Null(TaskPanel.Due(TaskPanel.NoDate,Now,old.Due,12,5));
    }

    [Theory]
    [InlineData(0,25,5)]
    [InlineData(1,50,10)]
    [InlineData(2,90,10)]
    public void Explicit_preset_keeps_saved_advanced_options_and_timer_is_optional(int preset, int play, int pause)
    {
        var settings = new FocusSettings { FocusMinutes=38, ShortBreakMinutes=7, LongBreakMinutes=33, RoundsBeforeLongBreak=8, AutoContinue=false };
        var log=new List<FocusSession>();
        var timer=new FocusTimer(()=>settings,log);
        Assert.Equal(FocusPhase.Idle,timer.Phase);
        TaskPanel.ApplyPreset(settings,preset);
        Assert.Equal(play,settings.FocusMinutes);
        Assert.Equal(pause,settings.ShortBreakMinutes);
        Assert.Equal(33,settings.LongBreakMinutes);
        Assert.Equal(8,settings.RoundsBeforeLongBreak);
        Assert.False(settings.AutoContinue);
        Assert.Equal(FocusPhase.Idle,timer.Phase);
        timer.Start(Now,"Game");
        Assert.Equal(TimeSpan.FromMinutes(play),timer.Remaining(Now));
        Assert.Equal(FocusPhase.Focus,timer.Tick(Now.AddMinutes(play)));
        Assert.Equal(TimeSpan.FromMinutes(pause),timer.Remaining(Now.AddMinutes(play)));
        Assert.Equal(FocusPhase.ShortBreak,timer.Tick(Now.AddMinutes(play+pause)));
        Assert.Equal(FocusPhase.Idle,timer.Phase);
        Assert.Single(log);
        Assert.Equal("Game",log[0].Task);
    }

    [Fact]
    public void Quick_notes_have_no_deadline_or_reminder_unless_requested()
    {
        var book=new TaskBook([]);
        var task=book.Add("update launcher",TaskPanel.Due(TaskPanel.NoDate,Now,null,1,0),-1,now:Now)!;
        Assert.Null(task.Due);
        Assert.Null(task.ReminderTime);
        Assert.Empty(book.TakeDueReminders(Now.AddDays(1)));
    }
}
