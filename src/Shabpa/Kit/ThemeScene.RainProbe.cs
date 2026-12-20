#if SHABPA_TESTHOOKS
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Shabpa.Core;

namespace Shabpa.Kit;

public sealed partial class ThemeScene
{
    internal static async Task RainCheck(App app, MainWindow win, string folder, Action<FrameworkElement,string> save)
    {
        if (!Hub.I.Demo || !Hub.I.DryRun) return;
        Directory.CreateDirectory(folder);
        void Log(string msg) => File.AppendAllText(Path.Combine(folder,"checks.txt"),msg + "\n");
        void Check(string msg, bool ok) { Log((ok ? "PASS " : "FAIL ") + msg); if (!ok) throw new Exception(msg); }
        ThemeScene? Rain() => ((Grid)win.CaptureRoot).Children.OfType<ThemeScene>().SingleOrDefault(x => x.Kind == Scene.Rain);
        try
        {
            await Task.Delay(1500);
            win.HideTourOfferNow();
            var scene = Rain()!;
            Check($"theme={Hub.I.Settings.Theme} active={win.IsActive} lang={L.En} size={win.ActualWidth}x{win.ActualHeight} rich={Motion.RichEnabled}", scene?._rainLayer != null);
            var media = scene!._rain!;
            Check("muted player ready", media is { IsMuted:true, HasVideo:true, HasAudio:false, NaturalVideoWidth:1280, NaturalVideoHeight:720 });
            double Time() => media.Position.TotalMilliseconds;
            Log($"start={Time()}");
            byte[] Layer()
            {
                var bmp = new RenderTargetBitmap((int)scene.ActualWidth,(int)scene.ActualHeight,96,96,PixelFormats.Pbgra32);
                bmp.Render(scene._rainLayer);
                var pixels = new byte[bmp.PixelWidth*bmp.PixelHeight*4];
                bmp.CopyPixels(pixels, bmp.PixelWidth*4, 0);
                return pixels;
            }
            var before = Layer();
            save(win, Path.Combine(folder,"app.png"));
            await Task.Delay(600);
            var after = Layer();
            int different=0;
            for(int i=1;i<before.Length;i+=4) if (Math.Abs(before[i]-after[i])>3) different++;
            Check($"rain pixels changed={different} at={Time()}",different>150);
            win.Width = 1080; win.Height = 720;
            await Task.Delay(650);
            Check($"resize {scene._rainLayer!.ActualWidth}x{scene._rainLayer.ActualHeight}", scene._rain==media &&
                Math.Abs(scene.ActualWidth-scene._rainLayer.ActualWidth)<1 && scene._rainLayer.Children.Cast<Image>().All(x=>x.Stretch==Stretch.UniformToFill));
            double prev=Time();
            bool loop=false;
            for(int i=0;i<115;i++)
            {
                await Task.Delay(100);
                var current=Time();
                if (current < prev-6000) { loop=true; Log($"loop {prev} to {current}"); break; }
                prev=current;
            }
            Check("loop",loop);
            await Task.Delay(750);
            async Task Pause(string label)
            {
                await Task.Delay(350);
                var start=Time();
                await Task.Delay(1050);
                Check($"{label} {start}..{Time()} playing={scene._playing} clockPaused={media.Clock?.IsPaused}", !scene._playing && Math.Abs(Time()-start)<45);
            }
            // Isolate scripted game transitions from the one-second real sensor stream.
            Hub.I.Tick -= scene.RainGameChanged;
            scene.RainGameChanged(new SensorSnapshot { GameRunning=true });
            await Pause("game simulation");
            scene.RainGameChanged(new SensorSnapshot());
            Hub.I.Tick += scene.RainGameChanged;
            await Task.Delay(600);
            Check($"resume after simulated game at {Time()}", scene._playing);
            win.Close();
            await Pause("tray");
            var stopped=Time();
            Tray.OpenFromIcon(app.ShowWindow,probe:true);
            await Task.Delay(950);
            Check($"resume after tray {stopped}..{Time()} active={win.IsActive}",win.IsActive && media==scene._rain && (Time() - stopped + media.NaturalDuration.TimeSpan.TotalMilliseconds) % media.NaturalDuration.TimeSpan.TotalMilliseconds is > 300 and < 1500);
            Hub.I.Settings.Animations=false;
            win.RefreshThemeMotion();
            await Task.Delay(500);
            Check("reduced motion poster",scene._rain==null && scene._rainLayer?.Children.Count==1);
            Hub.I.Settings.Animations=true;
            win.RefreshThemeMotion();
            await Task.Delay(900);
            Check("restart",scene._rain?.HasVideo==true);
            win.SwitchTheme("dunes");
            await Task.Delay(500);
            Check("other scene released rain",Rain()==null && scene._rain==null && win.SceneKind==Scene.Dunes);
            win.SwitchTheme("rainglass");
            await Task.Delay(1000);
            Check("return to rain", Rain()?._rain?.HasVideo==true);
            var restored = Rain()!;
            await restored.VerifyRainMotion();
            restored._rain!.Pause();
            bool rejected = false;
            try { await restored.VerifyRainMotion(); }
            catch (InvalidOperationException ex) when (ex.Message.StartsWith("Rain advances:")) { rejected = true; }
            Check("frozen video rejected while UI alive", rejected);
            restored.RainTransport(true);
            win.RecoverSwapChain((1280, 720));
            await Task.Delay(1100);
            Check("hardware retried once", !Motion.SoftwareRendering && !restored._rainFallback);
            win.RecoverSwapChain((1280, 720));
            await Task.Delay(1100);
            Check("software retained", Motion.SoftwareRendering && win.AutomaticRainRecovery);
            await restored.VerifyRainMotion();
            win.Hide();
            await Task.Delay(500);
            Check("hidden rain paused", !restored._playing);
            app.ShowWindow();
            await Task.Delay(800);
            await restored.VerifyRainMotion();
            Check("no retry loop", win.AutomaticRainRecovery && Motion.SoftwareRendering);
            restored.RainPoster("probe");
            restored.Refresh();
            Check("poster persists", restored._rain == null && !restored._playing);
            app.Shutdown(0);
        }
        catch(Exception ex) { Log(ex.ToString()); app.Shutdown(1); }
    }
}
#endif
