using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using AdsbRadar.Core.Http;
using AdsbRadar.Core.Internal;

namespace AdsbRadar.Core.Airports;

/// <summary>
/// レンジに応じた空港オーバーレイ表示方式。
/// </summary>
public enum AirportDisplayMode
{
    Code,
    Name,
    Runway,
}

/// <summary>
/// 空港 1 件。
/// </summary>
public sealed record AirportEntry(
    string Ident,
    string? Name,
    string Type,
    double Lat,
    double Lon,
    string? Iata,
    string? Municipality);

/// <summary>
/// 滑走路 1 本（両端座標が揃い未閉鎖のもののみ表示対象）。
/// </summary>
public sealed record RunwayEntry(
    string? Le,
    string? He,
    double LeLat,
    double LeLon,
    double HeLat,
    double HeLon,
    int? LengthFt);

/// <summary>
/// 空港データセットのメタ情報。
/// </summary>
public sealed record AirportDatasetMeta(
    string? Source,
    string? GeneratedAt,
    string? Country);

/// <summary>
/// 検証済み空港・滑走路データセット。
/// </summary>
public sealed record AirportDataset(
    AirportDatasetMeta Meta,
    IReadOnlyList<AirportEntry> Airports,
    IReadOnlyDictionary<string, IReadOnlyList<RunwayEntry>> RunwaysByIdent);

/// <summary>
/// レンジ内表示対象の空港 1 件。
/// </summary>
public sealed record VisibleAirportItem(
    AirportEntry Airport,
    double DistanceKm,
    AirportDisplayMode Mode,
    string Label,
    bool LabelAllowed,
    IReadOnlyList<RunwayEntry>? Runways);

/// <summary>
/// レーダー円盤でクリップした線分。
/// </summary>
public readonly record struct ClippedSegment(double X1, double Y1, double X2, double Y2);

/// <summary>
/// OurAirports 抽出 JSON の検証・表示対象抽出・CSV 抽出・アプリ内取得。
/// Kindle 版 adsbradar_airports.lua および tools/extract_airports.py の移植である。
/// データセット自体は配布物・リポジトリに同梱しない。
/// </summary>
public static class AirportCatalog
{
    public const string OurAirportsBaseUrl = "https://davidmegginson.github.io/ourairports-data/";
    public const string AirportsCsvUrl = OurAirportsBaseUrl + "airports.csv";
    public const string RunwaysCsvUrl = OurAirportsBaseUrl + "runways.csv";

    public const int MaxPoints = 80;
    public const int MaxCodeLabels = 40;
    public const int MaxNameLabels = 25;
    public const int MaxRunwayLabels = 15;

    private static readonly Dictionary<string, int> TypeRank = new(StringComparer.Ordinal)
    {
        ["large_airport"] = 1,
        ["medium_airport"] = 2,
        ["small_airport"] = 3,
    };

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// Kindle 版 airports_jp.json 互換の JSON 文字列を検証・解析する。
    /// 個別の不正項目は除外し、有効空港が 1 件も無ければ false を返す。
    /// </summary>
    public static bool TryParseJson(string? json, out AirportDataset? dataset, out string? error)
    {
        dataset = null;
        if (string.IsNullOrWhiteSpace(json))
        {
            error = "空港JSONが空である";
            return false;
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            error = $"空港JSONの解析に失敗した: {ex.Message}";
            return false;
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                error = "トップレベルがオブジェクトではない";
                return false;
            }

            if (!root.TryGetProperty("airports", out var airportsProp) ||
                airportsProp.ValueKind != JsonValueKind.Array)
            {
                error = "airports が配列ではない";
                return false;
            }

            var airports = new List<AirportEntry>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var raw in airportsProp.EnumerateArray())
            {
                if (raw.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var ident = JsonHelpers.GetTrimmedString(raw, "ident");
                var type = JsonHelpers.GetTrimmedString(raw, "type");
                var lat = JsonHelpers.GetDoubleOrNull(raw, "lat");
                var lon = JsonHelpers.GetDoubleOrNull(raw, "lon");

                if (ident is null || type is null || !TypeRank.ContainsKey(type) ||
                    seen.Contains(ident) ||
                    !lat.HasValue || !lon.HasValue ||
                    lat.Value < -90.0 || lat.Value > 90.0 ||
                    lon.Value < -180.0 || lon.Value > 180.0)
                {
                    continue;
                }

                seen.Add(ident);
                airports.Add(new AirportEntry(
                    Ident: ident,
                    Name: JsonHelpers.GetTrimmedString(raw, "name"),
                    Type: type,
                    Lat: lat.Value,
                    Lon: lon.Value,
                    Iata: JsonHelpers.GetTrimmedString(raw, "iata"),
                    Municipality: JsonHelpers.GetTrimmedString(raw, "municipality")));
            }

            if (airports.Count == 0)
            {
                error = "有効な空港データが 0 件である";
                return false;
            }

            var runwaysByIdent = new Dictionary<string, List<RunwayEntry>>(StringComparer.Ordinal);
            if (root.TryGetProperty("runways", out var runwaysProp) &&
                runwaysProp.ValueKind == JsonValueKind.Array)
            {
                foreach (var raw in runwaysProp.EnumerateArray())
                {
                    if (raw.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    var airportIdent = JsonHelpers.GetTrimmedString(raw, "airport");
                    if (airportIdent is null || !seen.Contains(airportIdent))
                    {
                        continue;
                    }

                    var closed = JsonHelpers.GetBoolOrNull(raw, "closed") == true;
                    if (closed)
                    {
                        continue;
                    }

                    var leLat = JsonHelpers.GetDoubleOrNull(raw, "le_lat");
                    var leLon = JsonHelpers.GetDoubleOrNull(raw, "le_lon");
                    var heLat = JsonHelpers.GetDoubleOrNull(raw, "he_lat");
                    var heLon = JsonHelpers.GetDoubleOrNull(raw, "he_lon");

                    if (!leLat.HasValue || !leLon.HasValue || !heLat.HasValue || !heLon.HasValue)
                    {
                        continue;
                    }

                    if (!runwaysByIdent.TryGetValue(airportIdent, out var list))
                    {
                        list = [];
                        runwaysByIdent[airportIdent] = list;
                    }

                    list.Add(new RunwayEntry(
                        Le: JsonHelpers.GetTrimmedString(raw, "le"),
                        He: JsonHelpers.GetTrimmedString(raw, "he"),
                        LeLat: leLat.Value,
                        LeLon: leLon.Value,
                        HeLat: heLat.Value,
                        HeLon: heLon.Value,
                        LengthFt: JsonHelpers.GetIntOrNull(raw, "length_ft")));
                }
            }

            var meta = new AirportDatasetMeta(null, null, null);
            if (root.TryGetProperty("meta", out var metaProp) &&
                metaProp.ValueKind == JsonValueKind.Object)
            {
                meta = new AirportDatasetMeta(
                    Source: JsonHelpers.GetTrimmedString(metaProp, "source"),
                    GeneratedAt: JsonHelpers.GetTrimmedString(metaProp, "generated_at"),
                    Country: JsonHelpers.GetTrimmedString(metaProp, "country"));
            }

            var readOnlyRunways = runwaysByIdent.ToDictionary(
                kv => kv.Key,
                kv => (IReadOnlyList<RunwayEntry>)kv.Value,
                StringComparer.Ordinal);

            dataset = new AirportDataset(meta, airports, readOnlyRunways);
            error = null;
            return true;
        }
    }

    public static AirportDisplayMode GetDisplayMode(int rangeKm)
    {
        if (rangeKm >= 50)
        {
            return AirportDisplayMode.Code;
        }

        if (rangeKm > 10)
        {
            return AirportDisplayMode.Name;
        }

        return AirportDisplayMode.Runway;
    }

    public static string FormatLabelText(AirportEntry airport, AirportDisplayMode mode)
    {
        ArgumentNullException.ThrowIfNull(airport);

        if (mode == AirportDisplayMode.Code)
        {
            return airport.Iata ?? airport.Ident;
        }

        return airport.Name ?? airport.Iata ?? airport.Ident;
    }

    /// <summary>
    /// 中心からレンジ内の空港を表示対象として抽出する（種別優先・距離昇順、上限適用）。
    /// </summary>
    public static List<VisibleAirportItem> GetVisibleAirports(
        AirportDataset dataset,
        int rangeKm,
        Func<double, double, double> distanceKmFunc)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        ArgumentNullException.ThrowIfNull(distanceKmFunc);

        var mode = GetDisplayMode(rangeKm);
        var items = new List<VisibleAirportItem>();

        foreach (var airport in dataset.Airports)
        {
            var dist = distanceKmFunc(airport.Lat, airport.Lon);
            if (dist <= rangeKm)
            {
                IReadOnlyList<RunwayEntry>? runways = null;
                if (mode == AirportDisplayMode.Runway &&
                    dataset.RunwaysByIdent.TryGetValue(airport.Ident, out var rlist))
                {
                    runways = rlist;
                }

                items.Add(new VisibleAirportItem(
                    Airport: airport,
                    DistanceKm: dist,
                    Mode: mode,
                    Label: FormatLabelText(airport, mode),
                    LabelAllowed: false,
                    Runways: runways));
            }
        }

        items.Sort((a, b) =>
        {
            var rankA = TypeRank.TryGetValue(a.Airport.Type, out var ra) ? ra : 9;
            var rankB = TypeRank.TryGetValue(b.Airport.Type, out var rb) ? rb : 9;
            var cmp = rankA.CompareTo(rankB);
            return cmp != 0 ? cmp : a.DistanceKm.CompareTo(b.DistanceKm);
        });

        var maxLabels = mode switch
        {
            AirportDisplayMode.Code => MaxCodeLabels,
            AirportDisplayMode.Name => MaxNameLabels,
            _ => MaxRunwayLabels,
        };

        var count = Math.Min(items.Count, MaxPoints);
        var result = new List<VisibleAirportItem>(count);
        for (var i = 0; i < count; i++)
        {
            result.Add(items[i] with { LabelAllowed = i < maxLabels });
        }

        return result;
    }

    /// <summary>
    /// 空港発着画面の検索用に、IATA コードを持つ空港を絞り込む。
    /// </summary>
    public static List<AirportEntry> SearchAirportsWithIata(AirportDataset dataset, string? query, int maxResults = 50)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        var q = JsonHelpers.TrimToNull(query);

        var matches = dataset.Airports
            .Where(a => !string.IsNullOrEmpty(a.Iata))
            .Where(a =>
            {
                if (q is null)
                {
                    return true;
                }

                return (a.Iata?.Contains(q, StringComparison.OrdinalIgnoreCase) == true) ||
                       (a.Ident.Contains(q, StringComparison.OrdinalIgnoreCase)) ||
                       (a.Name?.Contains(q, StringComparison.OrdinalIgnoreCase) == true) ||
                       (a.Municipality?.Contains(q, StringComparison.OrdinalIgnoreCase) == true);
            })
            .OrderBy(a => TypeRank.TryGetValue(a.Type, out var r) ? r : 9)
            .ThenBy(a => a.Iata, StringComparer.Ordinal)
            .Take(Math.Max(1, maxResults))
            .ToList();

        return matches;
    }

    /// <summary>
    /// 線分を中心原点・半径 r の円盤へクリップする。交わらなければ null。
    /// </summary>
    public static ClippedSegment? ClipSegmentToCircle(double x1, double y1, double x2, double y2, double radius)
    {
        var dx = x2 - x1;
        var dy = y2 - y1;
        var a = dx * dx + dy * dy;
        var r2 = radius * radius;

        if (a == 0.0)
        {
            return (x1 * x1 + y1 * y1 <= r2) ? new ClippedSegment(x1, y1, x2, y2) : null;
        }

        var b = 2.0 * (x1 * dx + y1 * dy);
        var c = x1 * x1 + y1 * y1 - r2;
        var disc = b * b - 4.0 * a * c;
        if (disc < 0.0)
        {
            return null;
        }

        var root = Math.Sqrt(disc);
        var t0 = (-b - root) / (2.0 * a);
        var t1 = (-b + root) / (2.0 * a);
        if (t1 < 0.0 || t0 > 1.0)
        {
            return null;
        }

        t0 = Math.Clamp(t0, 0.0, 1.0);
        t1 = Math.Clamp(t1, 0.0, 1.0);
        if (t1 < t0)
        {
            return null;
        }

        return new ClippedSegment(
            x1 + dx * t0,
            y1 + dy * t0,
            x1 + dx * t1,
            y1 + dy * t1);
    }

    /// <summary>
    /// OurAirports の airports.csv / runways.csv 本文から対象国（既定 JP）の空港・滑走路を抽出し、
    /// Kindle 版互換 JSON と検証済みデータセットを生成する。
    /// </summary>
    public static (AirportDataset Dataset, string NormalizedJson) ExtractFromCsv(
        string airportsCsv,
        string runwaysCsv,
        string countryCode = "JP",
        DateOnly? generatedDate = null)
    {
        var airportRows = ParseCsvRows(airportsCsv);
        var runwayRows = ParseCsvRows(runwaysCsv);
        var airportsDto = new List<AirportFileItemDto>();
        var keepIdents = new HashSet<string>(StringComparer.Ordinal);

        foreach (var row in airportRows)
        {
            var iso = GetCol(row, "iso_country");
            var type = GetCol(row, "type");
            if (!string.Equals(iso, countryCode, StringComparison.OrdinalIgnoreCase) ||
                type is null || !TypeRank.ContainsKey(type))
            {
                continue;
            }

            var ident = GetCol(row, "ident");
            var lat = ParseDouble(GetCol(row, "latitude_deg"));
            var lon = ParseDouble(GetCol(row, "longitude_deg"));
            if (ident is null || !lat.HasValue || !lon.HasValue || keepIdents.Contains(ident))
            {
                continue;
            }

            keepIdents.Add(ident);
            airportsDto.Add(new AirportFileItemDto
            {
                Ident = ident,
                Name = GetCol(row, "name") ?? string.Empty,
                Type = type,
                Lat = Math.Round(lat.Value, 6, MidpointRounding.AwayFromZero),
                Lon = Math.Round(lon.Value, 6, MidpointRounding.AwayFromZero),
                Iata = GetCol(row, "iata_code") ?? string.Empty,
                Municipality = GetCol(row, "municipality") ?? string.Empty,
            });
        }

        airportsDto.Sort((a, b) => string.CompareOrdinal(a.Ident, b.Ident));

        var runwaysDto = new List<RunwayFileItemDto>();
        foreach (var row in runwayRows)
        {
            var airportIdent = GetCol(row, "airport_ident");
            if (airportIdent is null || !keepIdents.Contains(airportIdent))
            {
                continue;
            }

            runwaysDto.Add(new RunwayFileItemDto
            {
                Airport = airportIdent,
                Le = GetCol(row, "le_ident") ?? string.Empty,
                He = GetCol(row, "he_ident") ?? string.Empty,
                LeLat = Round6OrNull(ParseDouble(GetCol(row, "le_latitude_deg"))),
                LeLon = Round6OrNull(ParseDouble(GetCol(row, "le_longitude_deg"))),
                HeLat = Round6OrNull(ParseDouble(GetCol(row, "he_latitude_deg"))),
                HeLon = Round6OrNull(ParseDouble(GetCol(row, "he_longitude_deg"))),
                LengthFt = ParseInt(GetCol(row, "length_ft")),
                Closed = string.Equals(GetCol(row, "closed"), "1", StringComparison.Ordinal),
            });
        }

        runwaysDto.Sort((a, b) =>
        {
            var cmp = string.CompareOrdinal(a.Airport, b.Airport);
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a.Le, b.Le);
            return cmp != 0 ? cmp : string.CompareOrdinal(a.He, b.He);
        });

        var withEndpoints = runwaysDto.Count(r => r.LeLat.HasValue && r.HeLat.HasValue);
        var dateText = (generatedDate ?? DateOnly.FromDateTime(DateTime.UtcNow))
            .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        var fileDto = new AirportFileDto
        {
            Meta = new AirportFileMetaDto
            {
                Source = "OurAirports (https://ourairports.com/data/)",
                License = "public domain",
                GeneratedAt = dateText,
                Country = countryCode,
                AirportCount = airportsDto.Count,
                RunwayCount = runwaysDto.Count,
                RunwayWithEndpointsCount = withEndpoints,
            },
            Airports = airportsDto,
            Runways = runwaysDto,
        };

        var json = JsonSerializer.Serialize(fileDto, WriteOptions);
        if (!TryParseJson(json, out var dataset, out var error) || dataset is null)
        {
            throw new InvalidOperationException($"抽出した空港 JSON の検証に失敗した: {error}");
        }

        return (dataset, json);
    }

    /// <summary>
    /// OurAirports から CSV を取得して抽出する（デスクトップ版の主経路）。
    /// </summary>
    public static async Task<(AirportDataset Dataset, string NormalizedJson)> FetchAndExtractFromOurAirportsAsync(
        IHttpTransport transport,
        string countryCode = "JP",
        DateOnly? generatedDate = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transport);

        var airportsResp = await transport.GetAsync(
            new HttpTransportRequest(AirportsCsvUrl, Timeout: TimeSpan.FromSeconds(120)),
            cancellationToken).ConfigureAwait(false);
        if (!airportsResp.IsSuccess)
        {
            throw new InvalidOperationException($"airports.csv HTTP {airportsResp.StatusCode}");
        }

        var runwaysResp = await transport.GetAsync(
            new HttpTransportRequest(RunwaysCsvUrl, Timeout: TimeSpan.FromSeconds(120)),
            cancellationToken).ConfigureAwait(false);
        if (!runwaysResp.IsSuccess)
        {
            throw new InvalidOperationException($"runways.csv HTTP {runwaysResp.StatusCode}");
        }

        return ExtractFromCsv(airportsResp.BodyAsUtf8(), runwaysResp.BodyAsUtf8(), countryCode, generatedDate);
    }

    private static List<Dictionary<string, string>> ParseCsvRows(string csvText)
    {
        var rows = new List<Dictionary<string, string>>();
        if (string.IsNullOrEmpty(csvText))
        {
            return rows;
        }

        var records = ParseCsvRecords(csvText);
        if (records.Count == 0)
        {
            return rows;
        }

        var headers = records[0];
        if (headers.Count > 0 && headers[0].Length > 0 && headers[0][0] == '\uFEFF')
        {
            headers[0] = headers[0][1..];
        }

        for (var r = 1; r < records.Count; r++)
        {
            var fields = records[r];
            if (fields.Count == 1 && fields[0].Length == 0)
            {
                continue;
            }

            var dict = new Dictionary<string, string>(headers.Count, StringComparer.OrdinalIgnoreCase);
            for (var c = 0; c < headers.Count && c < fields.Count; c++)
            {
                dict[headers[c]] = fields[c];
            }

            rows.Add(dict);
        }

        return rows;
    }

    private static List<List<string>> ParseCsvRecords(string text)
    {
        var records = new List<List<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (inQuotes)
            {
                if (ch == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        field.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    field.Append(ch);
                }
            }
            else
            {
                if (ch == '"')
                {
                    inQuotes = true;
                }
                else if (ch == ',')
                {
                    row.Add(field.ToString());
                    field.Clear();
                }
                else if (ch == '\r' || ch == '\n')
                {
                    if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                    {
                        i++;
                    }

                    row.Add(field.ToString());
                    field.Clear();
                    records.Add(row);
                    row = [];
                }
                else
                {
                    field.Append(ch);
                }
            }
        }

        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            records.Add(row);
        }

        return records;
    }

    private static string? GetCol(Dictionary<string, string> row, string name) =>
        row.TryGetValue(name, out var value) ? JsonHelpers.TrimToNull(value) : null;

    private static double? ParseDouble(string? text) =>
        text is not null && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d)
            ? d
            : null;

    private static int? ParseInt(string? text)
    {
        var d = ParseDouble(text);
        if (!d.HasValue || d.Value < int.MinValue || d.Value > int.MaxValue)
        {
            return null;
        }

        return (int)d.Value;
    }

    private static double? Round6OrNull(double? value) =>
        value.HasValue ? Math.Round(value.Value, 6, MidpointRounding.AwayFromZero) : null;

    private sealed class AirportFileDto
    {
        [JsonPropertyName("meta")]
        public AirportFileMetaDto Meta { get; set; } = new();

        [JsonPropertyName("airports")]
        public List<AirportFileItemDto> Airports { get; set; } = [];

        [JsonPropertyName("runways")]
        public List<RunwayFileItemDto> Runways { get; set; } = [];
    }

    private sealed class AirportFileMetaDto
    {
        [JsonPropertyName("source")]
        public string Source { get; set; } = string.Empty;

        [JsonPropertyName("license")]
        public string License { get; set; } = string.Empty;

        [JsonPropertyName("generated_at")]
        public string GeneratedAt { get; set; } = string.Empty;

        [JsonPropertyName("country")]
        public string Country { get; set; } = string.Empty;

        [JsonPropertyName("airport_count")]
        public int AirportCount { get; set; }

        [JsonPropertyName("runway_count")]
        public int RunwayCount { get; set; }

        [JsonPropertyName("runway_with_endpoints_count")]
        public int RunwayWithEndpointsCount { get; set; }
    }

    private sealed class AirportFileItemDto
    {
        [JsonPropertyName("ident")]
        public string Ident { get; set; } = string.Empty;

        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("type")]
        public string Type { get; set; } = string.Empty;

        [JsonPropertyName("lat")]
        public double Lat { get; set; }

        [JsonPropertyName("lon")]
        public double Lon { get; set; }

        [JsonPropertyName("iata")]
        public string Iata { get; set; } = string.Empty;

        [JsonPropertyName("municipality")]
        public string Municipality { get; set; } = string.Empty;
    }

    private sealed class RunwayFileItemDto
    {
        [JsonPropertyName("airport")]
        public string Airport { get; set; } = string.Empty;

        [JsonPropertyName("le")]
        public string Le { get; set; } = string.Empty;

        [JsonPropertyName("he")]
        public string He { get; set; } = string.Empty;

        [JsonPropertyName("le_lat")]
        public double? LeLat { get; set; }

        [JsonPropertyName("le_lon")]
        public double? LeLon { get; set; }

        [JsonPropertyName("he_lat")]
        public double? HeLat { get; set; }

        [JsonPropertyName("he_lon")]
        public double? HeLon { get; set; }

        [JsonPropertyName("length_ft")]
        public int? LengthFt { get; set; }

        [JsonPropertyName("closed")]
        public bool Closed { get; set; }
    }
}
