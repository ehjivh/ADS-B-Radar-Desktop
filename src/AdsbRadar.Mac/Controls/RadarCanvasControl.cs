using System.Globalization;
using AdsbRadar.Core.Adsb;
using AdsbRadar.Core.Airports;
using AdsbRadar.Core.Geo;
using AdsbRadar.Core.Profiles;
using AdsbRadar.Core.Settings;
using AdsbRadar.Core.Tiles;
using AdsbRadar.Mac.Rendering;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace AdsbRadar.Mac.Controls;

public readonly record struct RadarGeometry(double CenterX, double CenterY, double RadiusPx);

/// <summary>
/// レーダー円盤（背景地図・距離リング・方位目盛り・空港/滑走路・航跡・速度ベクトル・航空機・3段ピルラベル・出典）を
/// Avalonia の DrawingContext で描画するカスタムコントロール（Windows 版 RadarRenderer 準拠）。
/// </summary>
public sealed class RadarCanvasControl : Control
{
    private AirspaceProfile _profile = ProfileCatalog.Builtins[0];
    private int _rangeKm = ProfileCatalog.Builtins[0].DefaultRangeKm;
    private IReadOnlyList<AircraftRecord> _aircraft = [];
    private string? _selectedHex;
    private AppSettings _settings = new();
    private MapBackgroundScene? _mapScene;
    private bool _isMapGenerating;
    private AirportDataset? _airportDataset;
    private ThemePalette _palette = ThemePalette.Light;
    private IReadOnlyDictionary<string, IReadOnlyList<LatLon>>? _trails;
    private List<RadarAircraftItem> _lastItems = [];

    public static RadarGeometry ComputeGeometry(double width, double height)
    {
        double topMargin = 34.0;
        double bottomMargin = 20.0;
        double usableW = Math.Max(80.0, width - 36.0);
        double usableH = Math.Max(80.0, height - topMargin - bottomMargin);
        double radius = Math.Max(40.0, Math.Min(usableW, usableH) / 2.0 - 4.0);
        double cx = width / 2.0;
        double cy = topMargin + usableH / 2.0;
        return new RadarGeometry(cx, cy, radius);
    }

    public static List<RadarAircraftItem> BuildScreenItems(
        IReadOnlyList<AircraftRecord> aircraft,
        AirspaceProfile profile,
        int rangeKm,
        RadarGeometry geometry)
    {
        var items = new List<RadarAircraftItem>(aircraft.Count);
        foreach (var ac in aircraft)
        {
            var pt = RadarProjection.LatLonToScreen(
                profile.Lat,
                profile.Lon,
                ac.Lat,
                ac.Lon,
                rangeKm,
                geometry.CenterX,
                geometry.CenterY,
                geometry.RadiusPx);
            items.Add(new RadarAircraftItem(ac, pt.X, pt.Y));
        }
        return items;
    }

    public void Update(
        AirspaceProfile profile,
        int rangeKm,
        IReadOnlyList<AircraftRecord> aircraft,
        string? selectedHex,
        AppSettings settings,
        MapBackgroundScene? mapScene,
        bool isMapGenerating,
        AirportDataset? airportDataset,
        ThemePalette palette,
        IReadOnlyDictionary<string, IReadOnlyList<LatLon>>? trails = null)
    {
        _profile = profile;
        _rangeKm = rangeKm;
        _aircraft = aircraft;
        _selectedHex = selectedHex;
        _settings = settings;
        _mapScene = mapScene;
        _isMapGenerating = isMapGenerating;
        _airportDataset = airportDataset;
        _palette = palette;
        _trails = trails;
        InvalidateVisual();
    }

    public AircraftRecord? HitTest(Point point, double hitRadius = 24.0)
    {
        double width = Bounds.Width;
        double height = Bounds.Height;
        if (width <= 1.0 || height <= 1.0)
        {
            return null;
        }

        var items = _lastItems.Count == _aircraft.Count
            ? _lastItems
            : BuildScreenItems(_aircraft, _profile, _rangeKm, ComputeGeometry(width, height));

        AircraftRecord? best = null;
        double bestDistSq = hitRadius * hitRadius;
        foreach (var item in items)
        {
            double dx = item.ScreenX - point.X;
            double dy = item.ScreenY - point.Y;
            double distSq = dx * dx + dy * dy;
            if (distSq <= bestDistSq)
            {
                bestDistSq = distSq;
                best = item.Aircraft;
            }
        }
        return best;
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        double width = Bounds.Width;
        double height = Bounds.Height;
        if (width <= 1.0 || height <= 1.0)
        {
            return;
        }

        try
        {
            var palette = _palette;
            var bgBrush = new SolidColorBrush(palette.Background);
            var landBrush = new SolidColorBrush(palette.LandFill);
            var fgBrush = new SolidColorBrush(palette.Foreground);
            var labelGrayBrush = new SolidColorBrush(palette.LabelGray);
            var mutedBrush = new SolidColorBrush(palette.MutedText);
            var accentBrush = new SolidColorBrush(palette.Accent);
            var selectedBrush = new SolidColorBrush(palette.SelectedAircraft);
            var airportBrush = new SolidColorBrush(palette.AirportColor);
            var staleBrush = new SolidColorBrush(palette.AircraftStale);
            var surfaceBrush = new SolidColorBrush(palette.Surface);
            var pillFillBrush = new SolidColorBrush(palette.LabelPillFill);
            var pillBorderBrush = new SolidColorBrush(palette.LabelPillBorder);

            context.DrawRectangle(bgBrush, null, new Rect(0, 0, width, height));

            var geom = ComputeGeometry(width, height);
            double cx = geom.CenterX;
            double cy = geom.CenterY;
            double radius = geom.RadiusPx;
            var center = new Point(cx, cy);
            var clipGeo = new EllipseGeometry(new Rect(cx - radius, cy - radius, radius * 2.0, radius * 2.0));

            var fontFamily = ThemePalette.DefaultFontFamily;
            var normalTypeface = new Typeface(fontFamily, FontStyle.Normal, FontWeight.Normal);
            var semiBoldTypeface = new Typeface(fontFamily, FontStyle.Normal, FontWeight.SemiBold);
            var boldTypeface = new Typeface(fontFamily, FontStyle.Normal, FontWeight.Bold);

            // 1. レーダー円盤の陸地面塗り＋背景地図（円盤内へクリップ）
            context.DrawEllipse(landBrush, null, center, radius, radius);
            if (_mapScene is not null && _mapScene.Features.Count > 0 && _mapScene.RadiusPx > 1.0)
            {
                using (context.PushGeometryClip(clipGeo))
                {
                    DrawMapScene(context, _mapScene, cx, cy, radius, palette);
                }
            }

            // 2. 距離リング（切りのよい刻み・破線低不透明度）とレンジ数値（北東 45 度軸）
            var outerRingPen = new Pen(new SolidColorBrush(palette.RangeRingOuter), 1.5);
            var innerRingPen = new Pen(new SolidColorBrush(palette.RangeRing), 1.0, dashStyle: new DashStyle([4.0, 4.0], 0.0));
            var ringDistances = RadarProjection.GetRangeRingDistancesKm(_rangeKm);
            for (int i = 0; i < ringDistances.Count; i++)
            {
                int kmValue = ringDistances[i];
                bool isOuter = kmValue == _rangeKm;
                double rr = radius * kmValue / _rangeKm;
                context.DrawEllipse(null, isOuter ? outerRingPen : innerRingPen, center, rr, rr);

                var pt = AdsbFiClient.RingLabelPoint(cx, cy, rr);
                var ringText = isOuter ? $"{kmValue} km" : $"{kmValue}";
                DrawHaloText(
                    context,
                    ringText,
                    pt.X - 16.0,
                    pt.Y + 2.0,
                    normalTypeface,
                    11.5,
                    mutedBrush,
                    landBrush,
                    strongHalo: false);
            }

            // 3. 方位目盛り（30°刻み）と外周外側の北表示「N」
            var cardinalTickPen = new Pen(new SolidColorBrush(palette.RangeRingOuter), 1.6);
            var minorTickPen = new Pen(new SolidColorBrush(palette.RangeRing), 1.0);
            for (int deg = 0; deg < 360; deg += 30)
            {
                double rad = deg * Math.PI / 180.0;
                bool isCardinal = deg % 90 == 0;
                double tickLen = isCardinal ? 12.0 : 7.0;
                double x1 = cx + radius * Math.Sin(rad);
                double y1 = cy - radius * Math.Cos(rad);
                double x2 = cx + (radius - tickLen) * Math.Sin(rad);
                double y2 = cy - (radius - tickLen) * Math.Cos(rad);
                context.DrawLine(isCardinal ? cardinalTickPen : minorTickPen, new Point(x1, y1), new Point(x2, y2));
            }

            var northFt = MakeText("N", boldTypeface, 16.0, fgBrush);
            context.DrawText(northFt, new Point(cx - northFt.Width / 2.0, cy - radius - 24.0));

            // 中心マーク（アクセント色の十字＋小円）
            var centerCrossPen = new Pen(accentBrush, 1.4);
            context.DrawLine(centerCrossPen, new Point(cx - 6.0, cy), new Point(cx + 6.0, cy));
            context.DrawLine(centerCrossPen, new Point(cx, cy - 6.0), new Point(cx, cy + 6.0));
            context.DrawEllipse(accentBrush, null, center, 2.5, 2.5);

            // 4. 航空機スクリーン座標とラベル配置（優先順位・衝突回避）
            var items = BuildScreenItems(_aircraft, _profile, _rangeKm, geom);
            _lastItems = items;
            var bounds = new LabelBounds(4, 4, Math.Max(10, width - 8), Math.Max(10, height - 8));
            var placedLabels = AdsbFiClient.PlaceLabels(
                items,
                _settings.MaxLabels,
                _selectedHex,
                _settings.Units,
                lines => MeasureLines(lines, normalTypeface, 12.0, fgBrush),
                bounds);

            // 5. 空港・滑走路オーバーレイ（航空図風・紺系）
            if (_settings.ShowAirports && _airportDataset is not null)
            {
                DrawAirports(
                    context,
                    _airportDataset,
                    _profile,
                    _rangeKm,
                    cx,
                    cy,
                    radius,
                    placedLabels,
                    semiBoldTypeface,
                    airportBrush,
                    landBrush);
            }

            // 6. 直近航跡点列（円盤クリップ内・既存履歴バッファの範囲のみ）
            if (_trails is not null && _trails.Count > 0)
            {
                using (context.PushGeometryClip(clipGeo))
                {
                    DrawAircraftTrails(context, items, _trails, _profile, _rangeKm, geom, _selectedHex, palette);
                }
            }

            // 7. 速度ベクトル線（飛行中のみ・円盤クリップ内）
            using (context.PushGeometryClip(clipGeo))
            {
                DrawVelocityVectors(context, items, _rangeKm, cx, cy, radius, _selectedHex, palette);
            }

            // 8. 引き出し線（機体記号・ラベルの下層）
            var normalLeaderPen = new Pen(new SolidColorBrush(Color.FromArgb(170, palette.LabelGray.R, palette.LabelGray.G, palette.LabelGray.B)), 1.0);
            var selectedLeaderPen = new Pen(selectedBrush, 1.2);
            foreach (var label in placedLabels)
            {
                if (!label.HasLeader) continue;
                var ac = items[label.ItemIndex].Aircraft;
                bool isSelected = !string.IsNullOrEmpty(_selectedHex)
                    && string.Equals(ac.Hex, _selectedHex, StringComparison.OrdinalIgnoreCase);
                var (tx, ty) = ClosestPointOnRect(
                    label.AnchorX,
                    label.AnchorY,
                    label.X,
                    label.Y,
                    label.Width,
                    label.Height);
                context.DrawLine(
                    isSelected ? selectedLeaderPen : normalLeaderPen,
                    new Point(label.AnchorX, label.AnchorY),
                    new Point(tx, ty));
            }

            // 9. 航空機記号（飛行中は高度色塗り三角形、地上機は灰色四角、選択中はマゼンタ二重枠）
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                var ac = item.Aircraft;
                bool isSelected = !string.IsNullOrEmpty(_selectedHex)
                    && string.Equals(ac.Hex, _selectedHex, StringComparison.OrdinalIgnoreCase);
                Color fillCol = isSelected
                    ? palette.SelectedAircraft
                    : (ac.Freshness == AircraftFreshness.Stale
                        ? palette.AircraftStale
                        : palette.ResolveAltitudeColor(ac.IsGround, ac.AltitudeFt));
                Color outlineCol = palette.IsDark ? palette.Background : palette.Surface;
                DrawAircraftSymbol(context, item.ScreenX, item.ScreenY, ac, isSelected, fillCol, outlineCol);
            }

            // 10. 3段ラベル（半透明ピル＋細枠、衝突回避・引き出し線は維持）
            var normalPillPen = new Pen(pillBorderBrush, 1.0);
            var selectedPillPen = new Pen(selectedBrush, 1.3);
            foreach (var label in placedLabels)
            {
                var ac = items[label.ItemIndex].Aircraft;
                bool isSelected = !string.IsNullOrEmpty(_selectedHex)
                    && string.Equals(ac.Hex, _selectedHex, StringComparison.OrdinalIgnoreCase);
                IBrush titleBrush = isSelected
                    ? selectedBrush
                    : (ac.Freshness == AircraftFreshness.Stale ? staleBrush : fgBrush);
                IBrush subBrush = ac.Freshness == AircraftFreshness.Stale ? staleBrush : labelGrayBrush;
                var pillRect = new RoundedRect(
                    new Rect(label.X, label.Y, label.Width, label.Height),
                    ThemePalette.CornerRadiusPx,
                    ThemePalette.CornerRadiusPx);

                context.DrawRectangle(pillFillBrush, isSelected ? selectedPillPen : normalPillPen, pillRect);

                double ly = label.Y + 2.0;
                for (int lineIdx = 0; lineIdx < label.Lines.Count; lineIdx++)
                {
                    bool isTitle = lineIdx == 0;
                    var tf = isTitle ? (isSelected ? boldTypeface : semiBoldTypeface) : normalTypeface;
                    var textFt = MakeText(label.Lines[lineIdx], tf, 12.0, isTitle ? titleBrush : subBrush);
                    context.DrawText(textFt, new Point(label.X + 4.0, ly));
                    ly += 15.0;
                }
            }

            // 11. 地図未取得／背景生成中ガイダンス
            if (_isMapGenerating)
            {
                DrawCenteredHaloText(
                    context,
                    "背景地図を生成中…",
                    cx,
                    cy + 28.0,
                    normalTypeface,
                    16.0,
                    labelGrayBrush,
                    landBrush,
                    strongHalo: true);
            }
            else if (_mapScene is null || _mapScene.LoadedTileCount == 0)
            {
                DrawCenteredHaloText(
                    context,
                    "地図未取得。設定から更新できます",
                    cx,
                    cy + 28.0,
                    normalTypeface,
                    16.0,
                    labelGrayBrush,
                    landBrush,
                    strongHalo: true);
            }

            // 12. 出典表示（右下常設・補助文字色）
            DrawRightAlignedHaloText(
                context,
                "地図: 国土地理院 最適化ベクトルタイル（加工）",
                width - 10.0,
                height - 34.0,
                normalTypeface,
                11.0,
                mutedBrush,
                bgBrush);
            DrawRightAlignedHaloText(
                context,
                "航空機: adsb.fi Open Data",
                width - 10.0,
                height - 19.0,
                normalTypeface,
                11.0,
                mutedBrush,
                bgBrush);
        }
        catch
        {
            // 描画例外でアプリ全体が落ちないように保護する
        }
    }

    private static void DrawMapScene(
        DrawingContext context,
        MapBackgroundScene scene,
        double cx,
        double cy,
        double radius,
        ThemePalette palette)
    {
        double scale = radius / scene.RadiusPx;
        var waterBrush = new SolidColorBrush(palette.WaterFill);
        // 隣接タイル境界のアンチエイリアス細隙間を防ぐため水域と同色の細線を併用する
        var waterSeamPen = new Pen(waterBrush, 0.8);
        var adminPen = new Pen(new SolidColorBrush(palette.AdminBoundary), 0.85, dashStyle: new DashStyle([4.0, 4.0], 0.0));
        var riverPen = new Pen(new SolidColorBrush(palette.RiverLine), 1.0);
        var railPen = new Pen(new SolidColorBrush(palette.RailLine), 1.1, dashStyle: new DashStyle([5.0, 3.0], 0.0));
        var roadPen = new Pen(new SolidColorBrush(palette.RoadLine), 0.9);
        var coastPen = new Pen(new SolidColorBrush(palette.Coastline), 1.5);

        foreach (var feature in scene.Features)
        {
            if (feature.Paths.Count == 0) continue;

            switch (feature.Kind)
            {
                case MapRenderKind.WaterFill:
                {
                    var geo = new StreamGeometry();
                    bool anyFigure = false;
                    using (var gc = geo.Open())
                    {
                        // Even-Odd 規則で島や中州の穴を正しく抜く（BeginFigure より前に設定）
                        gc.SetFillRule(FillRule.EvenOdd);
                        foreach (var path in feature.Paths)
                        {
                            if (path.Points.Count < 3) continue;
                            WritePathToGeometry(gc, path.Points, scene.CenterX, scene.CenterY, cx, cy, scale, isFilled: true, isClosed: true);
                            anyFigure = true;
                        }
                    }
                    if (anyFigure)
                    {
                        context.DrawGeometry(waterBrush, waterSeamPen, geo);
                    }
                    break;
                }
                case MapRenderKind.AdminBoundary:
                    DrawPolylinePaths(context, feature.Paths, scene.CenterX, scene.CenterY, cx, cy, scale, adminPen);
                    break;
                case MapRenderKind.RiverLine:
                    DrawPolylinePaths(context, feature.Paths, scene.CenterX, scene.CenterY, cx, cy, scale, riverPen);
                    break;
                case MapRenderKind.RailLine:
                    DrawPolylinePaths(context, feature.Paths, scene.CenterX, scene.CenterY, cx, cy, scale, railPen);
                    break;
                case MapRenderKind.RoadLine:
                    DrawPolylinePaths(context, feature.Paths, scene.CenterX, scene.CenterY, cx, cy, scale, roadPen);
                    break;
                case MapRenderKind.Coastline:
                    DrawPolylinePaths(context, feature.Paths, scene.CenterX, scene.CenterY, cx, cy, scale, coastPen);
                    break;
            }
        }
    }

    private static void DrawAircraftTrails(
        DrawingContext context,
        IReadOnlyList<RadarAircraftItem> items,
        IReadOnlyDictionary<string, IReadOnlyList<LatLon>> trails,
        AirspaceProfile profile,
        int rangeKm,
        RadarGeometry geom,
        string? selectedHex,
        ThemePalette palette)
    {
        foreach (var item in items)
        {
            var ac = item.Aircraft;
            if (!trails.TryGetValue(ac.Hex, out var coords) || coords.Count < 2)
            {
                continue;
            }

            bool isSelected = !string.IsNullOrEmpty(selectedHex)
                && string.Equals(ac.Hex, selectedHex, StringComparison.OrdinalIgnoreCase);
            Color baseColor = isSelected
                ? palette.SelectedAircraft
                : (ac.Freshness == AircraftFreshness.Stale
                    ? palette.AircraftStale
                    : palette.ResolveAltitudeColor(ac.IsGround, ac.AltitudeFt));

            // 最終点は現在位置と重複しやすいので直前まで描く
            int count = coords.Count - 1;
            for (int i = 0; i < count; i++)
            {
                var pt = RadarProjection.LatLonToScreen(
                    profile.Lat,
                    profile.Lon,
                    coords[i].Latitude,
                    coords[i].Longitude,
                    rangeKm,
                    geom.CenterX,
                    geom.CenterY,
                    geom.RadiusPx);
                double dx = pt.X - item.ScreenX;
                double dy = pt.Y - item.ScreenY;
                if (dx * dx + dy * dy < 16.0) continue;

                double t = count <= 1 ? 1.0 : (double)i / (count - 1);
                byte alpha = (byte)(38 + t * 102); // 約 15%〜55%
                double dotR = isSelected ? 2.1 : 1.7;
                var dotBrush = new SolidColorBrush(Color.FromArgb(alpha, baseColor.R, baseColor.G, baseColor.B));
                context.DrawEllipse(dotBrush, null, new Point(pt.X, pt.Y), dotR, dotR);
            }
        }
    }

    private static void DrawVelocityVectors(
        DrawingContext context,
        IReadOnlyList<RadarAircraftItem> items,
        int rangeKm,
        double cx,
        double cy,
        double radius,
        string? selectedHex,
        ThemePalette palette)
    {
        foreach (var item in items)
        {
            var ac = item.Aircraft;
            if (ac.IsGround || !ac.GroundSpeedKt.HasValue || !ac.TrackDeg.HasValue)
            {
                continue;
            }

            var end = RadarProjection.ComputeVelocityVectorEnd(
                item.ScreenX,
                item.ScreenY,
                ac.GroundSpeedKt.Value,
                ac.TrackDeg.Value,
                rangeKm,
                radius);
            if (!end.HasValue)
            {
                continue;
            }

            var clipped = AirportCatalog.ClipSegmentToCircle(
                item.ScreenX - cx,
                item.ScreenY - cy,
                end.Value.X - cx,
                end.Value.Y - cy,
                radius);
            if (!clipped.HasValue)
            {
                continue;
            }

            bool isSelected = !string.IsNullOrEmpty(selectedHex)
                && string.Equals(ac.Hex, selectedHex, StringComparison.OrdinalIgnoreCase);
            Color baseColor = isSelected
                ? palette.SelectedAircraft
                : (ac.Freshness == AircraftFreshness.Stale
                    ? palette.AircraftStale
                    : palette.ResolveAltitudeColor(false, ac.AltitudeFt));
            var penColor = Color.FromArgb(isSelected ? (byte)220 : (byte)178, baseColor.R, baseColor.G, baseColor.B);
            var vecPen = new Pen(new SolidColorBrush(penColor), isSelected ? 1.8 : 1.4, lineCap: PenLineCap.Round);
            context.DrawLine(
                vecPen,
                new Point(cx + clipped.Value.X1, cy + clipped.Value.Y1),
                new Point(cx + clipped.Value.X2, cy + clipped.Value.Y2));
        }
    }

    private static void WritePathToGeometry(
        StreamGeometryContext gc,
        IReadOnlyList<PointD> points,
        double sceneCx,
        double sceneCy,
        double cx,
        double cy,
        double scale,
        bool isFilled,
        bool isClosed)
    {
        double x0 = cx + (points[0].X - sceneCx) * scale;
        double y0 = cy + (points[0].Y - sceneCy) * scale;
        gc.BeginFigure(new Point(x0, y0), isFilled);
        for (int i = 1; i < points.Count; i++)
        {
            double xi = cx + (points[i].X - sceneCx) * scale;
            double yi = cy + (points[i].Y - sceneCy) * scale;
            gc.LineTo(new Point(xi, yi));
        }
        gc.EndFigure(isClosed);
    }

    private static void DrawPolylinePaths(
        DrawingContext context,
        IReadOnlyList<MapVectorPath> paths,
        double sceneCx,
        double sceneCy,
        double cx,
        double cy,
        double scale,
        IPen pen)
    {
        foreach (var path in paths)
        {
            if (path.Points.Count < 2) continue;
            var geo = new StreamGeometry();
            using (var gc = geo.Open())
            {
                WritePathToGeometry(gc, path.Points, sceneCx, sceneCy, cx, cy, scale, isFilled: false, isClosed: path.Closed);
            }
            context.DrawGeometry(null, pen, geo);
        }
    }

    private static void DrawAirports(
        DrawingContext context,
        AirportDataset dataset,
        AirspaceProfile profile,
        int rangeKm,
        double cx,
        double cy,
        double radius,
        IReadOnlyList<PlacedLabel> aircraftLabels,
        Typeface typeface,
        IBrush airportBrush,
        IBrush haloBrush)
    {
        var visible = AirportCatalog.GetVisibleAirports(
            dataset,
            rangeKm,
            (lat, lon) => RadarProjection.DistanceAndBearing(profile.Lat, profile.Lon, lat, lon).DistanceKm);

        var occupied = new List<LabelBounds>(aircraftLabels.Count + visible.Count);
        foreach (var al in aircraftLabels)
        {
            occupied.Add(new LabelBounds(al.X, al.Y, al.Width, al.Height));
        }

        var runwayPen = new Pen(airportBrush, 3.0);
        var markerPen = new Pen(airportBrush, 1.5);

        foreach (var item in visible)
        {
            var pt = RadarProjection.LatLonToScreen(
                profile.Lat, profile.Lon, item.Airport.Lat, item.Airport.Lon, rangeKm, cx, cy, radius);

            // 10 km レンジ時は滑走路中心線を円盤内にクリップして描画する
            if (item.Mode == AirportDisplayMode.Runway && item.Runways is not null)
            {
                foreach (var rwy in item.Runways)
                {
                    var p1 = RadarProjection.LatLonToScreen(
                        profile.Lat, profile.Lon, rwy.LeLat, rwy.LeLon, rangeKm, cx, cy, radius);
                    var p2 = RadarProjection.LatLonToScreen(
                        profile.Lat, profile.Lon, rwy.HeLat, rwy.HeLon, rangeKm, cx, cy, radius);
                    var clipped = AirportCatalog.ClipSegmentToCircle(
                        p1.X - cx, p1.Y - cy, p2.X - cx, p2.Y - cy, radius);
                    if (clipped is not null)
                    {
                        context.DrawLine(
                            runwayPen,
                            new Point(cx + clipped.Value.X1, cy + clipped.Value.Y1),
                            new Point(cx + clipped.Value.X2, cy + clipped.Value.Y2));
                    }
                }
            }

            double dx = pt.X - cx;
            double dy = pt.Y - cy;
            if (dx * dx + dy * dy > radius * radius) continue;

            // 航空図風の空港記号（円＋4方向小目盛り＋中心点）
            context.DrawEllipse(null, markerPen, new Point(pt.X, pt.Y), 5.0, 5.0);
            context.DrawLine(markerPen, new Point(pt.X - 7.5, pt.Y), new Point(pt.X - 5.0, pt.Y));
            context.DrawLine(markerPen, new Point(pt.X + 5.0, pt.Y), new Point(pt.X + 7.5, pt.Y));
            context.DrawLine(markerPen, new Point(pt.X, pt.Y - 7.5), new Point(pt.X, pt.Y - 5.0));
            context.DrawLine(markerPen, new Point(pt.X, pt.Y + 5.0), new Point(pt.X, pt.Y + 7.5));
            context.DrawEllipse(airportBrush, null, new Point(pt.X, pt.Y), 1.6, 1.6);

            if (!item.LabelAllowed || string.IsNullOrWhiteSpace(item.Label)) continue;

            var ft = MakeText(item.Label, typeface, 11.0, airportBrush);
            var rect = new LabelBounds(pt.X + 9.0, pt.Y - ft.Height / 2.0, ft.Width + 2.0, ft.Height + 2.0);
            if (occupied.Any(o => Intersects(o, rect))) continue;

            occupied.Add(rect);
            DrawHaloText(
                context,
                item.Label,
                rect.X,
                rect.Y,
                typeface,
                11.0,
                airportBrush,
                haloBrush,
                strongHalo: false);
        }
    }

    private static void DrawAircraftSymbol(
        DrawingContext context,
        double x,
        double y,
        AircraftRecord ac,
        bool isSelected,
        Color fillColor,
        Color outlineColor)
    {
        const double size = 9.0;
        var fillBrush = new SolidColorBrush(fillColor);
        var outlinePen = new Pen(new SolidColorBrush(outlineColor), 1.1);

        if (ac.IsGround)
        {
            double half = size * 0.72;
            var rect = new Rect(x - half, y - half, half * 2.0, half * 2.0);
            context.DrawRectangle(fillBrush, outlinePen, rect);
            if (isSelected)
            {
                double inner = half + 4.5;
                double outer = half + 8.5;
                context.DrawRectangle(null, new Pen(fillBrush, 1.8), new Rect(x - inner, y - inner, inner * 2.0, inner * 2.0));
                context.DrawRectangle(null, new Pen(fillBrush, 1.2), new Rect(x - outer, y - outer, outer * 2.0, outer * 2.0));
            }
            return;
        }

        double headingDeg = ac.TrackDeg ?? 0.0;
        var nose = Polar(x, y, headingDeg, size * 1.35);
        var left = Polar(x, y, headingDeg - 140.0, size * 0.95);
        var right = Polar(x, y, headingDeg + 140.0, size * 0.95);

        var geo = new StreamGeometry();
        using (var gc = geo.Open())
        {
            gc.BeginFigure(nose, isFilled: true);
            gc.LineTo(left);
            gc.LineTo(right);
            gc.EndFigure(isClosed: true);
        }
        context.DrawGeometry(fillBrush, outlinePen, geo);

        if (isSelected)
        {
            var center = new Point(x, y);
            context.DrawEllipse(null, new Pen(fillBrush, 1.9), center, size * 1.85, size * 1.85);
            context.DrawEllipse(null, new Pen(fillBrush, 1.3), center, size * 1.85 + 4.5, size * 1.85 + 4.5);
        }
    }

    private static Point Polar(double cx, double cy, double degFromNorth, double radius)
    {
        double rad = degFromNorth * Math.PI / 180.0;
        return new Point(cx + radius * Math.Sin(rad), cy - radius * Math.Cos(rad));
    }

    private static (double Width, double Height) MeasureLines(
        IReadOnlyList<string> lines,
        Typeface typeface,
        double fontSize,
        IBrush brush)
    {
        double maxW = 0;
        foreach (string line in lines)
        {
            var ft = MakeText(line, typeface, fontSize, brush);
            if (ft.Width > maxW) maxW = ft.Width;
        }
        double h = Math.Max(15.0, lines.Count * 15.0);
        return (Math.Max(28.0, maxW), h);
    }

    private static void DrawHaloText(
        DrawingContext context,
        string text,
        double x,
        double y,
        Typeface typeface,
        double size,
        IBrush fg,
        IBrush halo,
        bool strongHalo)
    {
        var haloFt = MakeText(text, typeface, size, halo);
        var fgFt = MakeText(text, typeface, size, fg);

        if (strongHalo)
        {
            context.DrawText(haloFt, new Point(x - 1.5, y));
            context.DrawText(haloFt, new Point(x + 1.5, y));
            context.DrawText(haloFt, new Point(x, y - 1.5));
            context.DrawText(haloFt, new Point(x, y + 1.5));
        }
        context.DrawText(haloFt, new Point(x - 1.0, y - 1.0));
        context.DrawText(haloFt, new Point(x + 1.0, y - 1.0));
        context.DrawText(haloFt, new Point(x - 1.0, y + 1.0));
        context.DrawText(haloFt, new Point(x + 1.0, y + 1.0));
        context.DrawText(fgFt, new Point(x, y));
    }

    private static void DrawCenteredHaloText(
        DrawingContext context,
        string text,
        double cx,
        double cy,
        Typeface typeface,
        double size,
        IBrush fg,
        IBrush halo,
        bool strongHalo)
    {
        var measure = MakeText(text, typeface, size, fg);
        DrawHaloText(
            context,
            text,
            cx - measure.Width / 2.0,
            cy - measure.Height / 2.0,
            typeface,
            size,
            fg,
            halo,
            strongHalo);
    }

    private static void DrawRightAlignedHaloText(
        DrawingContext context,
        string text,
        double rightX,
        double y,
        Typeface typeface,
        double size,
        IBrush fg,
        IBrush halo)
    {
        var measure = MakeText(text, typeface, size, fg);
        DrawHaloText(context, text, rightX - measure.Width, y, typeface, size, fg, halo, strongHalo: false);
    }

    private static FormattedText MakeText(string text, Typeface typeface, double size, IBrush brush)
    {
        var ft = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, size, brush);
        ft.SetFontFeatures(ThemePalette.TabularFontFeatures);
        return ft;
    }

    private static (double X, double Y) ClosestPointOnRect(
        double px, double py, double rx, double ry, double rw, double rh)
    {
        double cx = Math.Clamp(px, rx, rx + rw);
        double cy = Math.Clamp(py, ry, ry + rh);
        return (cx, cy);
    }

    private static bool Intersects(LabelBounds a, LabelBounds b) =>
        a.X < b.X + b.Width && a.X + a.Width > b.X && a.Y < b.Y + b.Height && a.Y + a.Height > b.Y;
}
