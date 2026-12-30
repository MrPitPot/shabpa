using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Shell;
using System.Windows.Automation;
using System.Windows.Media;
using Shabpa.Core;
using Shabpa.Kit;

namespace Shabpa;

/// <summary>Goal-first guide and the real bundled-module manager, both driven by FeatureCatalog.
/// Opening this window does not change settings or create feature pages.</summary>
internal sealed class FeatureGuideWindow : Window
{
    private readonly MainWindow _main;
    private readonly Hub _hub;
    private readonly StackPanel _body=new(){Margin=new Thickness(14)};
    private readonly bool _modules;
    internal FeatureGuideWindow(MainWindow main,Hub hub,bool modules)
    {
        _main=main;_hub=hub;_modules=modules;
        Owner=main;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Title=modules?L.T("امکانات بیشتر","More features"):L.T("از کجا شروع کنم؟","Getting started");
        Width=Math.Min(750,SystemParameters.WorkArea.Width-32);
        Height=Math.Min(740,SystemParameters.WorkArea.Height-48);
        MinWidth=340;MinHeight=340;
        FlowDirection=Ui.Flow;
        ShowInTaskbar=false;
        FontSize=13;
        FontWeight=FontWeights.Medium;
        SetResourceReference(FontFamilyProperty,"Ui");
        SetResourceReference(BackgroundProperty,"Bg");
        SetResourceReference(ForegroundProperty,"Text");
        TextOptions.SetTextFormattingMode(this,TextFormattingMode.Ideal);
        UseLayoutRounding=true;
        SnapsToDevicePixels=true;
        // The same custom caption and icon as MainWindow, not a stock Windows title bar.
        WindowChrome.SetWindowChrome(this,new WindowChrome{CaptionHeight=46,ResizeBorderThickness=new Thickness(6),
            GlassFrameThickness=new Thickness(0),UseAeroCaptionButtons=false,CornerRadius=new CornerRadius(0)});
        SourceInitialized+=(_,_)=>Ui.Chrome(this);
        PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape){e.Handled=true;Close();}};
        var root=new Grid();
        var wallpaper=new Border {IsHitTestVisible=false};
        wallpaper.SetResourceReference(Border.BackgroundProperty,"Wallpaper");
        root.Children.Add(wallpaper); // shared palette brush, never a second animated theme/decoder
        var sheet=new GlassCard{CornerRadius=new CornerRadius(22),Margin=new Thickness(10),
            Padding=new Thickness(12),Elevated=false};
        sheet.SetResourceReference(Border.BackgroundProperty,"FlyoutFill");
        root.Children.Add(sheet);
        var layout=new DockPanel();
        var caption=new DockPanel{Height=36,Margin=new Thickness(4,0,4,8),LastChildFill=true};
        var close=new Button{Content=null,Tag="x",Style=(Style)main.FindResource("WinClose"),ToolTip=L.T("بستن","Close")};
        AutomationProperties.SetName(close,L.T("بستن","Close"));
        WindowChrome.SetIsHitTestVisibleInChrome(close,true);
        close.Click+=(_,_)=>Close();
        DockPanel.SetDock(close,Dock.Right);caption.Children.Add(close);
        var badge=new IconBadge(modules?"tools-settings":"home","HueA",32,16,10){Margin=new Thickness(0,0,10,0)};
        DockPanel.SetDock(badge,Dock.Left);caption.Children.Add(badge);
        var captionText=Text(Title,"H2");captionText.VerticalAlignment=VerticalAlignment.Center;
        caption.Children.Add(captionText);
        DockPanel.SetDock(caption,Dock.Top);layout.Children.Add(caption);
        layout.Children.Add(new ScrollViewer{Content=_body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
        sheet.Child=layout;Content=root;
        _body.Children.Add(Text(Title,"H1"));
        _body.Children.Add(Text(modules?L.T("همهٔ این امکانات همراه برنامه نصب شده‌اند. انتخاب کن کدام بخش‌ها نمایش داده شوند؛ داده‌ها پاک نمی‌شوند. بعضی کارهای پس‌زمینه متوقف یا موقتاً متوقف می‌شوند، اما پایش مشترک و کارهای در حال اجرا ممکن است ادامه پیدا کنند. با فعال‌کردن دوباره، زمان‌بندی‌ها یا محدودیت‌های ذخیره‌شده ممکن است دوباره اجرا شوند.",
            "All modules below are bundled. Choose which ones appear; no data is deleted. Some background actions stop or pause, but shared monitoring and work already running may continue. Re-enabling may resume saved schedules or limits."):
            L.T("چه کاری می‌خواهی انجام بدهی؟ یک مسیر را باز کن و مستقیم به ابزار مورد نیاز برو. لازم نیست همه امکانات را استفاده کنی.",
            "What do you want to do? Open a goal and jump straight to its tools. You do not need every feature."),"Body"));
        if(_hub.Store.FreshInstall)
            _body.Children.Add(Button(L.T("شروع ساده؛ فقط امکانات ضروری","Simple start: essentials only"),ChooseEssentials));
        if(!modules)
        {
            var manage=Button(L.T("انتخاب و مدیریت امکانات","Choose and manage features"),()=>{Close();_main.OpenFeatureGuide(true);});
            _body.Children.Add(manage);
        }
        foreach(var context in FeatureCatalog.All.Where(c=>c.Key!="start"&&(!modules||c.Modules.Any(m=>m.Optional))))
            AddContext(context);
        if(!modules)
            _body.Children.Add(Button(L.T("تور آموزشی کوتاه","Take the guided tour"),()=>{Close();_main.StartTour();}));
    }
    private void ChooseEssentials()
    {
        var keep=FeatureCatalog.Optional.Where(m=>FeatureCatalog.EssentialOptional.Contains(m.Key)).Select(m=>L.T(m.Fa,m.En));
        var hide=FeatureCatalog.Optional.Where(m=>!FeatureCatalog.EssentialOptional.Contains(m.Key)).Select(m=>L.T(m.Fa,m.En));
        var message=L.T("فعال: ","Enabled: ")+string.Join(L.Comma,keep)+"\n\n"+L.T("پنهان: ","Hidden: ")+string.Join(L.Comma,hide)+"\n\n"+
            L.T("داده‌ای پاک نمی‌شود. کارهای در حال اجرا ممکن است ادامه پیدا کنند و زمان‌بندی‌ها یا محدودیت‌های ذخیره‌شده با فعال‌کردن دوباره ممکن است از سر گرفته شوند. این انتخاب اعمال شود؟",
                "No data is deleted. Running work may continue; re-enabling may resume saved schedules or limits. Apply this choice?");
        if(!ConfirmWindow.AskOwned(this,Title,message))return;
        foreach(var m in FeatureCatalog.Optional){var wanted=FeatureCatalog.EssentialOptional.Contains(m.Key);if(_hub.TabOff(m.Key)==wanted)_hub.SetTab(m.Key,wanted);}
        Close();_main.Navigate("home");
    }
    private static TextBlock Text(string text,string style="Body")
    {
        return new TextBlock{Text=text,Style=K.Style(style),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,3,0,4)};
    }
    private Button Button(string label,Action action)
    {
        var b=new Button{Content=label,Style=K.Style("Btn"),Margin=new Thickness(0,4,5,4),HorizontalAlignment=HorizontalAlignment.Left};
        b.Click+=(_,_)=>action();
        return b;
    }
    private void AddContext(FeatureContext context)
    {
        var rows=new StackPanel{Margin=new Thickness(8,4,8,8)};
        var header=new StackPanel();
        var title=Text("","H2");header.Children.Add(title);
        header.Children.Add(Text(L.T(context.GoalFa,context.GoalEn),"Label"));
        var disclosure=new DockPanel{LastChildFill=true};
        var arrow=Text("▾","H2");arrow.VerticalAlignment=VerticalAlignment.Center;
        DockPanel.SetDock(arrow,Dock.Right);disclosure.Children.Add(arrow);disclosure.Children.Add(header);
        var expand=new ToggleButton{Content=disclosure,Style=K.Style("ToggleBase"),IsChecked=false,
            HorizontalContentAlignment=HorizontalAlignment.Stretch,HorizontalAlignment=HorizontalAlignment.Stretch,
            Padding=new Thickness(12,8,12,8),Margin=new Thickness(0,0,0,2)};
        AutomationProperties.SetName(expand,L.T(context.Fa,context.En));
        rows.Visibility=Visibility.Collapsed;
        var section=new StackPanel();section.Children.Add(expand);section.Children.Add(rows);
        var card=new GlassCard{Padding=new Thickness(8),Margin=new Thickness(0,5,0,5),Child=section,Elevated=false};
        _body.Children.Add(card);
        void Count()
        {
            int total=context.Modules.Count(m=>m.Optional);
            int active=context.Modules.Count(m=>m.Optional&&!_hub.TabOff(m.Key));
            title.Text=L.T(context.Fa,context.En)+(total==0?"":L.T($" · {Fa.N(active)} از {Fa.N(total)} فعال",$" · {active}/{total} enabled"));
        }
        Count();
        // Construct module rows only when first expanded (no decorative assets or feature pages).
        bool built=false;
        expand.Unchecked+=(_,_)=>{rows.Visibility=Visibility.Collapsed;arrow.Text="▾";};
        expand.Checked+=(_,_) =>
        {
            rows.Visibility=Visibility.Visible;arrow.Text="▴";
            if(built)return;built=true;
            foreach(var feature in context.Modules.Where(m=>!_modules||m.Optional))
            {
                var row=new StackPanel{Margin=new Thickness(0,5,0,8)};
                row.Children.Add(Text(L.T(feature.Fa,feature.En),"H2"));
                row.Children.Add(Text(L.T(feature.DescriptionFa,feature.DescriptionEn),"Body"));
                // These are the existing lifecycle policies: hiding is not the same as
                // cancelling a running job, and restoring visibility can resume saved automation.
                if(feature.Stop is FeatureStop.Gated or FeatureStop.Traffic)
                    row.Children.Add(Text(feature.Stop==FeatureStop.Traffic
                        ? L.T("با فعال‌کردن این بخش، محدودیت‌های ذخیره‌شده ممکن است دوباره اعمال شوند.","Enabling may reapply saved limits.")
                        : L.T("پنهان‌کردن، کار در حال اجرا را لزوماً لغو نمی‌کند؛ فعال‌کردن ممکن است زمان‌بندی ذخیره‌شده را از سر بگیرد.","Hiding may not cancel running work; enabling may resume saved automation."),"Label"));
                else if(feature.Key=="system")
                    row.Children.Add(Text(L.T("پنهان‌کردن این بخش، فرمان‌ها و خاموشی‌های زمان‌بندی‌شده را لغو نمی‌کند.","Hiding this section does not cancel scheduled commands or shutdowns."),"Label"));
                var actions=new WrapPanel();
                var status=Text("","Label");
                Switch? toggle=null;
                var open=Button("",()=>Go(feature,feature.Route));
                void Update()
                {
                    bool enabled=!_hub.TabOff(feature.Key);
                    status.Text=feature.Optional?enabled?L.T("فعال · همراه برنامه","Enabled · bundled"):L.T("غیرفعال · همراه برنامه","Disabled · bundled"):L.T("همیشه در دسترس","Always available");
                    status.SetResourceReference(TextBlock.ForegroundProperty,enabled?"Accent":"Muted");
                    open.Content=enabled?L.T("باز کردن","Open"):L.T("فعال کردن و باز کردن","Enable and open");
                    if(toggle is not null)toggle.IsChecked=enabled;
                    Count();
                }
                if(feature.Optional)
                {
                    toggle=new Switch{Margin=new Thickness(0,5,9,5),ToolTip=L.T("فعال یا غیرفعال کردن بخش","Enable or disable this module")};
                    System.Windows.Automation.AutomationProperties.SetAutomationId(toggle,"module."+feature.Key);
                    toggle.Click+=(_,_)=>{_hub.SetTab(feature.Key,toggle.IsChecked==true);Update();};
                    actions.Children.Add(toggle);
                }
                actions.Children.Add(open);
                if(!_modules&&feature.Shortcuts is { } shortcuts)
                    foreach(var shortcut in shortcuts)actions.Children.Add(Button(L.T(shortcut.Fa,shortcut.En),()=>Go(feature,shortcut.Route)));
                if(rows.Children.Count>0)
                {
                    var line=new Border{Height=1,Margin=new Thickness(0,4,0,4)};
                    line.SetResourceReference(Border.BackgroundProperty,"Line");rows.Children.Add(line);
                }
                row.Children.Add(status);row.Children.Add(actions);rows.Children.Add(row);Update();
            }
        };
    }
    private void Go(FeatureModule feature,string route)
    {
        if(_hub.TabOff(feature.Key))
        {
            var message=feature.Stop is FeatureStop.Gated or FeatureStop.Traffic
                ? L.T("این بخش غیرفعال است. فعال‌کردن آن ممکن است زمان‌بندی‌ها یا محدودیت‌های ذخیره‌شده را دوباره اجرا کند. فعالش کنم؟",
                    "This module is disabled. Enabling it may resume saved schedules or limits. Enable it?")
                : L.T("این بخش غیرفعال است. فعالش کنم؟","This module is disabled. Enable it?");
            if(!ConfirmWindow.AskOwned(this,Title,message))return;
            _hub.SetTab(feature.Key,true);
        }
        Close();
        _main.Navigate(route);
    }
}
