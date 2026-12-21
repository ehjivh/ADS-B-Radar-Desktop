using System.IO.Compression;
using System.Text;

namespace AdsbRadar.Core.Tests;

/// <summary>
/// 外部ファイルに依存せずコード内で最小の有効な MVT/PBF バイナリ（および gzip 版）を生成するビルダー。
/// 含まれるレイヤー：
///   - WA: 海域(5101 穴付きポリゴン), 湖沼(5231 ポリゴン), 河川ポリゴン(5201 除外対象)
///   - RdCL: 国道(保持), 市区町村道等(除外)
///   - AdmBdry: 行政界(保持)
///   - Anno: 注記(wantedLayers 外でスキップ)
/// </summary>
internal static class MvtFixtureBuilder
{
    public static byte[] BuildSampleTile()
    {
        var waLayer = BuildLayer(
            name: "WA",
            extent: 4096,
            keys: ["vt_code"],
            values: [EncodeIntValue(5101), EncodeIntValue(5231), EncodeIntValue(5201)],
            features:
            [
                // 海域（外周 + 内側の島の穴）
                BuildFeature(
                    geomType: 3,
                    tags: [0, 0],
                    geometry: EncodeMultiPolygon(
                        [(0, 0), (1000, 0), (1000, 1000), (0, 1000)],
                        [(200, 200), (400, 200), (400, 400), (200, 400)])),
                // 湖沼（保持対象）
                BuildFeature(
                    geomType: 3,
                    tags: [0, 1],
                    geometry: EncodeMultiPolygon(
                        [(1500, 1500), (1800, 1500), (1800, 1800), (1500, 1800)])),
                // 河川ポリゴン（5201 除外対象）
                BuildFeature(
                    geomType: 3,
                    tags: [0, 2],
                    geometry: EncodeMultiPolygon(
                        [(2000, 2000), (2100, 2000), (2100, 2500), (2000, 2500)])),
            ]);

        var roadLayer = BuildLayer(
            name: "RdCL",
            extent: 4096,
            keys: ["vt_code", "vt_rdctg"],
            values: [EncodeIntValue(2701), EncodeStringValue("国道"), EncodeStringValue("市区町村道等")],
            features:
            [
                // 国道（保持対象・共線点を含む）
                BuildFeature(
                    geomType: 2,
                    tags: [0, 0, 1, 1],
                    geometry: EncodeLineString([(100, 100), (200, 100), (300, 100), (400, 100)])),
                // 市区町村道等（除外対象）
                BuildFeature(
                    geomType: 2,
                    tags: [0, 0, 1, 2],
                    geometry: EncodeLineString([(500, 500), (600, 600)])),
            ]);

        var adminLayer = BuildLayer(
            name: "AdmBdry",
            extent: 4096,
            keys: ["vt_code"],
            values: [EncodeIntValue(1211)],
            features:
            [
                BuildFeature(
                    geomType: 2,
                    tags: [0, 0],
                    geometry: EncodeLineString([(0, 2048), (4096, 2048)])),
            ]);

        var annoLayer = BuildLayer(
            name: "Anno",
            extent: 4096,
            keys: ["vt_code"],
            values: [EncodeIntValue(1402)],
            features:
            [
                BuildFeature(
                    geomType: 1,
                    tags: [0, 0],
                    geometry: EncodePoint(512, 512)),
            ]);

        using var ms = new MemoryStream();
        WriteLengthDelimitedField(ms, 3, waLayer);
        WriteLengthDelimitedField(ms, 3, roadLayer);
        WriteLengthDelimitedField(ms, 3, adminLayer);
        WriteLengthDelimitedField(ms, 3, annoLayer);
        return ms.ToArray();
    }

    public static byte[] BuildSampleTileGzip()
    {
        var raw = BuildSampleTile();
        using var ms = new MemoryStream();
        using (var gzip = new GZipStream(ms, CompressionMode.Compress, leaveOpen: true))
        {
            gzip.Write(raw, 0, raw.Length);
        }

        return ms.ToArray();
    }

    private static byte[] BuildLayer(
        string name,
        int extent,
        IReadOnlyList<string> keys,
        IReadOnlyList<byte[]> values,
        IReadOnlyList<byte[]> features)
    {
        using var ms = new MemoryStream();
        WriteStringField(ms, 1, name);
        foreach (var feature in features)
        {
            WriteLengthDelimitedField(ms, 2, feature);
        }

        foreach (var key in keys)
        {
            WriteStringField(ms, 3, key);
        }

        foreach (var value in values)
        {
            WriteLengthDelimitedField(ms, 4, value);
        }

        WriteVarintField(ms, 5, (ulong)extent);
        return ms.ToArray();
    }

    private static byte[] BuildFeature(int geomType, IReadOnlyList<int> tags, byte[] geometry)
    {
        using var ms = new MemoryStream();
        using (var tagStream = new MemoryStream())
        {
            foreach (var t in tags)
            {
                WriteVarint(tagStream, (ulong)t);
            }

            WriteLengthDelimitedField(ms, 2, tagStream.ToArray());
        }

        WriteVarintField(ms, 3, (ulong)geomType);
        WriteLengthDelimitedField(ms, 4, geometry);
        return ms.ToArray();
    }

    private static byte[] EncodeStringValue(string s)
    {
        using var ms = new MemoryStream();
        WriteStringField(ms, 1, s);
        return ms.ToArray();
    }

    private static byte[] EncodeIntValue(long v)
    {
        using var ms = new MemoryStream();
        WriteVarintField(ms, 4, (ulong)v);
        return ms.ToArray();
    }

    private static byte[] EncodePoint(int x, int y)
    {
        using var ms = new MemoryStream();
        WriteVarint(ms, CommandWord(1, 1)); // MoveTo(1)
        WriteVarint(ms, ZigZagEncode(x));
        WriteVarint(ms, ZigZagEncode(y));
        return ms.ToArray();
    }

    private static byte[] EncodeLineString((int X, int Y)[] points)
    {
        using var ms = new MemoryStream();
        var cx = 0;
        var cy = 0;

        WriteVarint(ms, CommandWord(1, 1)); // MoveTo(1)
        WriteVarint(ms, ZigZagEncode(points[0].X - cx));
        WriteVarint(ms, ZigZagEncode(points[0].Y - cy));
        cx = points[0].X;
        cy = points[0].Y;

        if (points.Length > 1)
        {
            WriteVarint(ms, CommandWord(2, points.Length - 1)); // LineTo(n-1)
            for (var i = 1; i < points.Length; i++)
            {
                WriteVarint(ms, ZigZagEncode(points[i].X - cx));
                WriteVarint(ms, ZigZagEncode(points[i].Y - cy));
                cx = points[i].X;
                cy = points[i].Y;
            }
        }

        return ms.ToArray();
    }

    private static byte[] EncodeMultiPolygon(params (int X, int Y)[][] rings)
    {
        using var ms = new MemoryStream();
        var cx = 0;
        var cy = 0;

        foreach (var ring in rings)
        {
            WriteVarint(ms, CommandWord(1, 1)); // MoveTo(1)
            WriteVarint(ms, ZigZagEncode(ring[0].X - cx));
            WriteVarint(ms, ZigZagEncode(ring[0].Y - cy));
            cx = ring[0].X;
            cy = ring[0].Y;

            if (ring.Length > 1)
            {
                WriteVarint(ms, CommandWord(2, ring.Length - 1)); // LineTo(n-1)
                for (var i = 1; i < ring.Length; i++)
                {
                    WriteVarint(ms, ZigZagEncode(ring[i].X - cx));
                    WriteVarint(ms, ZigZagEncode(ring[i].Y - cy));
                    cx = ring[i].X;
                    cy = ring[i].Y;
                }
            }

            WriteVarint(ms, CommandWord(7, 1)); // ClosePath(1)
        }

        return ms.ToArray();
    }

    private static ulong CommandWord(int id, int count) =>
        (ulong)(((uint)count << 3) | ((uint)id & 0x7U));

    private static ulong ZigZagEncode(int value) =>
        (ulong)((long)(value << 1) ^ (long)(value >> 31));

    private static void WriteStringField(Stream stream, int fieldNumber, string value) =>
        WriteLengthDelimitedField(stream, fieldNumber, Encoding.UTF8.GetBytes(value));

    private static void WriteLengthDelimitedField(Stream stream, int fieldNumber, byte[] payload)
    {
        WriteVarint(stream, (ulong)((fieldNumber << 3) | 2));
        WriteVarint(stream, (ulong)payload.Length);
        stream.Write(payload, 0, payload.Length);
    }

    private static void WriteVarintField(Stream stream, int fieldNumber, ulong value)
    {
        WriteVarint(stream, (ulong)((fieldNumber << 3) | 0));
        WriteVarint(stream, value);
    }

    private static void WriteVarint(Stream stream, ulong value)
    {
        while (value >= 0x80UL)
        {
            stream.WriteByte((byte)((value & 0x7FUL) | 0x80UL));
            value >>= 7;
        }

        stream.WriteByte((byte)value);
    }
}
