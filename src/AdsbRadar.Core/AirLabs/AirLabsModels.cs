using AdsbRadar.Core.Adsb;

namespace AdsbRadar.Core.AirLabs;

/// <summary>
/// 発着区分（出発／到着）。
/// </summary>
public enum FlightDirection
{
    Departure,
    Arrival,
}

/// <summary>
/// 実効時刻の採用段階（実績→推定→定刻）。
/// </summary>
public enum EffectiveTimeKind
{
    Actual,
    Estimated,
    Scheduled,
}

/// <summary>
/// adsb.fi 近傍推定の分類区分。
/// </summary>
public enum NearbyFlightCategory
{
    Arrival,
    Departure,
    Ground,
}

/// <summary>
/// 空港データ未配置時に選択できる主要 8 空港プリセット。
/// </summary>
public sealed record MajorAirportPreset(
    string Iata,
    string Name,
    double Lat,
    double Lon);

/// <summary>
/// AirLabs Flight Schedules API から正規化した 1 便。
/// </summary>
public sealed record ScheduledFlight
{
    public string? AirlineIata { get; init; }
    public string? FlightIata { get; init; }
    public string? FlightIcao { get; init; }
    public string? FlightNumber { get; init; }
    public string? CsAirlineIata { get; init; }
    public string? CsFlightIata { get; init; }
    public string? DepIata { get; init; }
    public string? DepIcao { get; init; }
    public string? DepTerminal { get; init; }
    public string? DepGate { get; init; }
    public string? DepTime { get; init; }
    public string? DepTimeUtc { get; init; }
    public string? DepEstimated { get; init; }
    public string? DepEstimatedUtc { get; init; }
    public string? DepActual { get; init; }
    public string? DepActualUtc { get; init; }
    public double? DepDelayed { get; init; }
    public string? ArrIata { get; init; }
    public string? ArrIcao { get; init; }
    public string? ArrTerminal { get; init; }
    public string? ArrGate { get; init; }
    public string? ArrBaggage { get; init; }
    public string? ArrTime { get; init; }
    public string? ArrTimeUtc { get; init; }
    public string? ArrEstimated { get; init; }
    public string? ArrEstimatedUtc { get; init; }
    public string? ArrActual { get; init; }
    public string? ArrActualUtc { get; init; }
    public double? ArrDelayed { get; init; }
    public string? Status { get; init; }
    public string StatusJa { get; init; } = "不明";
    public double? Duration { get; init; }
    public double? Delayed { get; init; }
    public string? OtherIata { get; init; }
    public bool IsCodeshare { get; init; }
    public double? DelayMinutes { get; init; }
    public string? ScheduledTime { get; init; }
    public string? ChangedTime { get; init; }
    public long? EffectiveTimeEpochSeconds { get; init; }
    public EffectiveTimeKind? EffectiveKind { get; init; }
    public IReadOnlyList<string> CodeshareFlights { get; init; } = [];
    public int CodeshareCount { get; init; }
}

/// <summary>
/// 近傍推定分類結果（各区分は空港に近い順）。
/// </summary>
public sealed record NearbyClassificationResult(
    IReadOnlyList<AircraftRecord> Arrivals,
    IReadOnlyList<AircraftRecord> Departures,
    IReadOnlyList<AircraftRecord> Ground);

/// <summary>
/// AirLabs 発着表取得結果。
/// </summary>
public sealed record AirLabsScheduleResult(
    bool Success,
    IReadOnlyList<ScheduledFlight> Flights,
    bool FromCache,
    int SessionQueryCount,
    string? ErrorMessage = null);
