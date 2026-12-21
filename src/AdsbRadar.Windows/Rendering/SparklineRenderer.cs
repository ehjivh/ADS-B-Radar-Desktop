using System.Numerics;
using AdsbRadar.Core.History;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.Text;
using Windows.UI;

namespace AdsbRadar.Windows.Rendering;

/// <summary>
/// 便詳細画面の高度履歴スパークラインを Win2D で描画する。
/// 外枠線は引かず、Y軸（高度 ft）・X軸（時刻）・薄い水平補助線を描き、
/// 欠測区間は線を引かず、連続区間の下側をアクセント色のグラデーションで塗る。
/// </summary>
public static class SparklineRenderer
{
    public static void Draw(
        CanvasDrawingSession ds,
        float width,
        float height,
        IReadOnlyList<HistorySample> samples,
        int pollIntervalSeconds,
        ThemePalette palette)
    {
        if (width <= 2f || height <= 2f) return;

        try
        {
            ds.Clear(palette.Background);

            // 背景塗りのみ残し、外枠線は付けない
            float cornerRadius = (float)ThemePalette.CornerRadiusPx;
            ds.FillRoundedRectangle(0f, 0f, width, height, cornerRadius, cornerRadius, palette.Surface);

            const float padLeft = 68f;
            const float padRight = 16f;
            const float padTop = 14f;
            const float padBottom = 28f;
            float plotLeft = padLeft;
            float plotTop = padTop;
            int plotW = (int)Math.Max(10, width - padLeft - padRight);
            int plotH = (int)Math.Max(10, height - padTop - padBottom);
            float plotRight = plotLeft + plotW;
            float plotBottom = plotTop + plotH;

            // 細い Y 軸・X 軸線
            ds.DrawLine(plotLeft, plotTop, plotLeft, plotBottom, palette.Divider, 1.0f);
            ds.DrawLine(plotLeft, plotBottom, plotRight, plotBottom, palette.Divider, 1.0f);

            var sparkline = AircraftHistoryBuffer.BuildSparkline(
                samples,
                plotW,
                plotH,
                gapSeconds: Math.Max(20L, pollIntervalSeconds * 2L));

            if (sparkline.Segments.Count == 0)
            {
                using var emptyFormat = new CanvasTextFormat
                {
                    FontFamily = RadarRenderer.DefaultFontFamily,
                    FontSize = 13.5f,
                    HorizontalAlignment = CanvasHorizontalAlignment.Left,
                    WordWrapping = CanvasWordWrapping.NoWrap
                };
                using var layout = new CanvasTextLayout(ds, "履歴なし（受信を続けると蓄積される）", emptyFormat, 2000f, 200f);
                ds.DrawTextLayout(
                    layout,
                    plotLeft + (plotW - (float)layout.LayoutBounds.Width) / 2f,
                    plotTop + (plotH - (float)layout.LayoutBounds.Height) / 2f,
                    palette.MutedText);
                return;
            }

            using var axisTypography = new CanvasTypography();
            axisTypography.AddFeature(CanvasTypographyFeatureName.TabularFigures, 1u);
            using var axisFormat = new CanvasTextFormat
            {
                FontFamily = RadarRenderer.DefaultFontFamily,
                FontSize = 10.5f,
                HorizontalAlignment = CanvasHorizontalAlignment.Left,
                WordWrapping = CanvasWordWrapping.NoWrap
            };

            // Y 軸目盛り・水平補助線・等幅数字ラベル
            if (sparkline.AxisMinFt.HasValue && sparkline.AxisMaxFt.HasValue)
            {
                var gridColor = Color.FromArgb(90, palette.Divider.R, palette.Divider.G, palette.Divider.B);
                var yTicks = AircraftHistoryBuffer.BuildAltitudeAxisTicks(
                    sparkline.AxisMinFt.Value,
                    sparkline.AxisMaxFt.Value,
                    sparkline.MinAltitudeFt);

                foreach (var yTick in yTicks)
                {
                    float ty = plotTop + (float)yTick.Ratio * (plotH - 1);
                    if (ty < plotBottom - 1f)
                    {
                        ds.DrawLine(plotLeft, ty, plotRight, ty, gridColor, 1.0f);
                    }
                    ds.DrawLine(plotLeft - 4f, ty, plotLeft, ty, palette.Divider, 1.0f);

                    using var yLayout = CreateTabularLayout(ds, yTick.Label, axisFormat, axisTypography);
                    float yTextW = (float)yLayout.LayoutBounds.Width;
                    float yTextH = (float)yLayout.LayoutBounds.Height;
                    float drawX = Math.Max(2f, plotLeft - 6f - yTextW);
                    float drawY = Math.Clamp(ty - yTextH / 2f, 2f, Math.Max(2f, height - yTextH - 2f));
                    ds.DrawTextLayout(yLayout, drawX, drawY, palette.MutedText);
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

                float lastLabelRight = float.NegativeInfinity;
                foreach (var xTick in xTicks)
                {
                    float tx = plotLeft + (float)xTick.Ratio * (plotW - 1);
                    ds.DrawLine(tx, plotBottom, tx, plotBottom + 4f, palette.Divider, 1.0f);

                    using var xLayout = CreateTabularLayout(ds, xTick.Label, axisFormat, axisTypography);
                    float xTextW = (float)xLayout.LayoutBounds.Width;
                    float maxLabelX = Math.Max(plotLeft - 4f, width - xTextW - 4f);
                    float labelX = Math.Clamp(tx - xTextW / 2f, plotLeft - 4f, maxLabelX);
                    float labelY = plotBottom + 6f;

                    if (labelX >= lastLabelRight + 6f)
                    {
                        ds.DrawTextLayout(xLayout, labelX, labelY, palette.MutedText);
                        lastLabelRight = labelX + xTextW;
                    }
                }
            }

            using var lineStyle = new CanvasStrokeStyle
            {
                StartCap = CanvasCapStyle.Round,
                EndCap = CanvasCapStyle.Round,
                LineJoin = CanvasLineJoin.Round
            };
            using var areaBrush = new CanvasLinearGradientBrush(ds, palette.SparklineFillTop, palette.SparklineFillBottom)
            {
                StartPoint = new Vector2(0f, plotTop),
                EndPoint = new Vector2(0f, plotBottom)
            };

            SparklinePoint? lastPoint = null;
            foreach (var segment in sparkline.Segments)
            {
                if (segment.Count == 0) continue;

                if (segment.Count == 1)
                {
                    var p = segment[0];
                    ds.FillCircle(plotLeft + p.X, plotTop + p.Y, 3.5f, palette.Accent);
                    lastPoint = p;
                    continue;
                }

                // 連続区間の下側グラデーション塗り（欠測区間は繋がない）
                using (var areaPb = new CanvasPathBuilder(ds))
                {
                    areaPb.BeginFigure(plotLeft + segment[0].X, plotBottom);
                    for (int i = 0; i < segment.Count; i++)
                    {
                        areaPb.AddLine(plotLeft + segment[i].X, plotTop + segment[i].Y);
                    }
                    areaPb.AddLine(plotLeft + segment[^1].X, plotBottom);
                    areaPb.EndFigure(CanvasFigureLoop.Closed);
                    using var areaGeo = CanvasGeometry.CreatePath(areaPb);
                    ds.FillGeometry(areaGeo, areaBrush);
                }

                using (var linePb = new CanvasPathBuilder(ds))
                {
                    linePb.BeginFigure(plotLeft + segment[0].X, plotTop + segment[0].Y);
                    for (int i = 1; i < segment.Count; i++)
                    {
                        linePb.AddLine(plotLeft + segment[i].X, plotTop + segment[i].Y);
                    }
                    linePb.EndFigure(CanvasFigureLoop.Open);
                    using var lineGeo = CanvasGeometry.CreatePath(linePb);
                    ds.DrawGeometry(lineGeo, palette.Accent, 2.2f, lineStyle);
                }
                lastPoint = segment[^1];
            }

            if (lastPoint.HasValue)
            {
                var lp = lastPoint.Value;
                ds.FillCircle(plotLeft + lp.X, plotTop + lp.Y, 4.0f, palette.Accent);
                ds.DrawCircle(plotLeft + lp.X, plotTop + lp.Y, 4.0f, palette.Surface, 1.5f);
            }
        }
        catch
        {
            // 描画例外は無視してアプリ継続を優先する
        }
    }

    private static CanvasTextLayout CreateTabularLayout(
        CanvasDrawingSession ds,
        string text,
        CanvasTextFormat format,
        CanvasTypography typography)
    {
        var layout = new CanvasTextLayout(ds, text, format, 2000f, 200f);
        if (text.Length > 0)
        {
            layout.SetTypography(0, text.Length, typography);
        }
        return layout;
    }
}
