using System.Text.Json;
using AdsbRadar.Core.AirLabs;
using AdsbRadar.Core.Http;
using AdsbRadar.Core.Internal;

namespace AdsbRadar.Core.Routes;

/// <summary>
/// 推定経路の空港情報。
/// </summary>
public sealed record RouteAirport(
    string? Iata,
    string? Icao,
    string? Name,
    string? Municipality,
    string? Country);

/// <summary>
/// adsbdb から取得した推定経路（コールサイン由来のため実際の飛行と異なる場合がある）。
/// </summary>
public sealed record EstimatedRoute(
    RouteAirport? Origin,
    RouteAirport? Destination,
    string? Airline);

/// <summary>
/// 経路照会の状態。
/// </summary>
public enum RouteLookupStatus
{
    Found,
    NotFound,
    Error,
    InvalidCallsign,
}

/// <summary>
/// 経路照会結果。
/// </summary>
public sealed record RouteLookupResult(
    RouteLookupStatus Status,
    EstimatedRoute? Route,
    bool FromCache,
    string? ErrorMessage = null);

/// <summary>
/// adsbdb.com コールサイン推定経路クライアント。
/// Kindle 版 adsbradar_route.lua の移植。メモリ内 10 分キャッシュを持ち、失敗結果も保持する。
/// </summary>
public sealed class AdsbdbRouteClient
{
    public const long DefaultCacheSeconds = 600; // 10 分

    private readonly IHttpTransport _transport;
    private readonly Func<long> _nowEpochSeconds;
    private readonly long _cacheSeconds;
    private readonly Dictionary<string, CacheEntry> _cache = new(StringComparer.OrdinalIgnoreCase);

    public AdsbdbRouteClient(
        IHttpTransport transport,
        Func<long>? nowEpochSeconds = null,
        long cacheSeconds = DefaultCacheSeconds)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _nowEpochSeconds = nowEpochSeconds ?? (() => DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        _cacheSeconds = cacheSeconds > 0 ? cacheSeconds : DefaultCacheSeconds;
    }

    public int CachedEntryCount => _cache.Count;

    public void ClearCache() => _cache.Clear();

    public void PruneExpiredCache()
    {
        var now = _nowEpochSeconds();
        var expired = _cache
            .Where(kv => now - kv.Value.StoredAtEpochSeconds >= _cacheSeconds)
            .Select(kv => kv.Key)
            .ToList();

        foreach (var key in expired)
        {
            _cache.Remove(key);
        }
    }

    /// <summary>
    /// 照会に使えるコールサインかを検証する。英数字とハイフンのみ許可する。
    /// </summary>
    public static string? UsableCallsign(string? callsign)
    {
        var cs = JsonHelpers.TrimToNull(callsign);
        if (cs is null)
        {
            return null;
        }

        foreach (var ch in cs)
        {
            var ok = (ch >= 'A' && ch <= 'Z') ||
                     (ch >= 'a' && ch <= 'z') ||
                     (ch >= '0' && ch <= '9') ||
                     ch == '-';
            if (!ok)
            {
                return null;
            }
        }

        return cs;
    }

    public static string? BuildUrl(string? callsign)
    {
        var cs = UsableCallsign(callsign);
        return cs is null ? null : $"https://api.adsbdb.com/v0/callsign/{Uri.EscapeDataString(cs)}";
    }

    /// <summary>
    /// adsbdb JSON 応答を解析する。unknown callsign や形式不正では null を返す。
    /// </summary>
    public static EstimatedRoute? ParseResponse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            return null;
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("response", out var responseProp) ||
                responseProp.ValueKind != JsonValueKind.Object ||
                !responseProp.TryGetProperty("flightroute", out var flightRouteProp) ||
                flightRouteProp.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var origin = flightRouteProp.TryGetProperty("origin", out var originProp)
                ? ParseAirport(originProp)
                : null;
            var destination = flightRouteProp.TryGetProperty("destination", out var destProp)
                ? ParseAirport(destProp)
                : null;

            if (origin is null && destination is null)
            {
                return null;
            }

            string? airline = null;
            if (flightRouteProp.TryGetProperty("airline", out var airlineProp) &&
                airlineProp.ValueKind == JsonValueKind.Object)
            {
                airline = JsonHelpers.GetTrimmedString(airlineProp, "name");
            }

            return new EstimatedRoute(origin, destination, airline);
        }
    }

    private static RouteAirport? ParseAirport(JsonElement obj)
    {
        if (obj.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var airport = new RouteAirport(
            Iata: JsonHelpers.GetTrimmedString(obj, "iata_code"),
            Icao: JsonHelpers.GetTrimmedString(obj, "icao_code"),
            Name: JsonHelpers.GetTrimmedString(obj, "name"),
            Municipality: JsonHelpers.GetTrimmedString(obj, "municipality"),
            Country: JsonHelpers.GetTrimmedString(obj, "country_name"));

        if (airport.Iata is null && airport.Icao is null && airport.Name is null)
        {
            return null;
        }

        return airport;
    }

    /// <summary>
    /// 空港 1 件の表示行。「HND 羽田」「PVG 上海浦東」形式。4 文字 ICAO は表示せず、省略記号で切らない。
    /// </summary>
    public static string FormatAirportShortText(
        RouteAirport? airport,
        Func<string?, string?, string?>? shortNameResolver = null)
    {
        if (airport is null)
        {
            return "不明";
        }

        var resolver = shortNameResolver ?? AirLabsLogic.GetShortName;
        var iata = JsonHelpers.TrimToNull(airport.Iata);
        if (iata is not null)
        {
            var shortName = resolver(iata, airport.Name);
            if (!string.IsNullOrEmpty(shortName))
            {
                return $"{iata} {shortName}";
            }

            if (!string.IsNullOrEmpty(airport.Name))
            {
                return $"{iata} {airport.Name}";
            }

            return iata;
        }

        return airport.Name ?? airport.Municipality ?? "不明";
    }

    /// <summary>
    /// 近傍推定行用の「出発IATA → 到着IATA」。片方欠落時は「—」、両方欠落時は null。
    /// </summary>
    public static string? FormatIataPairText(EstimatedRoute? route)
    {
        if (route is null)
        {
            return null;
        }

        var dep = JsonHelpers.TrimToNull(route.Origin?.Iata);
        var arr = JsonHelpers.TrimToNull(route.Destination?.Iata);
        if (dep is null && arr is null)
        {
            return null;
        }

        return $"{dep ?? "—"} → {arr ?? "—"}";
    }

    /// <summary>
    /// コールサインから推定経路を照会する。成功・失敗ともに 10 分間キャッシュし、キャンセル時はキャッシュしない。
    /// </summary>
    public async Task<RouteLookupResult> LookupAsync(
        string? callsign,
        bool forceRefresh = false,
        CancellationToken cancellationToken = default)
    {
        var cs = UsableCallsign(callsign);
        if (cs is null)
        {
            return new RouteLookupResult(RouteLookupStatus.InvalidCallsign, null, false, "照会できないコールサインである");
        }

        var now = _nowEpochSeconds();
        if (!forceRefresh &&
            _cache.TryGetValue(cs, out var cached) &&
            now - cached.StoredAtEpochSeconds < _cacheSeconds)
        {
            return cached.Result with { FromCache = true };
        }

        var url = BuildUrl(cs)!;
        RouteLookupResult result;
        try
        {
            var response = await _transport.GetAsync(
                new HttpTransportRequest(url, Timeout: TimeSpan.FromSeconds(10)),
                cancellationToken).ConfigureAwait(false);

            if (response.StatusCode == 404)
            {
                result = new RouteLookupResult(RouteLookupStatus.NotFound, null, false, "経路情報が見つからない");
            }
            else if (!response.IsSuccess)
            {
                result = new RouteLookupResult(RouteLookupStatus.Error, null, false, $"adsbdb HTTP {response.StatusCode}");
            }
            else
            {
                var route = ParseResponse(response.BodyAsUtf8());
                result = route is not null
                    ? new RouteLookupResult(RouteLookupStatus.Found, route, false)
                    : new RouteLookupResult(RouteLookupStatus.NotFound, null, false, "経路不明");
            }
        }
        catch (OperationCanceledException)
        {
            // キャンセル時は失敗としてキャッシュせずそのまま呼び出し元へ返す。
            throw;
        }
        catch (Exception ex)
        {
            result = new RouteLookupResult(RouteLookupStatus.Error, null, false, $"通信エラー: {ex.Message}");
        }

        _cache[cs] = new CacheEntry(result, _nowEpochSeconds());
        return result;
    }

    private sealed record CacheEntry(RouteLookupResult Result, long StoredAtEpochSeconds);
}
