using System.Globalization;
using AdsbRadar.Core.History;
using AdsbRadar.Mac.Rendering;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace AdsbRadar.Mac.Controls;

/// <summary>
/// 便詳細画面の高度履歴スパークラインを Avalonia DrawingContext で描画するカスタムコントロール。
/// 欠測区間は線を引かず、連続区間の下側をアクセント色のグラデーションで塗る。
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
            var surfaceBrush = new SolidColorBrush(palette.Surface);
            var accentBrush = new SolidColorBrush(palette.Accent);
            var mutedBrush = new SolidColorBrush(palette.MutedText);
            var framePen = new Pen(new SolidColorBrush(palette.Divider), 1.0);
            var gridColor = Color.FromArgb(90, palette.Divider.R, palette.Divider.G, palette.Divider.B);
            var gridPen = new Pen(new SolidColorBrush(gridColor), 1.0);
            var linePen = new Pen(accentBrush, 2.2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            var areaBrush = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops =
                [
                    new GradientStop(palette.SparklineFillTop, 0.0),
                    new GradientStop(palette.SparklineFillBottom, 1.0),
                ],
            };

            var outerRect = new RoundedRect(
                new Rect(0.5, 0.5, width - 1.0, height - 1.0),
                ThemePalette.CornerRadiusPx,
                ThemePalette.CornerRadiusPx);
            context.DrawRectangle(surfaceBrush, framePen, outerRect);

            const double pad = 12.0;
            int innerW = (int)Math.Max(10, width - pad * 2.0);
            int innerH = (int)Math.Max(10, height - pad * 2.0);
            double baselineY = pad + innerH;

            // 薄い水平補助線（25% / 50% / 75%）
            for (int i = 1; i <= 3; i++)
            {
                double gy = pad + innerH * i / 4.0;
                context.DrawLine(gridPen, new Point(pad, gy), new Point(pad + innerW, gy));
            }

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
                    13.5,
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
                    context.DrawEllipse(accentBrush, null, new Point(pad + p.X, pad + p.Y), 3.5, 3.5);
                    lastPoint = p;
                    continue;
                }

                // 連続区間の下側グラデーション塗り（欠測区間は繋がない）
                var areaGeo = new StreamGeometry();
                using (var gc = areaGeo.Open())
                {
                    gc.BeginFigure(new Point(pad + segment[0].X, baselineY), isFilled: true);
                    for (int i = 0; i < segment.Count; i++)
                    {
                        gc.LineTo(new Point(pad + segment[i].X, pad + segment[i].Y));
                    }
                    gc.LineTo(new Point(pad + segment[^1].X, baselineY));
                    gc.EndFigure(isClosed: true);
                }
                context.DrawGeometry(areaBrush, null, areaGeo);

                var lineGeo = new StreamGeometry();
                using (var gc = lineGeo.Open())
                {
                    gc.BeginFigure(new Point(pad + segment[0].X, pad + segment[0].Y), isFilled: false);
                    for (int i = 1; i < segment.Count; i++)
                    {
                        gc.LineTo(new Point(pad + segment[i].X, pad + segment[i].Y));
                    }
                    gc.EndFigure(isClosed: false);
                }
                context.DrawGeometry(null, linePen, lineGeo);
                lastPoint = segment[^1];
            }

            if (lastPoint.HasValue)
            {
                var lp = lastPoint.Value;
                context.DrawEllipse(
                    accentBrush,
                    new Pen(surfaceBrush, 1.5),
                    new Point(pad + lp.X, pad + lp.Y),
                    4.0,
                    4.0);
            }
        }
        catch
        {
            // 描画例外は無視してアプリ継続を優先する
        }
    }
}
