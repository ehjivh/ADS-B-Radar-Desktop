using System.Globalization;
using AdsbRadar.Core.AirLabs;
using AdsbRadar.Core.Routes;
using AdsbRadar.Mac.Rendering;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace AdsbRadar.Mac.Controls;

/// <summary>
/// 便詳細画面の推定経路（出発→到着）を小さな弧線図で描画するカスタムコントロール。
/// </summary>
public sealed class RouteArcControl : Control
{
    private EstimatedRoute? _route;
    private ThemePalette _palette = ThemePalette.Light;

    public void Update(EstimatedRoute? route, ThemePalette palette)
    {
        _route = route;
        _palette = palette;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        double width = Bounds.Width;
        double height = Bounds.Height;
        if (_route is null || width <= 20.0 || height <= 20.0)
        {
            return;
        }

        try
        {
            var palette = _palette;
            var surfaceBrush = new SolidColorBrush(palette.Surface);
            var framePen = new Pen(new SolidColorBrush(palette.Divider), 1.0);
            var accentBrush = new SolidColorBrush(palette.Accent);
            var fgBrush = new SolidColorBrush(palette.Foreground);
            var mutedBrush = new SolidColorBrush(palette.MutedText);

            var card = new RoundedRect(
                new Rect(0.5, 0.5, width - 1.0, height - 1.0),
                ThemePalette.CornerRadiusPx,
                ThemePalette.CornerRadiusPx);
            context.DrawRectangle(surfaceBrush, framePen, card);

            double padX = 24.0;
            double leftX = padX + 20.0;
            double rightX = Math.Max(leftX + 40.0, width - padX - 20.0);
            double baseY = height * 0.52;
            double peakCtrlY = Math.Max(8.0, baseY - Math.Min(38.0, height * 0.42));
            double midX = (leftX + rightX) / 2.0;

            var startPt = new Point(leftX, baseY);
            var endPt = new Point(rightX, baseY);
            var ctrlPt = new Point(midX, peakCtrlY);

            // 破線の二次ベジェ弧線
            var arcGeo = new StreamGeometry();
            using (var gc = arcGeo.Open())
            {
                gc.BeginFigure(startPt, isFilled: false);
                gc.QuadraticBezierTo(ctrlPt, endPt);
                gc.EndFigure(isClosed: false);
            }
            var arcPen = new Pen(accentBrush, 1.8, dashStyle: new DashStyle([4.0, 3.0], 0.0), lineCap: PenLineCap.Round);
            context.DrawGeometry(null, arcPen, arcGeo);

            // 出発・到着ドット
            context.DrawEllipse(accentBrush, new Pen(surfaceBrush, 1.2), startPt, 4.0, 4.0);
            context.DrawEllipse(accentBrush, new Pen(surfaceBrush, 1.2), endPt, 4.0, 4.0);

            // 弧の頂点（t=0.5）に小さな右向き飛行機マーカー
            double apexY = 0.25 * startPt.Y + 0.5 * ctrlPt.Y + 0.25 * endPt.Y;
            var planeGeo = new StreamGeometry();
            using (var gc = planeGeo.Open())
            {
                gc.BeginFigure(new Point(midX + 6.0, apexY), isFilled: true);
                gc.LineTo(new Point(midX - 5.0, apexY - 4.0));
                gc.LineTo(new Point(midX - 3.0, apexY));
                gc.LineTo(new Point(midX - 5.0, apexY + 4.0));
                gc.EndFigure(isClosed: true);
            }
            context.DrawGeometry(accentBrush, null, planeGeo);

            // ラベル（IATA + 短縮名）
            var boldTf = new Typeface(ThemePalette.DefaultFontFamily, FontStyle.Normal, FontWeight.Bold);
            var normalTf = new Typeface(ThemePalette.DefaultFontFamily, FontStyle.Normal, FontWeight.Normal);

            string depCode = string.IsNullOrWhiteSpace(_route.Origin?.Iata) ? "—" : _route.Origin!.Iata!;
            string arrCode = string.IsNullOrWhiteSpace(_route.Destination?.Iata) ? "—" : _route.Destination!.Iata!;
            string? depShort = _route.Origin is null ? null : AirLabsLogic.GetShortName(_route.Origin.Iata, _route.Origin.Name);
            string? arrShort = _route.Destination is null ? null : AirLabsLogic.GetShortName(_route.Destination.Iata, _route.Destination.Name);

            var depCodeFt = MakeText(depCode, boldTf, 13.0, fgBrush);
            var arrCodeFt = MakeText(arrCode, boldTf, 13.0, fgBrush);
            double labelY = Math.Min(height - 30.0, baseY + 8.0);
            context.DrawText(depCodeFt, new Point(leftX - depCodeFt.Width / 2.0, labelY));
            context.DrawText(arrCodeFt, new Point(rightX - arrCodeFt.Width / 2.0, labelY));

            if (!string.IsNullOrWhiteSpace(depShort))
            {
                var ft = MakeText(depShort, normalTf, 10.5, mutedBrush);
                context.DrawText(ft, new Point(Math.Max(6.0, leftX - ft.Width / 2.0), labelY + 15.0));
            }
            if (!string.IsNullOrWhiteSpace(arrShort))
            {
                var ft = MakeText(arrShort, normalTf, 10.5, mutedBrush);
                context.DrawText(ft, new Point(Math.Min(width - ft.Width - 6.0, rightX - ft.Width / 2.0), labelY + 15.0));
            }
        }
        catch
        {
            // 描画例外は無視してアプリ継続を優先する
        }
    }

    private static FormattedText MakeText(string text, Typeface typeface, double size, IBrush brush)
    {
        var ft = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, size, brush);
        ft.SetFontFeatures(ThemePalette.TabularFontFeatures);
        return ft;
    }
}
