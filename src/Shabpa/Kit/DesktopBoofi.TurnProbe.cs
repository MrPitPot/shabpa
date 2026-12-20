#if SHABPA_TESTHOOKS
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Shabpa.Core;
using Path = System.IO.Path;

namespace Shabpa.Kit;

internal sealed partial class DesktopBoofi
{
    // Only the pet window's own vector tree. No desktop, bubble or other window.
    private async Task VerifyTurn(string output, Action<string> log)
    {
        void Test(bool ok,string name) => log((ok ? "PASS " : "FAIL ")+name);
        var origin = _pos;
        foreach (var side in new[] {-1,1})
        {
            _turnSide = side;
            var direction = side<0 ? "near" : "far";
            var records = new List<(long Time,double Yaw,BitmapSource Frame)>();
            var watch = Stopwatch.StartNew();
            var timer = new DispatcherTimer(DispatcherPriority.Render){Interval=TimeSpan.FromMilliseconds(15)};
            timer.Tick += (_,_) =>
            {
                var shot = new RenderTargetBitmap(432,416,384,384,PixelFormats.Pbgra32);
                shot.Render(this);
                shot.Freeze();
                records.Add((watch.ElapsedMilliseconds,_owl.Yaw,shot));
            };
            timer.Start();
            await Task.Delay(390);
            var begin=watch.ElapsedMilliseconds;
            for (int i=0;i<3;i++) _anger.Threw(DateTime.Now);
            Stand();
            await Task.Delay(820);
            Test(_pose==DeskPose.Sulking && _owl.Yaw==side && !_owl.Turning,"back "+direction);
            _anger.Forgave(DateTime.Now.AddMinutes(1)); // skip only the idle wait
            var reverse=watch.ElapsedMilliseconds;
            Stand();
            await Task.Delay(800);
            timer.Stop();
            Test(_pose==DeskPose.Standing && _pos==origin && !_owl.Turning && _owl.Yaw==0,"return "+direction);
            var delta = records.Zip(records.Skip(1),(a,b)=>Math.Abs(a.Yaw-b.Yaw)).Max();
            Test(delta < .28 && records.Count(x=>Math.Abs(x.Yaw) is >.22 and <.78)>=4,$"continuous {direction} delta={delta}");
            var frames = records.Select((r,i)=>$"{i} {r.Time} {r.Yaw:F6}").ToList();
            File.WriteAllLines(Path.Combine(output,direction+".txt"),frames);
            int k=0;
            foreach(var r in records)
            {
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(r.Frame));
                using var file = File.Create(Path.Combine(output,$"{direction}{k++:000}.png"));
                encoder.Save(file);
            }
            log($"{direction} frames={records.Count} out={begin} back={reverse} intermediate={records.Count(x=>Math.Abs(x.Yaw) is >0 and <1)}");
        }
        _owl.TurnAway(true,-1);
        await Task.Delay(130);
        var yaw0 = _owl.Yaw;
        _testHand = _pos;
        Press(_pos);
        _testHand = new Pt(_pos.X+26,_pos.Y-10);
        Drag(_testHand.Value);
        Test(_pose==DeskPose.Held && Math.Abs(yaw0) is > .01 and < .99 && Math.Abs(_owl.Yaw-yaw0)<.1,
            $"grab during turn {yaw0} -> {_owl.Yaw}");
        await Task.Delay(350);
        Release();
        _testHand=null;
        Test(!_owl.Turning && _owl.Yaw==0,"grab returns to front");
        _owl.TurnAway(true,1);
        await Task.Delay(130);
        _owl.PauseTurn(true);
        await Task.Delay(60);
        var paused=_owl.Yaw;
        await Task.Delay(170);
        Test(Math.Abs(paused-_owl.Yaw)<.01 && paused is >0 and <1,"menu pause");
        _owl.PauseTurn(false);
        await Task.Delay(350);
        Test(_owl.Yaw==1 && !_owl.Turning,"resume");
        _owl.TurnAway(false);
        await Task.Delay(100);
        _life.Stop();
        Hide();
        await Task.Delay(200);
        Test(!_owl.Turning && _owl.Yaw==0 && !IsVisible,"hide mid-turn");
        Show();
        await Task.Delay(150);
        var prior=Motion.TestOverride;
        Motion.TestOverride=false;
        _owl.TurnAway(true,1);
        Test(!_owl.Turning && _owl.Yaw==1,"reduced motion back");
        _owl.TurnAway(false);
        Test(!_owl.Turning && _owl.Yaw==0,"reduced motion front");
        Motion.TestOverride=prior;
    }
}
#endif
