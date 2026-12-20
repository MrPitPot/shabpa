using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Shabpa.Core;
namespace Shabpa.Kit;

internal sealed partial class DesktopBoofi
{
    private Window? _chat;
    private readonly BoofiChat _talk = new();
    private void OpenChat()
    {
        if (_closed || _paused || !IsVisible) return;
        if (_chat != null) { _chat.Activate(); return; }
        var en=L.En;
        var panel=new StackPanel { Margin=new Thickness(16) };
        var answer=new TextBlock { TextWrapping=TextWrapping.Wrap, MinHeight=65, FontSize=15,
            Text=L.T("سلام! اینجا آفلاین گپ می‌زنیم. بگو «چطوری» یا «جوک».","Hi! This chat works offline. Try how are you or joke.") };
        var input=new TextBox { MaxLength=160, MinHeight=32, Padding=new Thickness(5), IsUndoEnabled=false };
        var actions=new WrapPanel { Margin=new Thickness(0,8,0,0) };
        panel.Children.Add(answer);panel.Children.Add(input);panel.Children.Add(actions);
        var win=new Window { Title=L.T("گفت‌وگو با بوفی","Chat with Boofi"), Owner=this, ShowInTaskbar=false,
            Width=350, SizeToContent=SizeToContent.Height, ResizeMode=ResizeMode.NoResize,
            WindowStartupLocation=WindowStartupLocation.CenterScreen, Content=panel,
            FlowDirection=en?FlowDirection.LeftToRight:FlowDirection.RightToLeft };
        _chat=win;
        win.Closed+=(_,_)=>{ _chat=null; input.Clear(); };
        void Send(string message)
        {
            var reply=_talk.Reply(message,en);
            input.Clear();
            if(reply.Page is { } page) { win.Close(); _open(page); return; }
            answer.Text=reply.Text;
            input.Focus();
        }
        void Add(string caption,string? command=null)
        {
            var button=new Button { Content=caption, Padding=new Thickness(7,5,7,5), Margin=new Thickness(2) };
            button.Click+=(_,_)=>Send(command??input.Text);
            actions.Children.Add(button);
        }
        Add(L.T("ارسال","Send"));Add(L.T("راهنما","Help"),"help");
        Add(L.T("گزارش بازی","Game report"),"playtime");Add(L.T("زمان‌بندی","Schedule"),"schedule");
        win.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape){e.Handled=true;win.Close();}};
        input.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){e.Handled=true;Send(input.Text);}};
        win.Show();win.Activate();input.Focus();
    }
}
