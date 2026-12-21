using AdsbRadar.Core.History;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Text;

namespace AdsbRadar.Windows.Rendering;

/// <summary>
/// 便詳細画面の高度履歴スパークラインを Win2D で描画する。
/// 欠測区間は線を引かず、枠内には数値ラベルを描かない（最高・最低・現在は枠外見出しで表示）。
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
            ds.DrawRectangle(1f, 1f, width - 2f, height - 2f, palette.StrongDivider, 2.0f);

            const float pad = 10f;
            int innerW = (int)Math.Max(10, width - pad * 2f);
            int innerH = (int)Math.Max(10, height - pad * 2f);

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
                    FontSize = 14f,
                    HorizontalAlignment = CanvasHorizontalAlignment.Center,
                    VerticalAlignment = CanvasVerticalAlignment.Center
                };
                ds.DrawText(
                    "履歴なし（受信を続けると蓄積される）",
                    width / 2f,
                    height / 2f,
                    palette.MutedText,
                    emptyFormat);
                return;
            }

            SparklinePoint? lastPoint = null;
            foreach (var segment in sparkline.Segments)
            {
                if (segment.Count == 0) continue;

                if (segment.Count == 1)
                {
                    var p = segment[0];
                    ds.FillRectangle(pad + p.X - 3.5f, pad + p.Y - 3.5f, 7f, 7f, palette.Foreground);
                    lastPoint = p;
                    continue;
                }

                for (int i = 1; i < segment.Count; i++)
                {
                    var prev = segment[i - 1];
                    var curr = segment[i];
                    ds.DrawLine(
                        pad + prev.X,
                        pad + prev.Y,
                        pad + curr.X,
                        pad + curr.Y,
                        palette.Foreground,
                        2.5f);
                }
                lastPoint = segment[^1];
            }

            if (lastPoint.HasValue)
            {
                var lp = lastPoint.Value;
                ds.FillRectangle(pad + lp.X - 4.5f, pad + lp.Y - 4.5f, 9f, 9f, palette.Foreground);
            }
        }
        catch
        {
            // 描画例外は無視してアプリ継続を優先する
        }
    }
}
