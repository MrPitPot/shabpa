namespace Shabpa.Core;

internal sealed class BoofiChat
{
    private int turn;
    internal (string Text,string? Page) Reply(string input,bool en)
    {
        string T(string fa,string english)=> en?english:fa;
        string Pick(string a,string b)=> (++turn%2==1)?a:b;
        var key=string.Join(" ",input.Trim().TrimEnd('!','؟','?','.','،').ToLowerInvariant()
            .Replace('ي','ی').Replace('ك','ک').Replace('‌',' ').Split(' ',StringSplitOptions.RemoveEmptyEntries));
        return key switch
        {
            "زمان بندی" or "زمانبندی" or "دانلود زمان بندی شده" or "صفحه زمان بندی" or "schedule" or "scheduled downloads" or "open schedule"
                => (T("صفحهٔ زمان‌بندی رو باز می‌کنم.","Opening the schedule."),"download"),
            "گزارش بازی" or "گزارش بازی ها" or "زمان بازی" or "بازی ها" or "game report" or "games" or "playtime"
                => (T("بیا زمان بازی‌هات رو ببینیم.","Let’s look at your playtime."),"playtime"),
            "سلام" or "سلام بوفی" or "درود" or "hi" or "hello" or "hey" or "hey boofi"
                => (Pick(T("سلام! روی لبهٔ پنجره جات گذاشتم.","Hi! I saved you a spot on the windowsill."),T("درود هم‌پرواز! امروز چطوری؟","Hey, wingmate! How’s your day going?")),null),
            "چطوری" or "خوبی" or "حالت چطوره" or "how are you" or "how's it going"
                => (Pick(T("خوبم، تازه پرهام رو مرتب کردم!","Pretty good! Just finished preening."),T("سرحالم! آمادهٔ یه پرواز کوتاه.","Feeling great. Ready for a short flight!")),null),
            "جوک" or "یه جوک بگو" or "شوخی" or "joke" or "tell me a joke"
                => (Pick(T("چرا جغد ساعت نمی‌خره؟ چون خودش شب‌زنده‌داره!","What’s an owl’s favorite subject? Owlgebra."),T("خواستم موس بگیرم، دیدم سیم داره!","I caught a mouse. It had a scroll wheel!")),null),
            "خسته ام" or "خستم" or "خسته‌ام" or "tired" or "i'm tired" => (T("یه جرعه آب و چند لحظه نگاه به دوردست چطوره؟","How about a sip of water and a moment away from the screen?"),null),
            "ممنون" or "مرسی" or "thanks" or "thank you" => (T("خواهش می‌کنم! همین دور و برم.","Anytime! I’ll be nearby."),null),
            "شب بخیر" or "خداحافظ" or "bye" or "good night" => (T("شب خوش! نگهبانی با من.","Sleep well! I’ve got the night shift."),null),
            "راهنما" or "کمک" or "help" or "چی بلدی" => (T("بگو «سلام»، «چطوری» یا «یه جوک بگو». با «گزارش بازی» و «زمان‌بندی» فقط صفحه رو باز می‌کنم.","Try hello, how are you, or joke. Game report and schedule only open pages."),null),
            _ => (T("متوجه نشدم. کاری انجام ندادم. «راهنما» یا «جوک» رو امتحان کن.","I didn’t understand, so I took no action. Try help or joke."),null)
        };
    }
}
