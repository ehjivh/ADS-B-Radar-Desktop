using System.Globalization;
using AdsbRadar.Core.History;
using AdsbRadar.Mac.Rendering;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace AdsbRadar.Mac.Controls;

/// <summary>
/// 便詳細画面の高度履歴スパークラインを Avalonia DrawingContext で描画するカスタムコントロール。
/// 外枠線は引かず、Y軸（高度 ft）・X軸（時刻）・薄い水平補助線を描き、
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
            var axisPen = new Pen(new SolidColorBrush(palette.Divider), 1.0);
            var gridColor = Color.FromArgb(90, palette.Divider.R, palette.Divider.G, palette.Divider.B);
            var gridPen = new Pen(new SolidColorBrush(gridColor), 1.0);
            var linePen = new Pen(accentBrush, 2.2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);

            // 背景塗りのみ残し、外枠線は付けない
            var outerRect = new RoundedRect(
                new Rect(0.0, 0.0, width, height),
                ThemePalette.CornerRadiusPx,
                ThemePalette.CornerRadiusPx);
            context.DrawRectangle(surfaceBrush, null, outerRect);

            const double padLeft = 68.0;
            const double padRight = 16.0;
            const double padTop = 14.0;
            const double padBottom = 28.0;
            double plotLeft = padLeft;
            double plotTop = padTop;
            int plotW = (int)Math.Max(10, width - padLeft - padRight);
            int plotH = (int)Math.Max(10, height - padTop - padBottom);
            double plotRight = plotLeft + plotW;
            double plotBottom = plotTop + plotH;

            // 細い Y 軸・X 軸線
            context.DrawLine(axisPen, new Point(plotLeft, plotTop), new Point(plotLeft, plotBottom));
            context.DrawLine(axisPen, new Point(plotLeft, plotBottom), new Point(plotRight, plotBottom));

            var sparkline = AircraftHistoryBuffer.BuildSparkline(
                _samples,
                plotW,
                plotH,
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
                    new Point(
                        plotLeft + (plotW - emptyFt.Width) / 2.0,
                        plotTop + (plotH - emptyFt.Height) / 2.0));
                return;
            }

            var axisTf = new Typeface(ThemePalette.DefaultFontFamily, FontStyle.Normal, FontWeight.Normal);

            // Y 軸目盛り・水平補助線・等幅数字ラベル
            if (sparkline.AxisMinFt.HasValue && sparkline.AxisMaxFt.HasValue)
            {
                var yTicks = AircraftHistoryBuffer.BuildAltitudeAxisTicks(
                    sparkline.AxisMinFt.Value,
                    sparkline.AxisMaxFt.Value,
                    sparkline.MinAltitudeFt);

                foreach (var yTick in yTicks)
                {
                    double ty = plotTop + yTick.Ratio * (plotH - 1);
                    if (ty < plotBottom - 1.0)
                    {
                        context.DrawLine(gridPen, new Point(plotLeft, ty), new Point(plotRight, ty));
                    }
                    context.DrawLine(axisPen, new Point(plotLeft - 4.0, ty), new Point(plotLeft, ty));

                    var yFt = MakeTabularText(yTick.Label, axisTf, 10.5, mutedBrush);
                    double drawX = Math.Max(2.0, plotLeft - 6.0 - yFt.Width);
                    double drawY = Math.Clamp(ty - yFt.Height / 2.0, 2.0, Math.Max(2.0, height - yFt.Height - 2.0));
                    context.DrawText(yFt, new Point(drawX, drawY));
                }
            }

            // X 軸目盛り・等幅数字ラベル（重なり防止付き）
            if (sparkline.StartTimestamp.HasValue && sparkline.EndTimestamp.HasValue)
            {
                int maxXTicks = Math.Clamp(plotW / 85, 2, 6);
                var xTicks = AircraftHistoryBuffer.BuildTimeAxisTicks(
                    sparkline.StartTimestamp.Value,
                    sparkline.EndTimestamp.Value,
                    DateTimeOffset.Now.Offset,
                    maxXTicks);

                double lastLabelRight = double.NegativeInfinity;
                foreach (var xTick in xTicks)
                {
                    double tx = plotLeft + xTick.Ratio * (plotW - 1);
                    context.DrawLine(axisPen, new Point(tx, plotBottom), new Point(tx, plotBottom + 4.0));

                    var xFt = MakeTabularText(xTick.Label, axisTf, 10.5, mutedBrush);
                    double maxLabelX = Math.Max(plotLeft - 4.0, width - xFt.Width - 4.0);
                    double labelX = Math.Clamp(tx - xFt.Width / 2.0, plotLeft - 4.0, maxLabelX);
                    double labelY = plotBottom + 6.0;

                    if (labelX >= lastLabelRight + 6.0)
                    {
                        context.DrawText(xFt, new Point(labelX, labelY));
                        lastLabelRight = labelX + xFt.Width;
                    }
                }
            }

            var areaBrush = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, plotTop, RelativeUnit.Absolute),
                EndPoint = new RelativePoint(0, plotBottom, RelativeUnit.Absolute),
                GradientStops =
                [
                    new GradientStop(palette.SparklineFillTop, 0.0),
                    new GradientStop(palette.SparklineFillBottom, 1.0),
                ],
            };

            SparklinePoint? lastPoint = null;
            foreach (var segment in sparkline.Segments)
            {
                if (segment.Count == 0) continue;

                if (segment.Count == 1)
                {
                    var p = segment[0];
                    context.DrawEllipse(accentBrush, null, new Point(plotLeft + p.X, plotTop + p.Y), 3.5, 3.5);
                    lastPoint = p;
                    continue;
                }

                // 連続区間の下側グラデーション塗り（欠測区間は繋がない）
                var areaGeo = new StreamGeometry();
                using (var gc = areaGeo.Open())
                {
                    gc.BeginFigure(new Point(plotLeft + segment[0].X, plotBottom), isFilled: true);
                    for (int i = 0; i < segment.Count; i++)
                    {
                        gc.LineTo(new Point(plotLeft + segment[i].X, plotTop + segment[i].Y));
                    }
                    gc.LineTo(new Point(plotLeft + segment[^1].X, plotBottom));
                    gc.EndFigure(isClosed: true);
                }
                context.DrawGeometry(areaBrush, null, areaGeo);

                var lineGeo = new StreamGeometry();
                using (var gc = lineGeo.Open())
                {
                    gc.BeginFigure(new Point(plotLeft + segment[0].X, plotTop + segment[0].Y), isFilled: false);
                    for (int i = 1; i < segment.Count; i++)
                    {
                        gc.LineTo(new Point(plotLeft + segment[i].X, plotTop + segment[i].Y));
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
                    new Point(plotLeft + lp.X, plotTop + lp.Y),
                    4.0,
                    4.0);
            }
        }
        catch
        {
            // 描画例外は無視してアプリ継続を優先する
        }
    }

    private static FormattedText MakeTabularText(string text, Typeface typeface, double size, IBrush brush)
    {
        var ft = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, size, brush);
        ft.SetFontFeatures(ThemePalette.TabularFontFeatures);
        return ft;
    }
}
