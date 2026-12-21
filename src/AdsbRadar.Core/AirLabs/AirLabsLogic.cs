using System.Globalization;
using System.Text;
using System.Text.Json;
using AdsbRadar.Core.Adsb;
using AdsbRadar.Core.Internal;

namespace AdsbRadar.Core.AirLabs;

/// <summary>
/// AirLabs Flight Schedules API の解析・実効時刻・異常時刻ガード・コードシェア集約・短い都市名・近傍推定分類。
/// Kindle 版 adsbradar_airlabs.lua の移植である。API キーは保持・ログ出力しない。
/// </summary>
public static class AirLabsLogic
{
    public const int CacheSeconds = 300;
    public const double NearbyRangeKm = 30.0;
    public const double NearbyGroundMaxKm = 10.0;
    public const long PastCutoffSeconds = 600;
    public const long MaxTimeDeviationSeconds = 6L * 3600L;
    public const double DelayBadgeThresholdMinutes = 30.0;

    /// <summary>
    /// 空港データ未配置時にも選択できる主要 8 空港（座標は OurAirports 基準の近傍推定中心）。
    /// </summary>
    public static readonly IReadOnlyList<MajorAirportPreset> MajorAirportPresets =
    [
        new("KIX", "関西国際空港", 34.427299, 135.244003),
        new("ITM", "大阪国際空港・伊丹", 34.780853, 135.440829),
        new("HND", "東京国際空港・羽田", 35.549678, 139.786958),
        new("NRT", "成田国際空港", 35.768580, 140.388714),
        new("NGO", "中部国際空港", 34.858414, 136.805408),
        new("FUK", "福岡空港", 33.585899, 130.451004),
        new("CTS", "新千歳空港", 42.775200, 141.692283),
        new("OKA", "那覇空港", 26.192437, 127.639804),
    ];

    private static readonly int[] DaysInMonth = [31, 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31];

    private static readonly Dictionary<string, string> StatusJaMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["scheduled"] = "予定",
        ["active"] = "飛行中",
        ["landed"] = "到着済",
        ["cancelled"] = "欠航",
    };

    private static readonly Dictionary<string, string> ShortNames = new(StringComparer.OrdinalIgnoreCase)
    {
        // 国内
        ["KIX"] = "関西", ["ITM"] = "伊丹", ["UKB"] = "神戸",
        ["HND"] = "羽田", ["NRT"] = "成田", ["IBR"] = "茨城",
        ["NGO"] = "中部", ["NKM"] = "名古屋小牧", ["FSZ"] = "静岡",
        ["FUK"] = "福岡", ["KKJ"] = "北九州", ["HSG"] = "佐賀",
        ["NGS"] = "長崎", ["KMJ"] = "熊本", ["OIT"] = "大分",
        ["KMI"] = "宮崎", ["KOJ"] = "鹿児島", ["ASJ"] = "奄美",
        ["TNE"] = "種子島", ["KUM"] = "屋久島", ["KKX"] = "喜界",
        ["RNJ"] = "与論", ["OKE"] = "沖永良部", ["FUJ"] = "五島福江",
        ["TSJ"] = "対馬", ["IKI"] = "壱岐",
        ["CTS"] = "新千歳", ["HKD"] = "函館", ["AKJ"] = "旭川",
        ["OBO"] = "帯広", ["KUH"] = "釧路", ["MMB"] = "女満別",
        ["WKJ"] = "稚内", ["SHB"] = "中標津", ["RIS"] = "利尻",
        ["OIR"] = "奥尻", ["OKD"] = "札幌丘珠",
        ["SDJ"] = "仙台", ["AOJ"] = "青森", ["HNA"] = "花巻",
        ["AXT"] = "秋田", ["GAJ"] = "山形", ["FKS"] = "福島",
        ["KIJ"] = "新潟", ["MMJ"] = "松本", ["TOY"] = "富山",
        ["KMQ"] = "小松", ["HIJ"] = "広島", ["OKJ"] = "岡山",
        ["IZO"] = "出雲", ["UBJ"] = "山口宇部", ["TTJ"] = "鳥取",
        ["YGJ"] = "米子", ["TAK"] = "高松", ["MYJ"] = "松山",
        ["KCZ"] = "高知", ["TKS"] = "徳島",
        ["OKA"] = "那覇", ["ISG"] = "石垣", ["MMY"] = "宮古",
        ["SHI"] = "下地島", ["UEO"] = "久米島", ["KTD"] = "北大東",
        ["MMD"] = "南大東", ["TRA"] = "多良間", ["HTR"] = "波照間",
        ["OGN"] = "与那国",
        // 韓国・台湾・中国・香港
        ["ICN"] = "仁川", ["GMP"] = "金浦", ["PUS"] = "釜山",
        ["CJU"] = "済州", ["TAE"] = "大邱", ["KWJ"] = "光州",
        ["TPE"] = "台北桃園", ["TSA"] = "台北松山", ["KHH"] = "高雄",
        ["RMQ"] = "台中", ["TNN"] = "台南",
        ["HKG"] = "香港", ["MFM"] = "マカオ",
        ["PVG"] = "上海浦東", ["SHA"] = "上海虹橋",
        ["PEK"] = "北京首都", ["PKX"] = "北京大興",
        ["CAN"] = "広州", ["SZX"] = "深圳", ["XIY"] = "西安",
        ["CKG"] = "重慶", ["CTU"] = "成都", ["TFU"] = "成都天府",
        ["HGH"] = "杭州", ["NKG"] = "南京", ["XMN"] = "厦門",
        ["DLC"] = "大連", ["SHE"] = "瀋陽", ["HRB"] = "ハルビン",
        ["TSN"] = "天津", ["WUH"] = "武漢", ["CSX"] = "長沙",
        ["KMG"] = "昆明", ["SYX"] = "三亜", ["HAK"] = "海口",
        ["TAO"] = "青島", ["YNT"] = "煙台", ["WEH"] = "威海",
        // 東南アジア・南アジア
        ["BKK"] = "バンコク", ["DMK"] = "ドンムアン",
        ["CNX"] = "チェンマイ", ["HKT"] = "プーケット",
        ["SIN"] = "シンガポール", ["KUL"] = "クアラルンプール",
        ["PEN"] = "ペナン", ["LGK"] = "ランカウイ",
        ["MNL"] = "マニラ", ["CEB"] = "セブ", ["CRK"] = "クラーク",
        ["HAN"] = "ハノイ", ["SGN"] = "ホーチミン", ["DAD"] = "ダナン",
        ["DPS"] = "バリ", ["CGK"] = "ジャカルタ", ["SUB"] = "スラバヤ",
        ["RGN"] = "ヤンゴン", ["PNH"] = "プノンペン",
        ["VTE"] = "ビエンチャン", ["BWN"] = "ブルネイ",
        ["DEL"] = "デリー", ["BOM"] = "ムンバイ",
        ["BLR"] = "ベンガルール", ["MAA"] = "チェンナイ",
        ["HYD"] = "ハイデラバード", ["CCU"] = "コルカタ",
        ["CMB"] = "コロンボ", ["KTM"] = "カトマンズ",
        ["DAC"] = "ダッカ", ["MLE"] = "マレ",
        // オセアニア・太平洋
        ["GUM"] = "グアム", ["SPN"] = "サイパン", ["ROR"] = "パラオ",
        ["HNL"] = "ホノルル", ["KOA"] = "コナ", ["OGG"] = "マウイ",
        ["CNS"] = "ケアンズ", ["BNE"] = "ブリスベン",
        ["SYD"] = "シドニー", ["MEL"] = "メルボルン",
        ["PER"] = "パース", ["ADL"] = "アデレード",
        ["AKL"] = "オークランド", ["CHC"] = "クライストチャーチ",
        ["NAN"] = "フィジー", ["NOU"] = "ヌメア", ["PPT"] = "タヒチ",
        // 北米
        ["LAX"] = "ロサンゼルス", ["SFO"] = "サンフランシスコ",
        ["SEA"] = "シアトル", ["JFK"] = "ニューヨーク",
        ["EWR"] = "ニューアーク", ["ORD"] = "シカゴ",
        ["DFW"] = "ダラス", ["IAH"] = "ヒューストン",
        ["DEN"] = "デンバー", ["LAS"] = "ラスベガス",
        ["SAN"] = "サンディエゴ", ["PDX"] = "ポートランド",
        ["ANC"] = "アンカレッジ", ["YVR"] = "バンクーバー",
        ["YYZ"] = "トロント", ["YYC"] = "カルガリー",
        // 欧州・中東・その他
        ["DOH"] = "ドーハ", ["DXB"] = "ドバイ", ["AUH"] = "アブダビ",
        ["IST"] = "イスタンブール", ["HEL"] = "ヘルシンキ",
        ["FRA"] = "フランクフルト", ["MUC"] = "ミュンヘン",
        ["ZRH"] = "チューリッヒ", ["VIE"] = "ウィーン",
        ["CDG"] = "パリ", ["LHR"] = "ロンドン",
        ["AMS"] = "アムステルダム", ["MAD"] = "マドリード",
        ["BCN"] = "バルセロナ", ["FCO"] = "ローマ",
        ["UBN"] = "ウランバートル", ["KHV"] = "ハバロフスク",
        ["VVO"] = "ウラジオストク",
    };

    /// <summary>
    /// IATA コードを正規化する（前後トリム、大文字 ASCII 英字 3 文字のみ許可）。
    /// </summary>
    public static string? NormalizeIata(string? value)
    {
        var trimmed = JsonHelpers.TrimToNull(value);
        if (trimmed is null || trimmed.Length != 3)
        {
            return null;
        }

        for (var i = 0; i < 3; i++)
        {
            var c = trimmed[i];
            if (!((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z')))
            {
                return null;
            }
        }

        return trimmed.ToUpperInvariant();
    }

    /// <summary>
    /// キーファイル（airlabs_key.txt）本文から API キーを抽出する。
    /// BOM・コメント行・引用符・プレースホルダ文字列を除外する。
    /// </summary>
    public static string? ParseKeyFileContent(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        if (text[0] == '\uFEFF')
        {
            text = text[1..];
        }

        foreach (var rawLine in text.Split('\n'))
        {
            var value = rawLine.Trim();
            if (value.Length == 0 || value[0] == '#')
            {
                continue;
            }

            if (value.Length >= 2 &&
                ((value[0] == '"' && value[^1] == '"') ||
                 (value[0] == '\'' && value[^1] == '\'')))
            {
                value = value[1..^1];
            }

            if (value.Length == 0 || value.Any(char.IsWhiteSpace))
            {
                return null;
            }

            if (string.Equals(value, "ここにAPIキーを貼る", StringComparison.Ordinal))
            {
                return null;
            }

            var lower = value.ToLowerInvariant();
            if (lower.Contains("your_api_key", StringComparison.Ordinal) ||
                lower.Contains("your-api-key", StringComparison.Ordinal) ||
                lower.Contains("yourapikey", StringComparison.Ordinal))
            {
                return null;
            }

            return value;
        }

        return null;
    }

    /// <summary>
    /// AirLabs schedules エンドポイント URL を構築する。キーは引数で受け取るのみで保持しない。
    /// </summary>
    public static string? BuildScheduleUrl(FlightDirection direction, string? iata, string? apiKey)
    {
        var code = NormalizeIata(iata);
        var trimmedKey = JsonHelpers.TrimToNull(apiKey);
        if (code is null || trimmedKey is null)
        {
            return null;
        }

        var param = direction == FlightDirection.Arrival ? "arr_iata" : "dep_iata";
        return $"https://airlabs.co/api/v9/schedules?{param}={Uri.EscapeDataString(code)}&api_key={Uri.EscapeDataString(trimmedKey)}";
    }

    public static string StatusToJapanese(string? status) =>
        status is not null && StatusJaMap.TryGetValue(status, out var label) ? label : "不明";

    /// <summary>
    /// "YYYY-MM-DD HH:MM(:SS)" または "YYYY-MM-DDTHH:MM(:SS)" を UTC として Unix 秒へ変換する。
    /// </summary>
    public static long? ParseEpochUtc(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.Length < 16)
        {
            return null;
        }

        if (text[4] != '-' || text[7] != '-' || (text[10] != ' ' && text[10] != 'T') || text[13] != ':')
        {
            return null;
        }

        if (!TryParseFixedInt(text, 0, 4, out var year) ||
            !TryParseFixedInt(text, 5, 2, out var month) ||
            !TryParseFixedInt(text, 8, 2, out var day) ||
            !TryParseFixedInt(text, 11, 2, out var hour) ||
            !TryParseFixedInt(text, 14, 2, out var minute))
        {
            return null;
        }

        var second = 0;
        if (text.Length >= 19 && text[16] == ':')
        {
            if (!TryParseFixedInt(text, 17, 2, out second))
            {
                return null;
            }
        }

        if (month < 1 || month > 12 || hour > 23 || minute > 59 || second > 59)
        {
            return null;
        }

        var dim = DaysInMonth[month - 1];
        if (month == 2 && (year % 4 == 0 && (year % 100 != 0 || year % 400 == 0)))
        {
            dim = 29;
        }

        if (day < 1 || day > dim)
        {
            return null;
        }

        return DaysFromCivil(year, month, day) * 86400L + hour * 3600L + minute * 60L + second;
    }

    private static bool TryParseFixedInt(string s, int start, int length, out int value)
    {
        value = 0;
        if (start + length > s.Length)
        {
            return false;
        }

        for (var i = 0; i < length; i++)
        {
            var c = s[start + i];
            if (c < '0' || c > '9')
            {
                return false;
            }

            value = value * 10 + (c - '0');
        }

        return true;
    }

    private static long DaysFromCivil(int y, int m, int d)
    {
        if (m <= 2)
        {
            y -= 1;
        }

        long era = y >= 0 ? y / 400 : (y - 399) / 400;
        var yoe = y - era * 400;
        var mp = (m + 9) % 12;
        var doy = (153L * mp + 2L) / 5L + d - 1L;
        var doe = yoe * 365L + yoe / 4L - yoe / 100L + doy;
        return era * 146097L + doe - 719468L;
    }

    public static long GetLocalUtcOffsetSeconds(DateTimeOffset? now = null)
    {
        var dto = now ?? DateTimeOffset.UtcNow;
        return (long)TimeZoneInfo.Local.GetUtcOffset(dto).TotalSeconds;
    }

    private static long? GetStageEpoch(ScheduledFlight flight, FlightDirection direction, EffectiveTimeKind kind, long? utcOffsetSeconds)
    {
        var (utcText, localText) = GetStageStrings(flight, direction, kind);
        var epoch = ParseEpochUtc(utcText);
        if (epoch.HasValue)
        {
            return epoch;
        }

        epoch = ParseEpochUtc(localText);
        if (epoch.HasValue)
        {
            var offset = utcOffsetSeconds ?? GetLocalUtcOffsetSeconds();
            return epoch.Value - offset;
        }

        return null;
    }

    private static (string? Utc, string? Local) GetStageStrings(ScheduledFlight flight, FlightDirection direction, EffectiveTimeKind kind)
    {
        if (direction == FlightDirection.Arrival)
        {
            return kind switch
            {
                EffectiveTimeKind.Actual => (flight.ArrActualUtc, flight.ArrActual),
                EffectiveTimeKind.Estimated => (flight.ArrEstimatedUtc, flight.ArrEstimated),
                _ => (flight.ArrTimeUtc, flight.ArrTime),
            };
        }

        return kind switch
        {
            EffectiveTimeKind.Actual => (flight.DepActualUtc, flight.DepActual),
            EffectiveTimeKind.Estimated => (flight.DepEstimatedUtc, flight.DepEstimated),
            _ => (flight.DepTimeUtc, flight.DepTime),
        };
    }

    /// <summary>
    /// 異常時刻ガード：定刻から ±6 時間（21,600 秒）以上乖離していないかを判定する。
    /// 定刻または対象時刻が解釈不能な場合は true（通過）とする。
    /// </summary>
    public static bool IsStageTimeWithinGuard(
        ScheduledFlight flight,
        FlightDirection direction,
        EffectiveTimeKind kind,
        long? utcOffsetSeconds = null)
    {
        ArgumentNullException.ThrowIfNull(flight);
        if (kind == EffectiveTimeKind.Scheduled)
        {
            return true;
        }

        var epoch = GetStageEpoch(flight, direction, kind, utcOffsetSeconds);
        if (!epoch.HasValue)
        {
            return true;
        }

        var scheduled = GetStageEpoch(flight, direction, EffectiveTimeKind.Scheduled, utcOffsetSeconds);
        if (!scheduled.HasValue)
        {
            return true;
        }

        return Math.Abs(epoch.Value - scheduled.Value) < MaxTimeDeviationSeconds;
    }

    /// <summary>
    /// 実績→推定→定刻の順に、異常時刻ガードを通過した最初の実効時刻（Unix 秒）と段階を返す。
    /// </summary>
    public static (long? EpochSeconds, EffectiveTimeKind? Kind) ComputeEffectiveTime(
        ScheduledFlight flight,
        FlightDirection direction,
        long? utcOffsetSeconds = null)
    {
        ArgumentNullException.ThrowIfNull(flight);

        EffectiveTimeKind[] candidates = [EffectiveTimeKind.Actual, EffectiveTimeKind.Estimated];
        foreach (var kind in candidates)
        {
            var epoch = GetStageEpoch(flight, direction, kind, utcOffsetSeconds);
            if (epoch.HasValue && IsStageTimeWithinGuard(flight, direction, kind, utcOffsetSeconds))
            {
                return (epoch, kind);
            }
        }

        var scheduled = GetStageEpoch(flight, direction, EffectiveTimeKind.Scheduled, utcOffsetSeconds);
        if (scheduled.HasValue)
        {
            return (scheduled, EffectiveTimeKind.Scheduled);
        }

        return (null, null);
    }

    /// <summary>
    /// AirLabs schedules JSON 応答を解析し、実効時刻昇順の便一覧を返す。
    /// </summary>
    public static bool TryParseScheduleResponse(
        string? json,
        FlightDirection direction,
        out List<ScheduledFlight>? flights,
        out string? error,
        long? utcOffsetSeconds = null)
    {
        flights = null;
        if (string.IsNullOrWhiteSpace(json))
        {
            error = "応答がJSONではない";
            return false;
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            error = "応答がJSONではない";
            return false;
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                error = "応答がJSONではない";
                return false;
            }

            if (root.TryGetProperty("error", out var errProp) && errProp.ValueKind == JsonValueKind.Object)
            {
                error = JsonHelpers.GetTrimmedString(errProp, "message")
                    ?? JsonHelpers.GetTrimmedString(errProp, "code")
                    ?? "AirLabsエラー";
                return false;
            }

            if (!root.TryGetProperty("response", out var respProp) || respProp.ValueKind != JsonValueKind.Array)
            {
                error = "応答形式が想定と異なる";
                return false;
            }

            var list = new List<ScheduledFlight>();
            foreach (var elem in respProp.EnumerateArray())
            {
                var normalized = NormalizeFlight(elem, direction, utcOffsetSeconds);
                if (normalized is not null)
                {
                    list.Add(normalized);
                }
            }

            flights = SortByEffective(list, direction, utcOffsetSeconds);
            error = null;
            return true;
        }
    }

    private static ScheduledFlight? NormalizeFlight(JsonElement raw, FlightDirection direction, long? utcOffsetSeconds)
    {
        if (raw.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var airlineIata = JsonHelpers.GetStringOrNumber(raw, "airline_iata");
        var flightIata = JsonHelpers.GetStringOrNumber(raw, "flight_iata");
        var flightNumber = JsonHelpers.GetStringOrNumber(raw, "flight_number");
        if (flightIata is null && airlineIata is not null && flightNumber is not null)
        {
            flightIata = airlineIata + flightNumber;
        }

        var depIata = JsonHelpers.GetStringOrNumber(raw, "dep_iata");
        var arrIata = JsonHelpers.GetStringOrNumber(raw, "arr_iata");
        var other = direction == FlightDirection.Arrival ? depIata : arrIata;
        if (flightIata is null && other is null)
        {
            return null;
        }

        var csFlightIata = JsonHelpers.GetStringOrNumber(raw, "cs_flight_iata");
        var isCodeshare = csFlightIata is not null && !string.Equals(csFlightIata, flightIata, StringComparison.Ordinal);

        var status = JsonHelpers.GetStringOrNumber(raw, "status");
        var depDelayed = JsonHelpers.GetDoubleOrNull(raw, "dep_delayed");
        var arrDelayed = JsonHelpers.GetDoubleOrNull(raw, "arr_delayed");
        var commonDelayed = JsonHelpers.GetDoubleOrNull(raw, "delayed");
        var delay = (direction == FlightDirection.Arrival ? arrDelayed : depDelayed) ?? commonDelayed;

        var tempFlight = new ScheduledFlight
        {
            AirlineIata = airlineIata,
            FlightIata = flightIata,
            FlightIcao = JsonHelpers.GetStringOrNumber(raw, "flight_icao"),
            FlightNumber = flightNumber,
            CsAirlineIata = JsonHelpers.GetStringOrNumber(raw, "cs_airline_iata"),
            CsFlightIata = csFlightIata,
            DepIata = depIata,
            DepIcao = JsonHelpers.GetStringOrNumber(raw, "dep_icao"),
            DepTerminal = JsonHelpers.GetStringOrNumber(raw, "dep_terminal"),
            DepGate = JsonHelpers.GetStringOrNumber(raw, "dep_gate"),
            DepTime = JsonHelpers.GetStringOrNumber(raw, "dep_time"),
            DepTimeUtc = JsonHelpers.GetStringOrNumber(raw, "dep_time_utc"),
            DepEstimated = JsonHelpers.GetStringOrNumber(raw, "dep_estimated"),
            DepEstimatedUtc = JsonHelpers.GetStringOrNumber(raw, "dep_estimated_utc"),
            DepActual = JsonHelpers.GetStringOrNumber(raw, "dep_actual"),
            DepActualUtc = JsonHelpers.GetStringOrNumber(raw, "dep_actual_utc"),
            DepDelayed = depDelayed,
            ArrIata = arrIata,
            ArrIcao = JsonHelpers.GetStringOrNumber(raw, "arr_icao"),
            ArrTerminal = JsonHelpers.GetStringOrNumber(raw, "arr_terminal"),
            ArrGate = JsonHelpers.GetStringOrNumber(raw, "arr_gate"),
            ArrBaggage = JsonHelpers.GetStringOrNumber(raw, "arr_baggage"),
            ArrTime = JsonHelpers.GetStringOrNumber(raw, "arr_time"),
            ArrTimeUtc = JsonHelpers.GetStringOrNumber(raw, "arr_time_utc"),
            ArrEstimated = JsonHelpers.GetStringOrNumber(raw, "arr_estimated"),
            ArrEstimatedUtc = JsonHelpers.GetStringOrNumber(raw, "arr_estimated_utc"),
            ArrActual = JsonHelpers.GetStringOrNumber(raw, "arr_actual"),
            ArrActualUtc = JsonHelpers.GetStringOrNumber(raw, "arr_actual_utc"),
            ArrDelayed = arrDelayed,
            Status = status,
            StatusJa = StatusToJapanese(status),
            Duration = JsonHelpers.GetDoubleOrNull(raw, "duration"),
            Delayed = commonDelayed,
            OtherIata = other,
            IsCodeshare = isCodeshare,
        };

        var scheduled = direction == FlightDirection.Arrival ? tempFlight.ArrTime : tempFlight.DepTime;
        var estimated = direction == FlightDirection.Arrival ? tempFlight.ArrEstimated : tempFlight.DepEstimated;
        var actual = direction == FlightDirection.Arrival ? tempFlight.ArrActual : tempFlight.DepActual;

        string? changed = null;
        if (actual is not null && IsStageTimeWithinGuard(tempFlight, direction, EffectiveTimeKind.Actual, utcOffsetSeconds))
        {
            changed = actual;
        }
        else if (estimated is not null && IsStageTimeWithinGuard(tempFlight, direction, EffectiveTimeKind.Estimated, utcOffsetSeconds))
        {
            changed = estimated;
        }

        // 異常時刻ガードにより推定・実績が破棄された場合は遅延バッジを出さず 0 分扱いとする。
        if ((actual is not null || estimated is not null) && changed is null)
        {
            delay = 0.0;
        }

        var (effectiveEpoch, effectiveKind) = ComputeEffectiveTime(tempFlight, direction, utcOffsetSeconds);
        return tempFlight with
        {
            DelayMinutes = delay,
            ScheduledTime = scheduled,
            ChangedTime = changed,
            EffectiveTimeEpochSeconds = effectiveEpoch,
            EffectiveKind = effectiveKind,
        };
    }

    private static List<ScheduledFlight> SortByEffective(
        IReadOnlyList<ScheduledFlight> flights,
        FlightDirection direction,
        long? utcOffsetSeconds)
    {
        var decorated = new List<(ScheduledFlight Flight, long? Effective)>(flights.Count);
        foreach (var f in flights)
        {
            var (eff, _) = ComputeEffectiveTime(f, direction, utcOffsetSeconds);
            decorated.Add((f, eff));
        }

        decorated.Sort((a, b) =>
        {
            if (a.Effective.HasValue != b.Effective.HasValue)
            {
                return a.Effective.HasValue ? -1 : 1;
            }

            if (a.Effective.HasValue && a.Effective.Value != b.Effective!.Value)
            {
                return a.Effective.Value.CompareTo(b.Effective.Value);
            }

            return string.CompareOrdinal(a.Flight.FlightIata ?? string.Empty, b.Flight.FlightIata ?? string.Empty);
        });

        var result = new List<ScheduledFlight>(decorated.Count);
        foreach (var item in decorated)
        {
            result.Add(item.Flight);
        }

        return result;
    }

    /// <summary>
    /// cutoff = now - 600 秒基準で並べ替える。
    /// グループ 0: effective >= cutoff（先頭・昇順）、グループ 1: effective < cutoff（末尾・昇順、hidePast 時は除外）、グループ 2: 時刻不明（末尾・常時保持）。
    /// </summary>
    public static List<ScheduledFlight> OrderFlights(
        IReadOnlyList<ScheduledFlight>? flights,
        FlightDirection direction,
        long nowEpochSeconds,
        bool hidePast = false,
        long? utcOffsetSeconds = null)
    {
        if (flights is null || flights.Count == 0)
        {
            return [];
        }

        var cutoff = nowEpochSeconds - PastCutoffSeconds;
        var decorated = new List<(ScheduledFlight Flight, long? Effective, int Group)>(flights.Count);

        foreach (var flight in flights)
        {
            var (effective, _) = ComputeEffectiveTime(flight, direction, utcOffsetSeconds);
            if (hidePast && effective.HasValue && effective.Value < cutoff)
            {
                continue;
            }

            var group = !effective.HasValue
                ? 2
                : effective.Value >= cutoff
                    ? 0
                    : 1;

            decorated.Add((flight, effective, group));
        }

        decorated.Sort((a, b) =>
        {
            var groupCmp = a.Group.CompareTo(b.Group);
            if (groupCmp != 0)
            {
                return groupCmp;
            }

            if (a.Effective.HasValue != b.Effective.HasValue)
            {
                return a.Effective.HasValue ? -1 : 1;
            }

            if (a.Effective.HasValue && a.Effective.Value != b.Effective!.Value)
            {
                return a.Effective.Value.CompareTo(b.Effective.Value);
            }

            return string.CompareOrdinal(a.Flight.FlightIata ?? string.Empty, b.Flight.FlightIata ?? string.Empty);
        });

        var result = new List<ScheduledFlight>(decorated.Count);
        foreach (var item in decorated)
        {
            result.Add(item.Flight);
        }

        return result;
    }

    /// <summary>
    /// 同じ相手空港・定刻（およびターミナル）の便を運航便 1 行へ集約する。元のリストおよび要素は変更しない。
    /// </summary>
    public static List<ScheduledFlight> AggregateCodeshares(
        IReadOnlyList<ScheduledFlight>? flights,
        FlightDirection direction,
        long? utcOffsetSeconds = null)
    {
        if (flights is null || flights.Count == 0)
        {
            return [];
        }

        var groups = new Dictionary<string, List<ScheduledFlight>>(StringComparer.Ordinal);
        var order = new List<string>();

        for (var i = 0; i < flights.Count; i++)
        {
            var flight = flights[i];
            var scheduled = direction == FlightDirection.Arrival ? flight.ArrTime : flight.DepTime;
            var terminal = direction == FlightDirection.Arrival ? flight.ArrTerminal : flight.DepTerminal;
            var key = flight.OtherIata is not null && scheduled is not null
                ? $"{flight.OtherIata}|{scheduled}|{terminal ?? string.Empty}"
                : $"\0{i.ToString(CultureInfo.InvariantCulture)}";

            if (!groups.TryGetValue(key, out var group))
            {
                group = [];
                groups[key] = group;
                order.Add(key);
            }

            group.Add(flight);
        }

        var aggregated = new List<ScheduledFlight>(order.Count);
        foreach (var key in order)
        {
            var group = groups[key];
            ScheduledFlight? operating = null;

            // 1. 他行の cs_flight_iata が指す便を運航便として優先する。
            foreach (var candidate in group)
            {
                if (candidate.FlightIata is null)
                {
                    continue;
                }

                if (group.Any(other =>
                    !ReferenceEquals(other, candidate) &&
                    string.Equals(other.CsFlightIata, candidate.FlightIata, StringComparison.Ordinal)))
                {
                    operating = candidate;
                    break;
                }
            }

            // 2. 無ければコードシェアではない便。
            operating ??= group.FirstOrDefault(f => !f.IsCodeshare);
            // 3. それも無ければ先頭行。
            operating ??= group[0];

            var seen = new HashSet<string>(StringComparer.Ordinal);
            var csList = new List<string>();
            foreach (var f in group)
            {
                if (!ReferenceEquals(f, operating) &&
                    f.FlightIata is not null &&
                    !string.Equals(f.FlightIata, operating.FlightIata, StringComparison.Ordinal) &&
                    seen.Add(f.FlightIata))
                {
                    csList.Add(f.FlightIata);
                }
            }

            csList.Sort(StringComparer.Ordinal);
            aggregated.Add(operating with
            {
                CodeshareFlights = csList,
                CodeshareCount = csList.Count,
            });
        }

        return SortByEffective(aggregated, direction, utcOffsetSeconds);
    }

    public static string? ExtractTimeHhMm(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        for (var i = 0; i <= text.Length - 5; i++)
        {
            if (char.IsAsciiDigit(text[i]) &&
                char.IsAsciiDigit(text[i + 1]) &&
                text[i + 2] == ':' &&
                char.IsAsciiDigit(text[i + 3]) &&
                char.IsAsciiDigit(text[i + 4]))
            {
                return text.Substring(i, 5);
            }
        }

        return null;
    }

    public static (string? TimeHhMm, EffectiveTimeKind Kind) GetDisplayTime(
        ScheduledFlight flight,
        FlightDirection direction,
        long? utcOffsetSeconds = null)
    {
        ArgumentNullException.ThrowIfNull(flight);

        var scheduled = direction == FlightDirection.Arrival ? flight.ArrTime : flight.DepTime;
        var estimated = direction == FlightDirection.Arrival ? flight.ArrEstimated : flight.DepEstimated;
        var actual = direction == FlightDirection.Arrival ? flight.ArrActual : flight.DepActual;

        if (actual is not null && IsStageTimeWithinGuard(flight, direction, EffectiveTimeKind.Actual, utcOffsetSeconds))
        {
            return (ExtractTimeHhMm(actual), EffectiveTimeKind.Actual);
        }

        if (estimated is not null && IsStageTimeWithinGuard(flight, direction, EffectiveTimeKind.Estimated, utcOffsetSeconds))
        {
            return (ExtractTimeHhMm(estimated), EffectiveTimeKind.Estimated);
        }

        return (ExtractTimeHhMm(scheduled), EffectiveTimeKind.Scheduled);
    }

    /// <summary>
    /// 時刻列表示。変更時は "21:38->23:11" の ASCII 矢印併記。
    /// </summary>
    public static string FormatTimePairText(
        ScheduledFlight flight,
        FlightDirection direction,
        long? utcOffsetSeconds = null)
    {
        ArgumentNullException.ThrowIfNull(flight);

        var scheduled = direction == FlightDirection.Arrival ? flight.ArrTime : flight.DepTime;
        var estimated = direction == FlightDirection.Arrival ? flight.ArrEstimated : flight.DepEstimated;
        var actual = direction == FlightDirection.Arrival ? flight.ArrActual : flight.DepActual;

        string? changed = null;
        if (actual is not null && IsStageTimeWithinGuard(flight, direction, EffectiveTimeKind.Actual, utcOffsetSeconds))
        {
            changed = actual;
        }
        else if (estimated is not null && IsStageTimeWithinGuard(flight, direction, EffectiveTimeKind.Estimated, utcOffsetSeconds))
        {
            changed = estimated;
        }

        var schedHhMm = ExtractTimeHhMm(scheduled);
        var changedHhMm = ExtractTimeHhMm(changed);

        if (schedHhMm is not null && changedHhMm is not null &&
            !string.Equals(schedHhMm, changedHhMm, StringComparison.Ordinal))
        {
            return $"{schedHhMm}->{changedHhMm}";
        }

        return schedHhMm ?? changedHhMm ?? "--:--";
    }

    public static bool ShouldShowDelayBadge(ScheduledFlight flight) =>
        flight.DelayMinutes.HasValue && flight.DelayMinutes.Value >= DelayBadgeThresholdMinutes;

    public static string FormatTerminalGateText(ScheduledFlight flight, FlightDirection direction)
    {
        ArgumentNullException.ThrowIfNull(flight);

        static string? Prefixed(string? value, string prefix)
        {
            var trimmed = JsonHelpers.TrimToNull(value);
            if (trimmed is null)
            {
                return null;
            }

            return char.IsAsciiDigit(trimmed[0]) ? prefix + trimmed : trimmed;
        }

        var parts = new List<string>(3);
        if (direction == FlightDirection.Arrival)
        {
            if (Prefixed(flight.ArrTerminal, "T") is { } t) parts.Add(t);
            if (Prefixed(flight.ArrGate, "G") is { } g) parts.Add(g);
            if (Prefixed(flight.ArrBaggage, "B") is { } b) parts.Add(b);
        }
        else
        {
            if (Prefixed(flight.DepTerminal, "T") is { } t) parts.Add(t);
            if (Prefixed(flight.DepGate, "G") is { } g) parts.Add(g);
        }

        return string.Join(" / ", parts);
    }

    public static string FormatFlightLabel(ScheduledFlight flight)
    {
        ArgumentNullException.ThrowIfNull(flight);

        var label = flight.FlightIata ?? "便名不明";
        if (flight.CodeshareCount > 0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{label} (+他{flight.CodeshareCount}便)");
        }

        if (flight.IsCodeshare)
        {
            return $"{label} (CS)";
        }

        return label;
    }

    /// <summary>
    /// 短い都市名を返す。内蔵辞書に無い場合は空港名の接尾辞を落として UTF-8 24 バイト以内なら返す。
    /// </summary>
    public static string? GetShortName(string? iata, string? fallbackAirportName = null)
    {
        var code = NormalizeIata(iata);
        if (code is not null && ShortNames.TryGetValue(code, out var shortName))
        {
            return shortName;
        }

        return DeriveShortName(fallbackAirportName);
    }

    private static string? DeriveShortName(string? rawName)
    {
        var name = JsonHelpers.TrimToNull(rawName);
        if (name is null)
        {
            return null;
        }

        var dotIndex = name.IndexOf('・');
        if (dotIndex >= 0 && dotIndex + 1 < name.Length)
        {
            var after = name[(dotIndex + 1)..];
            if (!after.Any(c => (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z')))
            {
                name = after;
            }
        }

        name = StripSuffix(name, "国際空港");
        name = StripSuffix(name, "空港");
        name = StripSuffix(name, "International Airport");
        name = StripSuffix(name, "Airport");
        name = StripSuffix(name, "Airfield");
        name = StripSuffix(name, "International");
        name = JsonHelpers.TrimToNull(name);

        if (name is null || Encoding.UTF8.GetByteCount(name) > 24)
        {
            return null;
        }

        return name;
    }

    private static string StripSuffix(string value, string suffix) =>
        value.EndsWith(suffix, StringComparison.Ordinal)
            ? value[..^suffix.Length].TrimEnd()
            : value;

    public static string FormatCounterpartText(string? iata, string? fallbackAirportName = null)
    {
        var code = NormalizeIata(iata) ?? JsonHelpers.TrimToNull(iata) ?? "?";
        var shortName = GetShortName(code, fallbackAirportName);
        return shortName is not null ? $"{code} {shortName}" : code;
    }

    /// <summary>
    /// 航空機 1 件を近傍推定分類（到着／出発／地上／対象外）する。
    /// BearingDeg は空港から機体への方位（度）であること。
    /// </summary>
    public static NearbyFlightCategory? ClassifyNearby(AircraftRecord? aircraft)
    {
        if (aircraft is null || aircraft.DistanceKm > NearbyRangeKm)
        {
            return null;
        }

        if (aircraft.IsGround)
        {
            return aircraft.DistanceKm <= NearbyGroundMaxKm ? NearbyFlightCategory.Ground : null;
        }

        if (!aircraft.TrackDeg.HasValue)
        {
            return null;
        }

        var toAirportRad = (aircraft.TrackDeg.Value - (aircraft.BearingDeg + 180.0)) * (Math.PI / 180.0);
        var fromAirportRad = (aircraft.TrackDeg.Value - aircraft.BearingDeg) * (Math.PI / 180.0);
        var approach = Math.Cos(toAirportRad);
        var depart = Math.Cos(fromAirportRad);

        var rate = aircraft.BaroRateFpm ?? 0.0;
        var alt = aircraft.AltitudeFt ?? 99999.0;

        if (approach > 0.5 && (rate <= -300.0 || (alt <= 3000.0 && rate < 100.0)))
        {
            return NearbyFlightCategory.Arrival;
        }

        if (depart > 0.5 && (rate >= 300.0 || (alt <= 3000.0 && rate > -100.0)))
        {
            return NearbyFlightCategory.Departure;
        }

        return null;
    }

    /// <summary>
    /// 航空機一覧を到着推定／出発推定／地上へ分け、各区分を空港に近い順に並べる。
    /// </summary>
    public static NearbyClassificationResult ClassifyNearbyList(IEnumerable<AircraftRecord>? aircraft)
    {
        var arrivals = new List<AircraftRecord>();
        var departures = new List<AircraftRecord>();
        var ground = new List<AircraftRecord>();

        if (aircraft is not null)
        {
            foreach (var ac in aircraft)
            {
                switch (ClassifyNearby(ac))
                {
                    case NearbyFlightCategory.Arrival:
                        arrivals.Add(ac);
                        break;
                    case NearbyFlightCategory.Departure:
                        departures.Add(ac);
                        break;
                    case NearbyFlightCategory.Ground:
                        ground.Add(ac);
                        break;
                }
            }
        }

        static int CompareDistance(AircraftRecord a, AircraftRecord b) => a.DistanceKm.CompareTo(b.DistanceKm);
        arrivals.Sort(CompareDistance);
        departures.Sort(CompareDistance);
        ground.Sort(CompareDistance);

        return new NearbyClassificationResult(arrivals, departures, ground);
    }
}
