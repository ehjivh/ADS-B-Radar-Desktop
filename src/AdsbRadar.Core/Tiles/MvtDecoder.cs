using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace AdsbRadar.Core.Tiles;

/// <summary>
/// MVT 地物のジオメトリ種別（Mapbox Vector Tile 仕様 4.2）。
/// </summary>
public enum MvtGeometryType
{
    Unknown = 0,
    Point = 1,
    LineString = 2,
    Polygon = 3,
}

/// <summary>
/// デコード済みの単一ジオメトリパス。座標はタイル extent 単位の平坦配列 [x0, y0, x1, y1, ...]。
/// </summary>
public sealed record MvtPath(double[] Points, bool Closed);

/// <summary>
/// デコード済みの MVT 地物。表示・絞り込みに必要な属性（vt_code / vt_rdctg）のみ保持する。
/// </summary>
public sealed record MvtFeature(
    MvtGeometryType GeometryType,
    int? VtCode,
    string? RoadCategory,
    IReadOnlyList<MvtPath> Paths);

/// <summary>
/// デコード済みの MVT レイヤー。
/// </summary>
public sealed record MvtLayer(
    string Name,
    int Extent,
    IReadOnlyList<MvtFeature> Features);

/// <summary>
/// MVT/PBF デコード結果。PresentLayers はスキップしたレイヤーも含む全存在レイヤー名。
/// </summary>
public sealed record MvtDecodeResult(
    IReadOnlyDictionary<string, MvtLayer> Layers,
    IReadOnlyList<string> PresentLayers);

/// <summary>
/// 外部依存なしの Mapbox Vector Tile（MVT/PBF）デコーダ。
/// Kindle 版 adsbradar_mvt.lua の移植であり、gzip 圧縮タイルの自動展開に対応する。
/// </summary>
public static class MvtDecoder
{
    public const int DefaultExtent = 4096;

    /// <summary>
    /// MVT/PBF バイト列をデコードする。先頭 2 バイトが gzip マジック（0x1F, 0x8B）の場合は自動展開する。
    /// wantedLayers が指定された場合、含まれないレイヤーは PresentLayers への名前記録のみ行い地物解析を省略する。
    /// </summary>
    public static MvtDecodeResult Decode(
        ReadOnlySpan<byte> data,
        IReadOnlySet<string>? wantedLayers = null)
    {
        byte[] buffer = IsGzip(data) ? DecompressGzip(data) : data.ToArray();
        var layers = new Dictionary<string, MvtLayer>(StringComparer.Ordinal);
        var present = new List<string>();

        IterFields(buffer, 0, buffer.Length, (field, wire, _, vStart, vEnd) =>
        {
            if (field == 3 && wire == 2)
            {
                var (name, layer) = ParseLayer(buffer, vStart, vEnd, wantedLayers);
                if (name is not null)
                {
                    present.Add(name);
                    if (layer is not null)
                    {
                        layers[name] = layer;
                    }
                }
            }
        });

        return new MvtDecodeResult(layers, present);
    }

    private static bool IsGzip(ReadOnlySpan<byte> data) =>
        data.Length >= 2 && data[0] == 0x1F && data[1] == 0x8B;

    private static byte[] DecompressGzip(ReadOnlySpan<byte> compressed)
    {
        using var input = new MemoryStream(compressed.ToArray(), writable: false);
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        gzip.CopyTo(output);
        return output.ToArray();
    }

    private static (string? Name, MvtLayer? Layer) ParseLayer(
        byte[] buf,
        int start,
        int end,
        IReadOnlySet<string>? wantedLayers)
    {
        string? name = null;
        var extent = DefaultExtent;
        var keys = new List<string>();
        var values = new List<object?>();
        var featureRanges = new List<(int Start, int End)>();

        IterFields(buf, start, end, (field, wire, v, vStart, vEnd) =>
        {
            switch (field)
            {
                case 1 when wire == 2:
                    name = Encoding.UTF8.GetString(buf, vStart, vEnd - vStart);
                    break;
                case 2 when wire == 2:
                    featureRanges.Add((vStart, vEnd));
                    break;
                case 3 when wire == 2:
                    keys.Add(Encoding.UTF8.GetString(buf, vStart, vEnd - vStart));
                    break;
                case 4 when wire == 2:
                    values.Add(ParseValue(buf, vStart, vEnd));
                    break;
                case 5 when wire == 0:
                    extent = (int)v;
                    break;
            }
        });

        if (name is null)
        {
            return (null, null);
        }

        if (wantedLayers is not null && !wantedLayers.Contains(name))
        {
            return (name, null);
        }

        var features = new List<MvtFeature>(featureRanges.Count);
        foreach (var (fs, fe) in featureRanges)
        {
            var geomType = MvtGeometryType.Unknown;
            var tags = new List<int>();
            List<MvtPath>? paths = null;

            IterFields(buf, fs, fe, (field, wire, v, vStart, vEnd) =>
            {
                if (field == 2)
                {
                    if (wire == 0)
                    {
                        tags.Add((int)v);
                    }
                    else if (wire == 2)
                    {
                        var pos = vStart;
                        while (pos < vEnd)
                        {
                            var tv = ReadVarint(buf, ref pos, vEnd);
                            tags.Add((int)tv);
                        }
                    }
                }
                else if (field == 3 && wire == 0)
                {
                    geomType = v <= 3 ? (MvtGeometryType)(int)v : MvtGeometryType.Unknown;
                }
                else if (field == 4 && wire == 2)
                {
                    paths = DecodeGeometry(buf, vStart, vEnd);
                }
            });

            int? vtCode = null;
            string? roadCategory = null;
            for (var j = 0; j + 1 < tags.Count; j += 2)
            {
                var keyIndex = tags[j];
                var valIndex = tags[j + 1];
                if (keyIndex < 0 || keyIndex >= keys.Count || valIndex < 0 || valIndex >= values.Count)
                {
                    continue;
                }

                var key = keys[keyIndex];
                var val = values[valIndex];
                if (string.Equals(key, "vt_code", StringComparison.Ordinal))
                {
                    vtCode = ToIntOrNull(val);
                }
                else if (string.Equals(key, "vt_rdctg", StringComparison.Ordinal))
                {
                    roadCategory = val as string;
                }
            }

            features.Add(new MvtFeature(
                geomType,
                vtCode,
                roadCategory,
                paths ?? []));
        }

        return (name, new MvtLayer(name, extent, features));
    }

    private static int? ToIntOrNull(object? value) => value switch
    {
        int i => i,
        long l when l >= int.MinValue && l <= int.MaxValue => (int)l,
        ulong u when u <= int.MaxValue => (int)u,
        string s when int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) => parsed,
        _ => null,
    };

    private static object? ParseValue(byte[] buf, int start, int end)
    {
        object? value = null;
        IterFields(buf, start, end, (field, wire, v, vStart, vEnd) =>
        {
            switch (field)
            {
                case 1 when wire == 2:
                    value = Encoding.UTF8.GetString(buf, vStart, vEnd - vStart);
                    break;
                case 4 when wire == 0:
                case 5 when wire == 0:
                    value = v;
                    break;
                case 6 when wire == 0:
                    value = ZigZagDecode(v);
                    break;
                case 7 when wire == 0:
                    value = v != 0;
                    break;
                // float（2）/ double（3）は本用途では使用しない
            }
        });
        return value;
    }

    private static List<MvtPath> DecodeGeometry(byte[] buf, int start, int end)
    {
        var paths = new List<MvtPath>();
        List<double>? currentPoints = null;
        var currentClosed = false;
        long x = 0;
        long y = 0;

        void FlushCurrent()
        {
            if (currentPoints is not null)
            {
                paths.Add(new MvtPath(currentPoints.ToArray(), currentClosed));
                currentPoints = null;
                currentClosed = false;
            }
        }

        var pos = start;
        while (pos < end)
        {
            var cmdWord = ReadVarint(buf, ref pos, end);
            var cmd = (int)(cmdWord & 0x7UL);
            var count = (int)(cmdWord >> 3);

            if (cmd == 1 || cmd == 2) // MoveTo / LineTo
            {
                for (var i = 0; i < count; i++)
                {
                    var dx = ZigZagDecode(ReadVarint(buf, ref pos, end));
                    var dy = ZigZagDecode(ReadVarint(buf, ref pos, end));
                    x += dx;
                    y += dy;

                    if (cmd == 1)
                    {
                        FlushCurrent();
                        currentPoints = new List<double>();
                        currentClosed = false;
                    }
                    else if (currentPoints is null)
                    {
                        throw new InvalidDataException("LineTo appeared before MoveTo in MVT geometry.");
                    }

                    currentPoints.Add(x);
                    currentPoints.Add(y);
                }
            }
            else if (cmd == 7) // ClosePath
            {
                if (currentPoints is not null)
                {
                    currentClosed = true;
                }
            }
            else
            {
                throw new InvalidDataException($"Unsupported MVT geometry command: {cmd}");
            }
        }

        FlushCurrent();
        return paths;
    }

    private static long ZigZagDecode(ulong value) =>
        (long)(value >> 1) ^ -(long)(value & 1UL);

    private delegate void FieldCallback(int fieldNumber, int wireType, ulong varintValue, int payloadStart, int payloadEnd);

    private static void IterFields(byte[] buf, int start, int end, FieldCallback callback)
    {
        if (start < 0 || end < start || end > buf.Length)
        {
            throw new InvalidDataException("Protobuf field range is out of bounds.");
        }

        var pos = start;
        while (pos < end)
        {
            var key = ReadVarint(buf, ref pos, end);
            var fieldNumber = (int)(key >> 3);
            var wireType = (int)(key & 0x7UL);

            switch (wireType)
            {
                case 0: // varint
                {
                    var value = ReadVarint(buf, ref pos, end);
                    callback(fieldNumber, wireType, value, 0, 0);
                    break;
                }
                case 1: // 64-bit
                {
                    if (end - pos < 8)
                    {
                        throw new InvalidDataException("Unexpected end of buffer reading fixed64.");
                    }

                    pos += 8;
                    break;
                }
                case 2: // length-delimited
                {
                    var lenU = ReadVarint(buf, ref pos, end);
                    if (lenU > (ulong)(end - pos))
                    {
                        throw new InvalidDataException("Length-delimited protobuf field exceeds boundary.");
                    }

                    var len = (int)lenU;
                    callback(fieldNumber, wireType, 0, pos, pos + len);
                    pos += len;
                    break;
                }
                case 5: // 32-bit
                {
                    if (end - pos < 4)
                    {
                        throw new InvalidDataException("Unexpected end of buffer reading fixed32.");
                    }

                    pos += 4;
                    break;
                }
                default:
                    throw new InvalidDataException($"Unsupported protobuf wire type: {wireType}");
            }
        }
    }

    private static ulong ReadVarint(byte[] buf, ref int pos, int end)
    {
        ulong result = 0;
        var shift = 0;

        while (true)
        {
            if (pos >= end)
            {
                throw new InvalidDataException("Unexpected end of buffer reading varint.");
            }

            if (shift >= 70)
            {
                throw new InvalidDataException("Varint exceeds maximum length.");
            }

            var b = buf[pos++];
            result |= (ulong)(b & 0x7F) << shift;
            if (b < 0x80)
            {
                return result;
            }

            shift += 7;
        }
    }
}
