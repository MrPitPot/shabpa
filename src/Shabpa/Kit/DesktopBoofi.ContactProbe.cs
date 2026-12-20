#if SHABPA_TESTHOOKS
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Shabpa.Core;
using Path = System.IO.Path;

namespace Shabpa.Kit;

internal sealed partial class DesktopBoofi
{
    private static string ProbeFocus(IntPtr target)
    {
        var front = Native.GetForegroundWindow();
        bool found = Geometry(front,out var fg);
        OverlayWin.Rect(target,out var main);
        var hit = WindowFromPoint(new Pixel { X=main.X+main.W/2, Y=main.Y+8 });
        var center = GetAncestor(WindowFromPoint(new Pixel { X=main.X+main.W/2, Y=main.Y+main.H/2 }),2);
        return $"center={center==target} foreground={(front==target?"target":front==IntPtr.Zero?"null":"other")} valid={found} size={fg.W}x{fg.H} edge={(hit==target?"target":hit==IntPtr.Zero?"null":"other")}";
    }

    private async Task VerifyGeometry(MainWindow main,string output,Action<string> log)
    {
        main.WindowState = WindowState.Normal;
        main.Width = 1000;
        main.Height = 630;
        main.Left = 410;
        main.Top = 220;
        main.Activate();
        main.Navigate("download");
        await Task.Delay(1300);
        var root = (Grid)main.CaptureRoot;
        var marker = new Grid { FlowDirection = FlowDirection.LeftToRight, Height = 42, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0,40,0,0), Background = new SolidColorBrush(Color.FromRgb(22,35,62)) };
        Panel.SetZIndex(marker,9000);
        marker.Children.Add(new TextBlock { Text = "L  ◀   LEFT    123", FontSize = 21, Foreground = Brushes.Cyan, Margin = new Thickness(18,3,0,0),HorizontalAlignment=HorizontalAlignment.Left });
        marker.Children.Add(new TextBlock { Text = "RIGHT    789   ▶  R", FontSize = 21, Foreground = Brushes.Magenta, Margin = new Thickness(0,3,18,0), HorizontalAlignment=HorizontalAlignment.Right });
        root.Children.Add(marker);
        await Task.Delay(500);
        var target = new WindowInteropHelper(main).Handle;
        var dpi = VisualTreeHelper.GetDpi(root);
        var bmp = new RenderTargetBitmap((int)Math.Round(root.ActualWidth*dpi.DpiScaleX),(int)Math.Round(root.ActualHeight*dpi.DpiScaleY),
            dpi.PixelsPerInchX,dpi.PixelsPerInchY,PixelFormats.Pbgra32);
        bmp.Render(root);
        var correct = Snapshot(main);
        string Direction(BitmapSource src)
        {
            var pixels = new byte[src.PixelWidth*src.PixelHeight*4];
            src.CopyPixels(pixels,src.PixelWidth*4,0);
            long left = 0, right = 0, L = 0, R = 0;
            for (int i=0;i<pixels.Length;i+=4)
            {
                if (pixels[i]>225 && pixels[i+1]>225 && pixels[i+2]<40) { left+=i/4%src.PixelWidth; L++; }
                if (pixels[i]>225 && pixels[i+1]<40 && pixels[i+2]>225) { right+=i/4%src.PixelWidth; R++; }
            }
            return $"cyanX={left/Math.Max(1,L)} pinkX={right/Math.Max(1,R)}";
        }
        log($"raw {Direction(bmp)} window {Direction(correct)}");
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(correct));
        using (var file = File.Create(Path.Combine(output,"orientation-local.png"))) png.Save(file);
        // Only sample the two colour markers on this test window. No desktop image is stored.
        if (main.IsActive)
        {
            var markOrigin = marker.PointToScreen(new Point(0,0));
            using var stripe = new System.Drawing.Bitmap((int)(marker.ActualWidth*dpi.DpiScaleX), (int)(marker.ActualHeight*dpi.DpiScaleY));
            using (var g = System.Drawing.Graphics.FromImage(stripe))
                g.CopyFromScreen((int)markOrigin.X,(int)markOrigin.Y,0,0,stripe.Size);
            int cyan=0,pink=0;
            for (int x=0;x<stripe.Width;x++) for (int y=0;y<stripe.Height;y++)
            {
                var c = stripe.GetPixel(x,y);
                if (x<stripe.Width/2 && c.B>225 && c.G>225 && c.R<40) cyan++;
                if (x>stripe.Width/2 && c.B>225 && c.G<40 && c.R>225) pink++;
            }
            log($"screen cyan-left={cyan} magenta-right={pink}");
        }
        root.Children.Remove(marker);
        log(ProbeFocus(target));
        Start();
        _next = long.MaxValue;
        await Task.Delay(450);
        if (Seat(target) is not { } seat) throw new InvalidOperationException("No valid seat");
        log($"start visible={IsVisible} active={main.IsActive} front={Native.GetForegroundWindow()==target} work={Work} seat={seat}");
        log(ProbeFocus(target));
        if (!IsVisible) throw new InvalidOperationException("Hidden by fullscreen");
        Fly(seat,target);
        for (int i=0;i<130 && _pose!=DeskPose.Perched;i++) await Task.Delay(28);
        log($"touchdown={_pose} vy={_body.VY} seat={Seat(target)==_pos} exposed={ExposedSeat(target)!=null}");
        bool passed = true;
        async Task Sample(string tag)
        {
            var gaps = new List<int>();
            for (int i=0;i<8;i++)
            {
                await Task.Delay(75);
                if (_pose==DeskPose.Perched && IsVisible && _body.VY==0 && Geometry(target,out var frame) && OverlayWin.Rect(_handle,out var owl) && OverlayWin.Rect(target,out var raw))
                {
                    // Isolated pixel test. Read only the foot colours under the owl, never save the screen.
                    var size = new System.Drawing.Size(owl.W/3,Math.Min(30,owl.H/3));
                    using var foot = new System.Drawing.Bitmap(size.Width,size.Height);
                    int top = owl.Bottom - size.Height;
                    using (var g = System.Drawing.Graphics.FromImage(foot))
                        g.CopyFromScreen(owl.X+owl.W/3,top,0,0,size);
                    int lowest = -1;
                    for (int y=0;y<size.Height;y++)
                        for (int x=0;x<size.Width;x++)
                        {
                            var c=foot.GetPixel(x,y);
                            if (Math.Abs(x-size.Width/2) is >= 6 and <= 10 && c.R>190 && c.G>107 && c.G<202 && c.B<105 && c.R>c.G+35) lowest=y;
                        }
                    if (lowest>=0) gaps.Add(frame.Y-(top+lowest+1));
                    if (i==0) log($"{tag} dpi={dpi.DpiScaleX} active={main.IsActive} pose={_pose} vy={_body.VY} visible={IsVisible} front={Native.GetForegroundWindow()==target} ticking={_frame.IsEnabled} pos={_pos} dwmTop={frame.Y} rawTop={raw.Y} owlBottom={owl.Bottom} padding={size.Height-1-lowest}");
                }
            }
            bool ok = gaps.Count==8 && gaps.All(v=>Math.Abs(v)<=1) && gaps.Max()-gaps.Min()<=1;
            passed &= ok;
            log($"{tag} gaps={string.Join(",",gaps)} ok={ok}");
        }
        await Sample("normal");
        main.Left = 325;
        main.Top = 280;
        await Task.Delay(750);
        await Sample("moved");
        main.WindowState = WindowState.Maximized;
        await Task.Delay(3400);
        log($"maximized seat={Seat(target)!=null} pose={_pose} visible={IsVisible} focus={IsActive}");
        passed &= Seat(target)==null && !IsActive && _pose==DeskPose.Standing;
        main.WindowState = WindowState.Normal;
        await Task.Delay(500);
        var start = new Pt(Work.Right - W - 420, Work.Bottom-H-290);
        SetPos(start);
        _testHand = start;
        Press(start);
        for (int i=1;i<=5;i++)
        {
            await Task.Delay(23);
            _testHand = new Pt(start.X+i*56,start.Y);
            Drag(_testHand.Value);
        }
        Release();
        _testHand = null;
        var initial = _body.VX;
        bool rebound=false, bounded=true;
        double after=0;
        for (int i=0;i<220 && !_body.Resting;i++)
        {
            await Task.Delay(16);
            bounded &= _pos.X>=Work.X && _pos.X+W<=Work.Right && _pos.Y>=Work.Y && _pos.Y+H<=Work.Bottom;
            if (!rebound && _body.VX<0) { rebound=true; after=_body.VX; }
        }
        passed &= initial>0 && initial<=DeskBody.MaxSpeed && bounded && rebound && Math.Abs(after)<initial &&
            _body.Resting && _body.VY==0 && _pos.Y+H==Work.Bottom && !IsActive;
        log($"throw vx={initial:F1} rebound={after:F1} bounds={bounded} rest={_body.Resting} floorGap={Work.Bottom-H-_pos.Y} vy={_body.VY} focus={IsActive}");
        log(passed ? "PASS contact and rebound" : "FAIL contact or rebound");
    }
}
#endif
