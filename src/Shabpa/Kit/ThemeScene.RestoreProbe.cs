#if DEBUG || SHABPA_TESTHOOKS
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Shabpa.Core;

namespace Shabpa.Kit;

public sealed partial class ThemeScene
{
    internal void VerifySoftwarePoster()
    {
        if (_scene == Scene.Rain && (_playing || _rain != null || _rainLayer?.Children.Count != 1 ||
            IsHitTestVisible || _rainLayer.IsHitTestVisible))
            throw new InvalidOperationException("Manual compatibility must leave only the noninteractive rain poster.");
    }

    // Test-only video layer. The desktop crop test independently checks presentation.
    internal async Task VerifyRainMotion()
    {
        if (_scene != Scene.Rain) return;
        if (!WantsAnimatedArt || _inGame)
        {
            if (_playing) throw new InvalidOperationException("Rain should be paused.");
            return;
        }
        if (!ShouldAnimate || !CanDraw || _rainLayer is not { } layer || _rain is not { } player)
            throw new InvalidOperationException("Rain not eligible or player missing after restore.");
        byte[] Frame()
        {
            var bmp = new RenderTargetBitmap(320, 180, 96 * 320 / layer.ActualWidth,
                96 * 180 / layer.ActualHeight, PixelFormats.Pbgra32);
            bmp.Render(layer);
            var bytes = new byte[320 * 180 * 4];
            bmp.CopyPixels(bytes, 320 * 4, 0);
            return bytes;
        }
        var prior = Frame();
        var position = player.Position;
        int advances = 0;
        for (int i = 0; i < 5; i++)
        {
            await Task.Delay(317);
            if (!CanDraw || !ShouldAnimate || _rain != player || !_playing)
                throw new InvalidOperationException("Rain state changed while sampling.");
            var next = Frame();
            int changed = 0;
            for (int j = 0; j < prior.Length; j += 4)
                if (Math.Abs(next[j] - prior[j]) > 3 || Math.Abs(next[j+1] - prior[j+1]) > 3 ||
                    Math.Abs(next[j+2] - prior[j+2]) > 3) changed++;
            var now = player.Position;
            if (RestorePolicy.Advanced(changed, (now - position).TotalMilliseconds)) advances++;
            prior = next;
            position = now;
        }
        if (advances < 3) throw new InvalidOperationException($"Rain advances: {advances}/5");
    }
}
#endif
