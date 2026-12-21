using System.Globalization;
using AdsbRadar.Core.History;
using AdsbRadar.Mac.Rendering;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace AdsbRadar.Mac.Controls;

/// <summary>
/// 便詳細画面の高度履歴スパークラインを Avalonia DrawingContext で描画するカスタムコントロール。
/// 欠測区間は線を引かず、枠内には数値ラベルを描かない（最高・最低・現在は枠外見出しで表示）。
/// </summary>
public sealed class SparklineControl : Control
{
    private IReadOnlyList<HistorySample> _samples = [];
    private int _pollIntervalSeconds = 20;
    private ThemePalette _palette = ThemePalette.Light;

    public void Update(
        IReadOnlyList<HistorySample> samples,
        int pollIntervalSeconds,
        ThemePalette palette)
    {
        _samples = samples;
        _pollIntervalSeconds = pollIntervalSeconds;
        _palette = palette;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        double width = Bounds.Width;
        double height = Bounds.Height;
        if (width <= 2.0 || height <= 2.0)
        {
            return;
        }

        try
        {
            var palette = _palette;
            var bgBrush = new SolidColorBrush(palette.Background);
            var fgBrush = new SolidColorBrush(palette.Foreground);
            var mutedBrush = new SolidColorBrush(palette.MutedText);
            var framePen = new Pen(new SolidColorBrush(palette.StrongDivider), 2.0);
            var linePen = new Pen(fgBrush, 2.5);

            context.DrawRectangle(bgBrush, null, new Rect(0, 0, width, height));
            context.DrawRectangle(null, framePen, new Rect(1.0, 1.0, width - 2.0, height - 2.0));

            const double pad = 10.0;
            int innerW = (int)Math.Max(10, width - pad * 2.0);
            int innerH = (int)Math.Max(10, height - pad * 2.0);

            var sparkline = AircraftHistoryBuffer.BuildSparkline(
                _samples,
                innerW,
                innerH,
                gapSeconds: Math.Max(20L, _pollIntervalSeconds * 2L));

            if (sparkline.Segments.Count == 0)
            {
                var tf = new Typeface(ThemePalette.DefaultFontFamily, FontStyle.Normal, FontWeight.Normal);
                var emptyFt = new FormattedText(
                    "履歴なし（受信を続けると蓄積される）",
                    CultureInfo.CurrentUICulture,
                    FlowDirection.LeftToRight,
                    tf,
                    14.0,
                    mutedBrush);
                context.DrawText(
                    emptyFt,
                    new Point((width - emptyFt.Width) / 2.0, (height - emptyFt.Height) / 2.0));
                return;
            }

            SparklinePoint? lastPoint = null;
            foreach (var segment in sparkline.Segments)
            {
                if (segment.Count == 0) continue;

                if (segment.Count == 1)
                {
                    var p = segment[0];
                    context.DrawRectangle(fgBrush, null, new Rect(pad + p.X - 3.5, pad + p.Y - 3.5, 7.0, 7.0));
                    lastPoint = p;
                    continue;
                }

                for (int i = 1; i < segment.Count; i++)
                {
                    var prev = segment[i - 1];
                    var curr = segment[i];
                    context.DrawLine(
                        linePen,
                        new Point(pad + prev.X, pad + prev.Y),
                        new Point(pad + curr.X, pad + curr.Y));
                }
                lastPoint = segment[^1];
            }

            if (lastPoint.HasValue)
            {
                var lp = lastPoint.Value;
                context.DrawRectangle(fgBrush, null, new Rect(pad + lp.X - 4.5, pad + lp.Y - 4.5, 9.0, 9.0));
            }
        }
        catch
        {
            // 描画例外は無視してアプリ継続を優先する
        }
    }
}
