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

            float cornerRadius = (float)ThemePalette.CornerRadiusPx;
            ds.FillRoundedRectangle(0.5f, 0.5f, width - 1f, height - 1f, cornerRadius, cornerRadius, palette.Surface);
            ds.DrawRoundedRectangle(0.5f, 0.5f, width - 1f, height - 1f, cornerRadius, cornerRadius, palette.Divider, 1.0f);

            const float pad = 12f;
            int innerW = (int)Math.Max(10, width - pad * 2f);
            int innerH = (int)Math.Max(10, height - pad * 2f);
            float baselineY = pad + innerH;

            // 薄い水平補助線（25% / 50% / 75%）
            var gridColor = Color.FromArgb(90, palette.Divider.R, palette.Divider.G, palette.Divider.B);
            for (int i = 1; i <= 3; i++)
            {
                float gy = pad + innerH * i / 4f;
                ds.DrawLine(pad, gy, pad + innerW, gy, gridColor, 1.0f);
            }

            var sparkline = AircraftHistoryBuffer.BuildSparkline(
                samples,
                innerW,
                innerH,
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
                    (width - (float)layout.LayoutBounds.Width) / 2f,
                    (height - (float)layout.LayoutBounds.Height) / 2f,
                    palette.MutedText);
                return;
            }

            using var lineStyle = new CanvasStrokeStyle
            {
                StartCap = CanvasCapStyle.Round,
                EndCap = CanvasCapStyle.Round,
                LineJoin = CanvasLineJoin.Round
            };
            using var areaBrush = new CanvasLinearGradientBrush(ds, palette.SparklineFillTop, palette.SparklineFillBottom)
            {
                StartPoint = new Vector2(0f, pad),
                EndPoint = new Vector2(0f, baselineY)
            };

            SparklinePoint? lastPoint = null;
            foreach (var segment in sparkline.Segments)
            {
                if (segment.Count == 0) continue;

                if (segment.Count == 1)
                {
                    var p = segment[0];
                    ds.FillCircle(pad + p.X, pad + p.Y, 3.5f, palette.Accent);
                    lastPoint = p;
                    continue;
                }

                // 連続区間の下側グラデーション塗り（欠測区間は繋がない）
                using (var areaPb = new CanvasPathBuilder(ds))
                {
                    areaPb.BeginFigure(pad + segment[0].X, baselineY);
                    for (int i = 0; i < segment.Count; i++)
                    {
                        areaPb.AddLine(pad + segment[i].X, pad + segment[i].Y);
                    }
                    areaPb.AddLine(pad + segment[^1].X, baselineY);
                    areaPb.EndFigure(CanvasFigureLoop.Closed);
                    using var areaGeo = CanvasGeometry.CreatePath(areaPb);
                    ds.FillGeometry(areaGeo, areaBrush);
                }

                using (var linePb = new CanvasPathBuilder(ds))
                {
                    linePb.BeginFigure(pad + segment[0].X, pad + segment[0].Y);
                    for (int i = 1; i < segment.Count; i++)
                    {
                        linePb.AddLine(pad + segment[i].X, pad + segment[i].Y);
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
                ds.FillCircle(pad + lp.X, pad + lp.Y, 4.0f, palette.Accent);
                ds.DrawCircle(pad + lp.X, pad + lp.Y, 4.0f, palette.Surface, 1.5f);
            }
        }
        catch
        {
            // 描画例外は無視してアプリ継続を優先する
        }
    }
}
