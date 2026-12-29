using System.IO;
using System.Windows;
using System.Windows.Controls;
using Shabpa.Core;
using Shabpa.Pages;

namespace Shabpa.Tests;

[Collection("Wpf")]
public class TaskPanelWpfTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Existing_navigation_routes_and_saved_task_fields_survive_simplification(bool english)
    {
        StaRunner.Run(() =>
        {
            StaRunner.EnsureApp();
            var hub = new Hub(new Store(Path.Combine(Path.GetTempPath(),"shabpa-task-panel-"+Guid.NewGuid().ToString("N"))),dryRun:true,demo:true);
            var prior = L.En;
            try
            {
                L.En=english;
                var page = new TasksPage();
                var layout = Assert.IsType<StackPanel>(page.Content);
                var host = Assert.Single(layout.Children.OfType<ContentControl>());
                Assert.IsType<FocusPage>(host.Content);
                page.Select("todo");
                var todo=Assert.IsType<TodoPage>(host.Content);
                Assert.False(todo.DetailsVisible);
                var due=DateTime.Now.AddDays(40).AddSeconds(10);
                var item=hub.Tasks.Add("old",due,47,"game","original notes",true)!;
                todo.EditForTest(item);
                Assert.True(todo.DetailsVisible);
                todo.SaveTitleForTest("edited");
                Assert.Equal(due,item.Due);
                Assert.Equal(47,item.RemindBefore);
                Assert.Equal("game",item.Category);
                Assert.Equal("original notes",item.Notes);
                Assert.True(item.Important);
                page.Select("report");
                Assert.IsType<WeeklyReportPage>(host.Content);
                page.Select("focus");
                var focus=Assert.IsType<FocusPage>(host.Content);
                focus.Refresh();
                var initial=focus.HistoryRefreshes;
                for(int i=0;i<10;i++) focus.OnSecond();
                Assert.Equal(initial,focus.HistoryRefreshes);
                hub.State.FocusLog.Add(new FocusSession { Start=DateTime.Now, Minutes=25,Completed=true });
                focus.OnSecond();
                Assert.Equal(initial+1,focus.HistoryRefreshes);
            }
            finally { L.En=prior; }
        });
    }
}
