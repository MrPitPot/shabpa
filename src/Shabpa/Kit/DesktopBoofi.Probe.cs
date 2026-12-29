#if SHABPA_TESTHOOKS
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Shabpa.Core;
using Path = System.IO.Path;

namespace Shabpa.Kit;

// Private QA only. No desktop or third-party window is captured. Record the actual WPF
// surfaces at their current positions on a neutral backdrop. Pointer samples are scripted.
internal sealed partial class DesktopBoofi
{
    private Pt? _testHand;

    private static BitmapSource Snapshot(Window window)
    {
        var dpi = VisualTreeHelper.GetDpi(window);
        var bmp = new RenderTargetBitmap((int)Math.Round(window.ActualWidth*dpi.DpiScaleX),
            (int)Math.Round(window.ActualHeight*dpi.DpiScaleY),dpi.PixelsPerInchX,dpi.PixelsPerInchY,PixelFormats.Pbgra32);
        bmp.Render(window);
        return bmp;
    }
    internal static async Task Probe(App app, MainWindow main, string output, Action<string> open)
    {
        Directory.CreateDirectory(output);
        void Report(string line) => File.AppendAllText(Path.Combine(output,"checks.txt"),line + "\n");
        void Check(string step, bool ok) => Report((ok ? "PASS " : "FAIL ") + step);
        var pet = new DesktopBoofi(open, () => { });
        var stolen = 0;
        pet.Activated += (_,_) => stolen++;
        try
        {
            await Task.Delay(1300);
            main.HideTourOfferNow();
            // The test surface must remain exposed for pixel measurements, even
            // when another program owns the input queue. Production never sets this.
            main.Topmost = true;
            if (output.Contains("contact"))
            {
                await pet.VerifyGeometry(main, output, Report);
                pet.Close();
                app.Shutdown(0);
                return;
            }
            var before = Native.GetForegroundWindow();
            pet.Start();
            pet._next = long.MaxValue;
            await Task.Delay(900);
            Check("no activation on show", pet.IsVisible && before == Native.GetForegroundWindow() && stolen == 0);
            var area = pet.Work;
            Report($"work={area.W}x{area.H} scale={pet._monitor.Scale}");
            var origin = new Pt(area.X + area.W * .32, area.Bottom - pet.H);
            pet.SetPos(origin);
            if (output.Contains("turn"))
            {
                var original = BoofiOutfit.Current;
                var custom = new Dictionary<string,string> { ["lantern"]="ln-blue", ["hat"]="hat-royal",
                    ["glasses"]="gl-round", ["watch"]="wt-classic", ["neck"]="nk-scarf", ["fur"]="fu-emerald" };
                BoofiOutfit.Set(custom);
                await Task.Delay(150);
                Check("live outfit",pet._owl.DesktopOutfit(true));
                BoofiOutfit.Set(new Dictionary<string,string> { ["lantern"]="unknown", ["hat"]="ln-blue" });
                await Task.Delay(120);
                Check("old invalid parts use defaults",pet._owl.DesktopOutfit(false));
                BoofiOutfit.Set(output.Contains("custom") ? custom : new Dictionary<string,string>());
                pet.Close();
                pet = new DesktopBoofi(open, () => { });
                pet.Activated += (_,_) => stolen++;
                pet.Start(); pet._next = long.MaxValue;
                await Task.Delay(450);
                pet.SetPos(origin);
                Check("recreated desktop matches",pet._owl.DesktopOutfit(output.Contains("custom")));
                await pet.VerifyTurn(output,Report);
                BoofiOutfit.Set(original);
                Check("no activation during turn",stolen==0);
                pet.Close();
                app.Shutdown(0);
                return;
            }
            if (output.Contains("pose"))
            {
                async Task Face(string label, bool back)
                {
                    await Task.Delay(420);
                    var snap = Snapshot(pet);
                    var pixels = new byte[snap.PixelWidth * snap.PixelHeight * 4];
                    snap.CopyPixels(pixels, snap.PixelWidth * 4, 0);
                    var gold = 0;
                    for (int p=0; p < pixels.Length/2; p+=4)
                        if (pixels[p+3]>190 && pixels[p+2]>225 && pixels[p+1]>175 && pixels[p]<180) gold++;
                    var png = new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(snap));
                    using (var file = File.Create(Path.Combine(output,label+".png"))) png.Save(file);
                    Check($"{label} frontGold={gold} pose={pet._pose} activated={stolen}", (back ? gold==0 : gold>5) &&
                        !pet.IsActive && stolen==0 && (pet._pose==DeskPose.Sulking)==back);
                }
                await Face("front",false);
                foreach(var sign in new[] {-1,1})
                {
                    for(int t=0;t<3;t++)
                    {
                        var place = new Pt(area.X+area.W*.5,area.Bottom-pet.H);
                        pet.SetPos(place);
                        pet._testHand = place;
                        pet.Press(place);
                        for(int i=1;i<=5;i++)
                        {
                            await Task.Delay(25);
                            pet._testHand = new Pt(place.X + sign*40*i,place.Y);
                            pet.Drag(pet._testHand.Value);
                        }
                        pet.Release();
                        pet._testHand=null;
                        Check($"throw sign={sign} vx={pet._body.VX:F0}",pet._body.VX*sign>0);
                        for(int i=0;i<120 && pet._framesActive;i++) await Task.Delay(30);
                    }
                    await Face("back"+sign,true);
                    await Task.Delay(12400);
                    await Face("return"+sign,false);
                }
                pet.Close();
                app.Shutdown(0);
                return;
            }
            await pet.Measure("idle", 3500, Report);
            pet.Fly(new Pt(area.X + area.W * .74,origin.Y),IntPtr.Zero);
            await pet.Measure("flight", 1750, Report);
            await Task.Delay(1800);
            Check("land and stop", !pet._framesActive && pet._pose == DeskPose.Standing);
            var full = new Window { WindowStyle = WindowStyle.None, ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.Manual, Background = new SolidColorBrush(Color.FromRgb(26,30,58)),
                Content = new TextBlock { Text = "Shabpa   /   Fullscreen test", FontSize = 26, Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            var screen = pet._monitor.Bounds;
            var scale = pet._monitor.Scale;
            full.Left = screen.X / scale; full.Top = screen.Y / scale;
            full.Width = screen.W / scale; full.Height = screen.H / scale;
            full.Topmost = true;
            full.ShowActivated = false;
            full.Show();
            await Task.Delay(950);
            Report("passive " + ProbeFocus(new WindowInteropHelper(full).Handle));
            Check("visible fullscreen without activation", !pet.IsVisible && !pet._framesActive);
            full.Activate();
            await Task.Delay(1000);
            Report(ProbeFocus(new WindowInteropHelper(full).Handle));
            Check("fullscreen hidden", !pet.IsVisible && !pet._framesActive && pet._bubble?.IsVisible != true);
            await pet.Measure("fullscreen",3000,Report);
            full.Close();
            main.Activate();
            await Task.Delay(850);
            Check("return from fullscreen", pet.IsVisible && !pet.IsActive && pet._pose == DeskPose.Standing);
            main.WindowState = WindowState.Normal;
            main.Width = 1000;
            main.Height = 630;
            main.Left = 410;
            main.Top = 220;
            main.Activate();
            await Task.Delay(500);
            var target = new WindowInteropHelper(main).Handle;
            Report(ProbeFocus(target));
            var seat = pet.Seat(target);
            Report($"seatAvailable={seat != null} active={main.IsActive}");
            await pet.Movie(output,main,target,Report);
            main.Topmost = false;
            Check("no passive activation", stolen == 0);
            pet._testHand = pet._pos;
            pet.Press(pet._pos);
            pet.Release();
            await Task.Delay(350);
            Check("short click opens shared assistant", pet._chat?.IsVisible == true && pet._chatPanel != null);
            Check("chat is activatable, owl remains passive", pet._chat?.IsActive == true && !pet.IsActive && stolen == 0);
            Check("chat has keyboard focus", pet._chatPanel?.IsKeyboardFocusWithin == true);
            pet._chatPanel?.Submit("hello");
            pet._chatPanel?.Submit("سلام");
            pet._chat?.Close();
            pet._testHand = pet._pos;
            pet.Press(pet._pos);
            pet._testHand = new Pt(pet._pos.X - 30, pet._pos.Y-20);
            await Task.Delay(410);
            pet.Release();
            Check("gentle placement",pet._pose == DeskPose.Standing && !pet._framesActive);
            pet._testHand = null;
            pet.Fly(new Pt(pet._pos.X - 85,pet._pos.Y),IntPtr.Zero,true);
            await Task.Delay(1300);
            Check("hop lands", pet._pose == DeskPose.Standing && !pet._framesActive);
            for (int repeat = 0; repeat < 3 && pet._pose != DeskPose.Sulking; repeat++)
            {
                var place = new Pt(area.X + 550,area.Bottom-pet.H);
                pet.SetPos(place);
                pet._testHand = place;
                pet.Press(place);
                for (int i=1;i<=5;i++)
                {
                    pet._testHand = new Pt(place.X + 30*i,place.Y);
                    await Task.Delay(25);
                }
                pet.Release();
                pet._testHand = null;
                await Task.Delay(1050);
            }
            Check("repeat impacts sulk",pet._pose == DeskPose.Sulking);
            pet._testHand = pet._pos;
            pet.Press(pet._pos);
            pet.Release();
            pet._testHand = null;
            await Task.Delay(250);
            Check("sulking click never opens chat", pet._chat == null && pet._bubble?.IsVisible == true);
            await Task.Delay(12400);
            Check("forgiven",pet._pose == DeskPose.Standing);
            foreach (var en in new[]{true,false})
            {
                L.En = en;
                pet.Say(L.T("سلام!", "Hello!"));
                Check("bubble " + (en ? "en" : "fa"),pet._text.FlowDirection == (en ? FlowDirection.LeftToRight : FlowDirection.RightToLeft)
                    && (GetWindowLong(new WindowInteropHelper(pet._bubble!).Handle,-20) & 0x20) != 0);
                pet.Hush();
            }
            foreach (var key in new[]{0,2,1})
            {
                var menu = pet.Menu();
                ((MenuItem)menu.Items[key]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                await Task.Delay(900);
                Report($"shortcut {key} {main.CurrentPage}");
            }
            Report($"activation count={stolen}");
            pet.Close();
            Check("disabled",!pet._life.IsEnabled && !pet._framesActive && !pet.IsVisible);
            app.Shutdown(0);
        }
        catch (Exception ex) { Report(ex.ToString()); app.Shutdown(1); }
    }

    private static Dictionary<string,CounterSample> Gpu()
    {
        var result = new Dictionary<string,CounterSample>();
        try
        {
            var data = new PerformanceCounterCategory("GPU Engine").ReadCategory();
            foreach (InstanceData item in data["Utilization Percentage"].Values)
                if (item.InstanceName.StartsWith($"pid_{Environment.ProcessId}_")) result[item.InstanceName] = item.Sample;
        }
        catch { }
        return result;
    }

    private async Task Measure(string name,int time,Action<string> log)
    {
        using var p = Process.GetCurrentProcess();
        var gpu = await Task.Run(Gpu);
        var watch = Stopwatch.StartNew();
        var cpu = p.TotalProcessorTime;
        var motionFrames = _renderedMotionFrames;
        await Task.Delay(time);
        var ms = watch.Elapsed.TotalMilliseconds;
        var motionUpdates = _renderedMotionFrames - motionFrames;
        double value = 100 * (p.TotalProcessorTime-cpu).TotalMilliseconds / (ms * Environment.ProcessorCount);
        var after = await Task.Run(Gpu);
        var amounts = after.Keys.Intersect(gpu.Keys).Select(k => CounterSampleCalculator.ComputeCounterValue(gpu[k],after[k])).ToArray();
        log(FormattableString.Invariant($"{name} cpu={value:F3}% gpuMax={(amounts.Length > 0 ? amounts.Max() : double.NaN):F3}% ms={ms:F0} cores={Environment.ProcessorCount} motionUpdates={motionUpdates} motionUpdatesPerSec={1000 * motionUpdates / ms:F1}"));
    }

    private async Task Movie(string output, MainWindow main,IntPtr target,Action<string> log)
    {
        int count = 0;
        var seen = new HashSet<DeskPose>();
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(50) };
        string step = "پرواز و فرود";
        var area = Work;
        var scene = new DrawingVisual();
        var font = new Typeface((FontFamily)FindResource("Ui"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        var watch = Stopwatch.StartNew();
        var snapshot = Snapshot(main);
        void Capture()
        {
            seen.Add(_pose);
            using (var dc = scene.RenderOpen())
            {
                dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(27,30,61),Color.FromRgb(15,54,76),38),null,new Rect(0,0,1280,720));
                void Text(string s,double x,double y,int size,Brush ink)
                {
                    var t = new FormattedText(s,System.Globalization.CultureInfo.GetCultureInfo("fa-IR"),FlowDirection.RightToLeft,font,size,ink,1);
                    dc.DrawText(t,new Point(x,y));
                }
                Text("شب‌پا     /     بوفی روی دسکتاپ",1230,20,23,Brushes.White);
                Text("ضبط رابط واقعی   •   حرکت موس و زمان‌بندی آزمایشی",1230,60,17,Brushes.LightSteelBlue);
                Text(step,340,26,22,Brushes.Aquamarine);
                double sx = Math.Min(1240.0/area.W,590.0/area.H), sy = sx;
                double x0 = 640 - area.W * sx / 2, y0 = 403 - area.H * sy / 2;
                Rect Where(PxBox b) => new(x0+(b.X-area.X)*sx,y0+(b.Y-area.Y)*sy,b.W*sx,b.H*sy);
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(14,19,43)),null,new Rect(20,108,1240,590),16,16);
                if (OverlayWin.Rect(target,out var m) && main.IsVisible)
                {
                    var rect = Where(m);
                    dc.DrawImage(snapshot,rect);
                }
                if (OverlayWin.Rect(_handle,out var box) && IsVisible)
                {
                    dc.DrawImage(Snapshot(this),Where(box));
                }
                if (_bubble?.IsVisible == true && OverlayWin.Rect(new WindowInteropHelper(_bubble).Handle,out var bubble))
                {
                    dc.DrawImage(Snapshot(_bubble),Where(bubble));
                }
                if (_testHand is { } hand)
                    dc.DrawEllipse(Brushes.Transparent,new Pen(Brushes.Gold,3),new Point(x0+(hand.X-area.X)*sx,y0+(hand.Y-area.Y)*sy),10,10);
                if (_menu is { IsOpen: true, ActualWidth: > 0 } menu)
                    dc.DrawRectangle(new VisualBrush(menu),null,new Rect(50,150,menu.ActualWidth*1.35,menu.ActualHeight*1.35));
            }
            var bmp = new RenderTargetBitmap(1280,720,96,96,PixelFormats.Pbgra32);
            bmp.Render(scene);
            var encoder = new JpegBitmapEncoder { QualityLevel = 92 };
            encoder.Frames.Add(BitmapFrame.Create(bmp));
            using var file = File.Create(Path.Combine(output,$"desk{count++:0000}.jpg"));
            encoder.Save(file);
        }
        timer.Tick += (_,_) => Capture();
        timer.Start();
        try
        {
            _next = long.MaxValue;
            if (Seat(target) is { } seat) Fly(seat,target);
            else Fly(new Pt(area.X + .24*area.W, area.Bottom-H),IntPtr.Zero);
            await Task.Delay(3300);
            log("perch " + _pose);
            if (_perch != IntPtr.Zero)
            {
                main.Left += 30;
                await Task.Delay(600);
                log("follow=" + (Seat(target) == _pos));
            }
            step = "گرفتن و پرت کردن";
            var start = new Pt(_pos.X+W/2,_pos.Y+H/2);
            _testHand = start;
            Press(start);
            for (int i=1;i<=16;i++)
            {
                _testHand = new Pt(start.X - i*9, start.Y + i*7);
                await Task.Delay(48);
            }
            for (int i=1;i<=6;i++)
            {
                _testHand = new Pt(start.X - 144 - i*50, start.Y + 112 + i*16);
                await Task.Delay(25);
            }
            Release();
            _testHand = null;
            log("release " + _pose);
            await Task.Delay(3600);
            log("rest " + _pose);
            step = "میان‌بر دانلود زمان‌بندی‌شده";
            OpenMenu();
            var opening = _pos;
            await Task.Delay(1500);
            log("menu paused=" + (_pos == opening));
            if (_menu != null)
            {
                var item = (MenuItem)_menu.Items[1];
                _menu.IsOpen = false;
                item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                await Task.Delay(800);
                snapshot = Snapshot(main);
            }
            await Task.Delay(1650);
            log($"movie {count} in {watch.Elapsed.TotalSeconds:F2}s page={main.CurrentPage} poses={string.Join(",",seen)}");
        }
        finally { timer.Stop(); }
    }
}
#endif
