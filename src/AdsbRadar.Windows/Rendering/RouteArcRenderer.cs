using System.Numerics;
using AdsbRadar.Core.AirLabs;
using AdsbRadar.Core.Routes;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.UI.Text;

namespace AdsbRadar.Windows.Rendering;

/// <summary>
/// 便詳細画面の推定経路（出発→到着）を小さな弧線図で描画する Win2D レンダラ。
/// </summary>
public static class RouteArcRenderer
{
    public static void Draw(
        CanvasDrawingSession ds,
        float width,
        float height,
        EstimatedRoute? route,
        ThemePalette palette)
    {
        ds.Clear(palette.Background);
        if (route is null || width <= 20f || height <= 20f)
        {
            return;
        }

        try
        {
            float cornerRadius = (float)ThemePalette.CornerRadiusPx;
            ds.FillRoundedRectangle(0.5f, 0.5f, width - 1f, height - 1f, cornerRadius, cornerRadius, palette.Surface);
            ds.DrawRoundedRectangle(0.5f, 0.5f, width - 1f, height - 1f, cornerRadius, cornerRadius, palette.Divider, 1.0f);

            float padX = 24f;
            float leftX = padX + 20f;
            float rightX = Math.Max(leftX + 40f, width - padX - 20f);
            float baseY = height * 0.52f;
            float peakCtrlY = Math.Max(8f, baseY - Math.Min(38f, height * 0.42f));
            float midX = (leftX + rightX) / 2f;

            var startPt = new Vector2(leftX, baseY);
            var endPt = new Vector2(rightX, baseY);
            var ctrlPt = new Vector2(midX, peakCtrlY);

            // 破線の二次ベジェ弧線
            using var arcStyle = new CanvasStrokeStyle
            {
                CustomDashStyle = [2.5f, 1.8f],
                StartCap = CanvasCapStyle.Round,
                EndCap = CanvasCapStyle.Round
            };
            using (var arcPb = new CanvasPathBuilder(ds))
            {
                arcPb.BeginFigure(startPt);
                arcPb.AddQuadraticBezier(ctrlPt, endPt);
                arcPb.EndFigure(CanvasFigureLoop.Open);
                using var arcGeo = CanvasGeometry.CreatePath(arcPb);
                ds.DrawGeometry(arcGeo, palette.Accent, 1.8f, arcStyle);
            }

            // 出発・到着ドット
            ds.FillCircle(startPt, 4.0f, palette.Accent);
            ds.DrawCircle(startPt, 4.0f, palette.Surface, 1.2f);
            ds.FillCircle(endPt, 4.0f, palette.Accent);
            ds.DrawCircle(endPt, 4.0f, palette.Surface, 1.2f);

            // 弧の頂点（t=0.5）に小さな右向き飛行機マーカー
            float apexY = 0.25f * startPt.Y + 0.5f * ctrlPt.Y + 0.25f * endPt.Y;
            using (var planePb = new CanvasPathBuilder(ds))
            {
                planePb.BeginFigure(midX + 6f, apexY);
                planePb.AddLine(midX - 5f, apexY - 4f);
                planePb.AddLine(midX - 3f, apexY);
                planePb.AddLine(midX - 5f, apexY + 4f);
                planePb.EndFigure(CanvasFigureLoop.Closed);
                using var planeGeo = CanvasGeometry.CreatePath(planePb);
                ds.FillGeometry(planeGeo, palette.Accent);
            }

            // ラベル（IATA + 短縮名、等幅数字）
            using var tabularTypography = new CanvasTypography();
            tabularTypography.AddFeature(CanvasTypographyFeatureName.TabularFigures, 1u);

            using var boldFormat = new CanvasTextFormat
            {
                FontFamily = RadarRenderer.DefaultFontFamily,
                FontSize = 13f,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = CanvasHorizontalAlignment.Left,
                WordWrapping = CanvasWordWrapping.NoWrap
            };
            using var normalFormat = new CanvasTextFormat
            {
                FontFamily = RadarRenderer.DefaultFontFamily,
                FontSize = 10.5f,
                FontWeight = FontWeights.Normal,
                HorizontalAlignment = CanvasHorizontalAlignment.Left,
                WordWrapping = CanvasWordWrapping.NoWrap
            };

            string depCode = string.IsNullOrWhiteSpace(route.Origin?.Iata) ? "—" : route.Origin!.Iata!;
            string arrCode = string.IsNullOrWhiteSpace(route.Destination?.Iata) ? "—" : route.Destination!.Iata!;
            string? depShort = route.Origin is null ? null : AirLabsLogic.GetShortName(route.Origin.Iata, route.Origin.Name);
            string? arrShort = route.Destination is null ? null : AirLabsLogic.GetShortName(route.Destination.Iata, route.Destination.Name);

            float labelY = Math.Min(height - 30f, baseY + 8f);
            using (var depLayout = CreateTabularLayout(ds, depCode, boldFormat, tabularTypography))
            {
                ds.DrawTextLayout(depLayout, leftX - (float)depLayout.LayoutBounds.Width / 2f, labelY, palette.Foreground);
            }
            using (var arrLayout = CreateTabularLayout(ds, arrCode, boldFormat, tabularTypography))
            {
                ds.DrawTextLayout(arrLayout, rightX - (float)arrLayout.LayoutBounds.Width / 2f, labelY, palette.Foreground);
            }

            if (!string.IsNullOrWhiteSpace(depShort))
            {
                using var shortLayout = CreateTabularLayout(ds, depShort, normalFormat, tabularTypography);
                float drawX = Math.Max(6f, leftX - (float)shortLayout.LayoutBounds.Width / 2f);
                ds.DrawTextLayout(shortLayout, drawX, labelY + 15f, palette.MutedText);
            }
            if (!string.IsNullOrWhiteSpace(arrShort))
            {
                using var shortLayout = CreateTabularLayout(ds, arrShort, normalFormat, tabularTypography);
                float drawX = Math.Min(width - (float)shortLayout.LayoutBounds.Width - 6f, rightX - (float)shortLayout.LayoutBounds.Width / 2f);
                ds.DrawTextLayout(shortLayout, drawX, labelY + 15f, palette.MutedText);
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
