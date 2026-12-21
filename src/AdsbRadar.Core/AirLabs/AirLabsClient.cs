using AdsbRadar.Core.Http;

namespace AdsbRadar.Core.AirLabs;

/// <summary>
/// AirLabs 発着表クライアント（5 分メモリ内キャッシュ・セッション照会回数管理）。
/// API キーは呼び出し引数でのみ受け取り、保持・ログ出力しない。
/// </summary>
public sealed class AirLabsClient
{
    private readonly IHttpTransport _transport;
    private readonly Func<long> _nowEpochSeconds;
    private readonly long _cacheSeconds;
    private readonly Dictionary<(FlightDirection Direction, string Iata), CacheEntry> _cache = new();

    public AirLabsClient(
        IHttpTransport transport,
        Func<long>? nowEpochSeconds = null,
        long cacheSeconds = AirLabsLogic.CacheSeconds)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _nowEpochSeconds = nowEpochSeconds ?? (() => DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        _cacheSeconds = cacheSeconds > 0 ? cacheSeconds : AirLabsLogic.CacheSeconds;
    }

    public int SessionQueryCount { get; private set; }

    public void ClearCache() => _cache.Clear();

    /// <summary>
    /// 発着表を取得する。apiEnabled == false または apiKey 未設定時は一切通信せず失敗結果を返す。
    /// </summary>
    public async Task<AirLabsScheduleResult> GetSchedulesAsync(
        FlightDirection direction,
        string? iata,
        string? apiKey,
        bool apiEnabled,
        bool forceRefresh = false,
        long? utcOffsetSeconds = null,
        CancellationToken cancellationToken = default)
    {
        if (!apiEnabled)
        {
            return new AirLabsScheduleResult(false, [], false, SessionQueryCount, "AirLabs API の利用が OFF である");
        }

        var normalizedKey = AirLabsLogic.ParseKeyFileContent(apiKey);
        if (normalizedKey is null)
        {
            return new AirLabsScheduleResult(false, [], false, SessionQueryCount, "AirLabs API キーが未設定である");
        }

        var normalizedIata = AirLabsLogic.NormalizeIata(iata);
        if (normalizedIata is null)
        {
            return new AirLabsScheduleResult(false, [], false, SessionQueryCount, "IATA コードが不正である");
        }

        var now = _nowEpochSeconds();
        var cacheKey = (direction, normalizedIata);
        if (!forceRefresh &&
            _cache.TryGetValue(cacheKey, out var cached) &&
            now - cached.StoredAtEpochSeconds < _cacheSeconds)
        {
            return new AirLabsScheduleResult(true, cached.Flights, true, SessionQueryCount);
        }

        var url = AirLabsLogic.BuildScheduleUrl(direction, normalizedIata, normalizedKey);
        if (url is null)
        {
            return new AirLabsScheduleResult(false, [], false, SessionQueryCount, "問い合わせ URL を構築できない");
        }

        SessionQueryCount++;
        try
        {
            var response = await _transport.GetAsync(
                new HttpTransportRequest(url, Timeout: TimeSpan.FromSeconds(15)),
                cancellationToken).ConfigureAwait(false);

            if (!response.IsSuccess)
            {
                return new AirLabsScheduleResult(
                    false,
                    [],
                    false,
                    SessionQueryCount,
                    $"AirLabs HTTP {response.StatusCode}");
            }

            if (!AirLabsLogic.TryParseScheduleResponse(
                    response.BodyAsUtf8(),
                    direction,
                    out var parsedFlights,
                    out var parseError,
                    utcOffsetSeconds))
            {
                return new AirLabsScheduleResult(false, [], false, SessionQueryCount, parseError);
            }

            var stored = parsedFlights!;
            _cache[cacheKey] = new CacheEntry(stored, _nowEpochSeconds());
            return new AirLabsScheduleResult(true, stored, false, SessionQueryCount);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // 例外メッセージに万一 API キーが含まれていた場合はマスクする。
            var message = ex.Message.Replace(normalizedKey, "[REDACTED]", StringComparison.Ordinal);
            return new AirLabsScheduleResult(false, [], false, SessionQueryCount, $"通信エラー: {message}");
        }
    }

    private sealed record CacheEntry(IReadOnlyList<ScheduledFlight> Flights, long StoredAtEpochSeconds);
}
