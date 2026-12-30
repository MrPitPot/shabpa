using System;
using System.Windows;
using System.Windows.Controls;
using Shabpa.Core;
using Shabpa.Kit;

namespace Shabpa.Pages;

// A neutral off-by-default choice, not a popup or a condition for using the app.
internal sealed class InstallMetricsCard : UserControl
{
    private readonly InstallMetrics _metrics;
    private readonly Switch _allow = new();
    private readonly TextBlock _status = new() { TextWrapping=TextWrapping.Wrap, FontSize=12, Margin=new Thickness(0,8,0,0) };
    private bool _saveFailed;

    public InstallMetricsCard(InstallMetrics metrics)
    {
        _metrics=metrics;
        var (card,body)=Ui2.Card(L.T("آمار اختیاری نصب","Optional installation statistics"),
            L.T("کمک کن بفهمیم چند نصب فعال از شب‌پا وجود داره. پیش‌فرض خاموشه و رد کردنش هیچ امکاناتی رو محدود نمی‌کنه.",
                "Help estimate active Shabpa installations. Off by default; declining does not limit any feature."));
        body.Children.Add(new TextBlock
        {
            Text=L.T("فقط یک شناسهٔ تصادفی مخصوص همین نصب، نسخهٔ برنامه و روز آخر فعالیت در پایگاه آمار ثبت می‌شه؛ حداکثر روزی یک گزارش. نام، حساب تلگرام، مشخصات سخت‌افزار، تاریخچه یا آی‌پی در پایگاه آمار ذخیره نمی‌شن. فقط مدیر پروژه تعداد تجمعی رو می‌بینه. شناسه و رضایت وارد پشتیبان نمی‌شن. شمارش، فقط نصب‌های مشارکت‌کننده رو شامل می‌شه؛ نه تمام کاربران.",
               "Only a random token for this installation, app version and last active day are recorded in the metrics database, at most once per day. No name, Telegram account, hardware details, history or IP address is stored in that database. The owner sees aggregate counts only. Consent and token are not included in backups. Counts cover participating installations, not every user."),
            TextWrapping=TextWrapping.Wrap, FontSize=12, Margin=new Thickness(0,10,0,0)
        });
        body.Children.Add(K.SettingRow(L.T("مشارکت در آمار نصب","Participate in installation statistics"),_allow));
        body.Children.Add(new TextBlock
        {
            Text=L.T("هر وقت خاموش کنی، گزارش متوقف می‌شه و رکورد فعالیتت حذف می‌شه (اگر آفلاین باشی بعد از اتصال). فقط اثر رمزنگاری‌شدهٔ غیرقابل‌شمارشِ شناسه تا ۳۰ روز برای جلوگیری از گزارش دیررس باقی می‌مونه؛ گزارش‌های غیرفعال بعد از ۹۰ روز حذف می‌شن.",
                "Turn it off anytime to stop reports and delete your activity record (when reconnected if offline). A non-counted token digest remains for up to 30 days to prevent delayed reports; inactive reports expire after 90 days."),
            TextWrapping=TextWrapping.Wrap, FontSize=11.5, Margin=new Thickness(0,8,0,0)
        });
        body.Children.Add(_status);
        _allow.Click += (_,_) =>
        {
            _saveFailed=!_metrics.SetConsent(_allow.IsChecked==true);
            Refresh();
            _ = _metrics.RunDueAsync();
        };
        Loaded += (_,_)=>{_metrics.Changed+=Changed;Refresh();};
        Unloaded += (_,_)=>_metrics.Changed-=Changed;
        Content=card; Refresh();
    }

    private void Changed()
    {
        if(!Dispatcher.CheckAccess()){Dispatcher.BeginInvoke(Changed);return;}
        if(IsLoaded)Refresh();
    }

    private void Refresh()
    {
        _allow.IsChecked=_metrics.Enabled;
        _allow.IsEnabled=_metrics.Allowed && _metrics.Status!=InstallMetricsStatus.DeletionPending;
        _status.Text=_saveFailed
            ? L.T("ذخیرهٔ انتخاب ناموفق بود. فضای دیسک و دسترسی نوشتن رو بررسی کن؛ گزارش جدیدی از این نشست ارسال نمی‌شه.",
                "The choice could not be saved. Check disk space and write access; no new report is sent from this session.")
            : _metrics.Status switch
            {
                InstallMetricsStatus.DisabledInTest=>L.T("در اجرای آزمایشی هیچ آماری ارسال نمی‌شه.","No statistics are sent in test mode."),
                InstallMetricsStatus.Off=>L.T("خاموش؛ اطلاعاتی برای آمار ارسال نمی‌شه.","Off; no metrics are sent."),
                InstallMetricsStatus.Reported=>L.T("مشارکت روشن است؛ گزارش روزانه اختیاری.","Participation on; optional daily report."),
                InstallMetricsStatus.WaitingForReport=>L.T("مشارکت روشن است؛ در انتظار تأیید سرور.","Participation on; awaiting server acknowledgement."),
                _=>L.T("خاموش؛ درخواست حذف در انتظار تأیید سرور است. بعد از حذف می‌تونی دوباره فعالش کنی.",
                    "Off; deletion is awaiting server acknowledgement. You can re-enable after deletion.")
            };
    }
}
