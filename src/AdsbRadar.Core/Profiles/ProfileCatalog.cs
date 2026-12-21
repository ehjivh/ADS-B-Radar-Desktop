using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using AdsbRadar.Core.Internal;

namespace AdsbRadar.Core.Profiles;

/// <summary>
/// 空域プロファイルの組み込み8件、検証、操作、および Kindle 版 profiles.json 互換コーデック。
/// </summary>
public static class ProfileCatalog
{
    public const int MaxProfiles = 32;
    public const int MaxNameUtf8Bytes = 120;

    public static readonly IReadOnlyList<int> ValidRangesKm = [10, 30, 50, 100, 200];

    /// <summary>
    /// 組み込みプリセット（仕様書 3.2）。座標は空域中心であり、航法用の標点ではない。
    /// 空港座標は Kindle 版と同じ OurAirports の値（2026-12-19 確認分）である。
    /// </summary>
    public static readonly IReadOnlyList<AirspaceProfile> Builtins =
    [
        new("builtin_misato", "紀美野（みさと天文台）", 34.144528, 135.406139, 50, "builtin"),
        new("builtin_kainan", "海南市（市役所付近）", 34.157500, 135.239690, 30, "builtin"),
        new("builtin_rjbb", "関西国際空港（KIX）", 34.427299, 135.244003, 50, "builtin"),
        new("builtin_rjoo", "大阪国際空港・伊丹（ITM）", 34.780853, 135.440829, 30, "builtin"),
        new("builtin_rjtt", "東京国際空港・羽田（HND）", 35.549678, 139.786958, 50, "builtin"),
        new("builtin_rjaa", "成田国際空港（NRT）", 35.768580, 140.388714, 50, "builtin"),
        new("builtin_rjff", "福岡空港（FUK）", 33.585899, 130.451004, 50, "builtin"),
        new("builtin_roah", "那覇空港（OKA）", 26.192437, 127.639804, 50, "builtin"),
    ];

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static bool IsValidRange(int rangeKm)
    {
        foreach (var r in ValidRangesKm)
        {
            if (r == rangeKm)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 編集画面の生文字列入力を検証する。成功時は true と正規化済み値を返し、失敗時は日本語の理由を返す。
    /// </summary>
    public static bool TryValidate(
        string? name,
        string? latText,
        string? lonText,
        string? rangeText,
        out ValidatedProfileInput? validated,
        out string? error)
    {
        validated = null;

        if (!double.TryParse(latText?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var lat))
        {
            error = "緯度が数値でない";
            return false;
        }

        if (!double.TryParse(lonText?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var lon))
        {
            error = "経度が数値でない";
            return false;
        }

        if (!int.TryParse(rangeText?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var rangeKm))
        {
            error = "レンジは 10／30／50／100／200 のいずれか";
            return false;
        }

        return TryValidate(name, lat, lon, rangeKm, out validated, out error);
    }

    /// <summary>
    /// プロファイル入力値を検証する。
    /// </summary>
    public static bool TryValidate(
        string? name,
        double lat,
        double lon,
        int rangeKm,
        out ValidatedProfileInput? validated,
        out string? error)
    {
        validated = null;

        if (name is null)
        {
            error = "名称が入力されていない";
            return false;
        }

        var trimmed = name.Trim();
        if (trimmed.Length == 0)
        {
            error = "名称が空である";
            return false;
        }

        if (Encoding.UTF8.GetByteCount(trimmed) > MaxNameUtf8Bytes)
        {
            error = "名称が長すぎる";
            return false;
        }

        if (!double.IsFinite(lat))
        {
            error = "緯度が数値でない";
            return false;
        }

        if (lat < -90.0 || lat > 90.0)
        {
            error = "緯度は -90〜90 の範囲で入力する";
            return false;
        }

        if (!double.IsFinite(lon))
        {
            error = "経度が数値でない";
            return false;
        }

        if (lon < -180.0 || lon > 180.0)
        {
            error = "経度は -180〜180 の範囲で入力する";
            return false;
        }

        if (!IsValidRange(rangeKm))
        {
            error = "レンジは 10／30／50／100／200 のいずれか";
            return false;
        }

        validated = new ValidatedProfileInput(trimmed, lat, lon, rangeKm);
        error = null;
        return true;
    }

    public static string NewUserId(IReadOnlySet<string> existingIds, long? nowEpochSeconds = null)
    {
        var stamp = nowEpochSeconds ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var baseId = $"user_{stamp.ToString(CultureInfo.InvariantCulture)}";
        var id = baseId;
        var suffix = 1;
        while (existingIds.Contains(id))
        {
            suffix++;
            id = $"{baseId}_{suffix.ToString(CultureInfo.InvariantCulture)}";
        }

        return id;
    }

    public static ProfileState CreateEmptyState()
    {
        var defaultId = Builtins[0].Id;
        return new ProfileState
        {
            CurrentId = defaultId,
            DefaultId = defaultId,
        };
    }

    /// <summary>
    /// 組み込み（レンジ上書き適用済み）＋ユーザー作成プロファイルを表示順で返す。
    /// </summary>
    public static List<AirspaceProfile> GetAll(ProfileState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        var result = new List<AirspaceProfile>(Builtins.Count + state.UserProfiles.Count);
        foreach (var b in Builtins)
        {
            var rangeKm = state.RangeOverrides.TryGetValue(b.Id, out var over) && IsValidRange(over)
                ? over
                : b.DefaultRangeKm;
            result.Add(b with { DefaultRangeKm = rangeKm });
        }

        foreach (var p in state.UserProfiles)
        {
            result.Add(p with { Kind = "user" });
        }

        return result;
    }

    public static AirspaceProfile? Find(ProfileState state, string? id)
    {
        if (string.IsNullOrEmpty(id))
        {
            return null;
        }

        foreach (var p in GetAll(state))
        {
            if (string.Equals(p.Id, id, StringComparison.Ordinal))
            {
                return p;
            }
        }

        return null;
    }

    public static HashSet<string> CollectIds(ProfileState state)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var b in Builtins)
        {
            ids.Add(b.Id);
        }

        foreach (var p in state.UserProfiles)
        {
            ids.Add(p.Id);
        }

        return ids;
    }

    /// <summary>
    /// ユーザープロファイルを追加する。
    /// </summary>
    public static bool TryAddUserProfile(
        ProfileState state,
        string name,
        double lat,
        double lon,
        int defaultRangeKm,
        string? note,
        long? nowEpochSeconds,
        out AirspaceProfile? created,
        out string? error)
    {
        created = null;
        if (Builtins.Count + state.UserProfiles.Count >= MaxProfiles)
        {
            error = $"プロファイルは最大 {MaxProfiles} 件まで";
            return false;
        }

        if (!TryValidate(name, lat, lon, defaultRangeKm, out var valid, out error))
        {
            return false;
        }

        var id = NewUserId(CollectIds(state), nowEpochSeconds);
        created = new AirspaceProfile(
            id,
            valid!.Name,
            valid.Lat,
            valid.Lon,
            valid.DefaultRangeKm,
            "user",
            JsonHelpers.TrimToNull(note));
        state.UserProfiles.Add(created);
        return true;
    }

    /// <summary>
    /// ユーザープロファイルを編集する。組み込みは編集不可。
    /// </summary>
    public static bool TryUpdateUserProfile(
        ProfileState state,
        string id,
        string name,
        double lat,
        double lon,
        int defaultRangeKm,
        string? note,
        out AirspaceProfile? updated,
        out string? error)
    {
        updated = null;
        var index = state.UserProfiles.FindIndex(p => string.Equals(p.Id, id, StringComparison.Ordinal));
        if (index < 0)
        {
            error = "編集対象のユーザープロファイルが見つからない";
            return false;
        }

        if (!TryValidate(name, lat, lon, defaultRangeKm, out var valid, out error))
        {
            return false;
        }

        updated = new AirspaceProfile(
            id,
            valid!.Name,
            valid.Lat,
            valid.Lon,
            valid.DefaultRangeKm,
            "user",
            JsonHelpers.TrimToNull(note));
        state.UserProfiles[index] = updated;
        return true;
    }

    /// <summary>
    /// 既存プロファイル（組み込み含む）を複製してユーザープロファイルとして追加する。
    /// </summary>
    public static bool TryDuplicate(
        ProfileState state,
        string sourceId,
        string? newName,
        long? nowEpochSeconds,
        out AirspaceProfile? duplicated,
        out string? error)
    {
        duplicated = null;
        var source = Find(state, sourceId);
        if (source is null)
        {
            error = "複製元のプロファイルが見つからない";
            return false;
        }

        var name = string.IsNullOrWhiteSpace(newName) ? $"{source.Name}（コピー）" : newName.Trim();
        return TryAddUserProfile(
            state,
            name,
            source.Lat,
            source.Lon,
            source.DefaultRangeKm,
            source.Note,
            nowEpochSeconds,
            out duplicated,
            out error);
    }

    /// <summary>
    /// ユーザープロファイルを削除する。組み込みは削除不可。
    /// </summary>
    public static bool TryDeleteUserProfile(ProfileState state, string id, out string? error)
    {
        if (Builtins.Any(b => string.Equals(b.Id, id, StringComparison.Ordinal)))
        {
            error = "組み込みプロファイルは削除できない";
            return false;
        }

        var removed = state.UserProfiles.RemoveAll(p => string.Equals(p.Id, id, StringComparison.Ordinal));
        if (removed == 0)
        {
            error = "削除対象のプロファイルが見つからない";
            return false;
        }

        state.RangeOverrides.Remove(id);
        if (string.Equals(state.CurrentId, id, StringComparison.Ordinal))
        {
            state.CurrentId = Builtins[0].Id;
        }

        if (string.Equals(state.DefaultId, id, StringComparison.Ordinal))
        {
            state.DefaultId = Builtins[0].Id;
        }

        error = null;
        return true;
    }

    /// <summary>
    /// プロファイルの既定レンジを更新する（組み込みは RangeOverrides へ保存）。
    /// </summary>
    public static bool TrySetDefaultRange(ProfileState state, string id, int rangeKm, out string? error)
    {
        if (!IsValidRange(rangeKm))
        {
            error = "レンジは 10／30／50／100／200 のいずれか";
            return false;
        }

        if (Builtins.Any(b => string.Equals(b.Id, id, StringComparison.Ordinal)))
        {
            state.RangeOverrides[id] = rangeKm;
            error = null;
            return true;
        }

        var index = state.UserProfiles.FindIndex(p => string.Equals(p.Id, id, StringComparison.Ordinal));
        if (index < 0)
        {
            error = "対象プロファイルが見つからない";
            return false;
        }

        state.UserProfiles[index] = state.UserProfiles[index] with { DefaultRangeKm = rangeKm };
        error = null;
        return true;
    }

    /// <summary>
    /// Kindle 版 profiles.json 互換形式の JSON 文字列へ変換する。
    /// </summary>
    public static string EncodeState(ProfileState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        var dto = new ProfileFileDto
        {
            Version = 1,
            CurrentId = state.CurrentId,
            DefaultId = state.DefaultId,
            RangeOverrides = new SortedDictionary<string, int>(state.RangeOverrides, StringComparer.Ordinal),
            Profiles = state.UserProfiles.Select(p => new UserProfileDto
            {
                Id = p.Id,
                Name = p.Name,
                Lat = p.Lat,
                Lon = p.Lon,
                DefaultRangeKm = p.DefaultRangeKm,
                Kind = "user",
                Note = p.Note,
            }).ToList(),
        };

        return JsonSerializer.Serialize(dto, WriteOptions) + "\n";
    }

    /// <summary>
    /// Kindle 版 profiles.json 互換の JSON 文字列を解析する。
    /// 破損 JSON・不正な値・重複 ID・上限超過は拒否し、黙って修復しない。
    /// </summary>
    public static bool TryDecodeState(string? text, out ProfileState? state, out string? error)
    {
        state = null;
        if (text is null)
        {
            error = "テキストが空である";
            return false;
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(text);
        }
        catch (JsonException ex)
        {
            error = $"JSONの解析に失敗した: {ex.Message}";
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

            var result = CreateEmptyState();

            if (root.TryGetProperty("current_id", out var currentProp) &&
                currentProp.ValueKind == JsonValueKind.String &&
                currentProp.GetString() is { } currentId)
            {
                result.CurrentId = currentId;
            }

            if (root.TryGetProperty("default_id", out var defaultProp) &&
                defaultProp.ValueKind == JsonValueKind.String &&
                defaultProp.GetString() is { } defaultId)
            {
                result.DefaultId = defaultId;
            }

            if (root.TryGetProperty("range_overrides", out var overridesProp) &&
                overridesProp.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in overridesProp.EnumerateObject())
                {
                    if (prop.Value.ValueKind == JsonValueKind.Number &&
                        prop.Value.TryGetInt32(out var r) &&
                        IsValidRange(r))
                    {
                        result.RangeOverrides[prop.Name] = r;
                    }
                }
            }

            if (root.TryGetProperty("profiles", out var profilesProp) &&
                profilesProp.ValueKind != JsonValueKind.Null)
            {
                if (profilesProp.ValueKind != JsonValueKind.Array)
                {
                    error = "profiles が配列ではない";
                    return false;
                }

                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var item in profilesProp.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                    {
                        error = "不正なプロファイル項目";
                        return false;
                    }

                    if (!item.TryGetProperty("id", out var idProp) ||
                        idProp.ValueKind != JsonValueKind.String ||
                        idProp.GetString() is not { } id ||
                        seen.Contains(id))
                    {
                        error = "不正または重複したプロファイル ID";
                        return false;
                    }

                    var name = item.TryGetProperty("name", out var nameProp) &&
                               nameProp.ValueKind == JsonValueKind.String
                        ? nameProp.GetString()
                        : null;
                    var lat = JsonHelpers.GetDoubleOrNull(item, "lat") ?? double.NaN;
                    var lon = JsonHelpers.GetDoubleOrNull(item, "lon") ?? double.NaN;
                    var rangeKm = JsonHelpers.GetIntOrNull(item, "default_range_km") ?? -1;

                    if (!TryValidate(name, lat, lon, rangeKm, out var valid, out var reason))
                    {
                        error = $"不正なプロファイル {id}: {reason}";
                        return false;
                    }

                    var note = JsonHelpers.GetTrimmedString(item, "note");
                    seen.Add(id);
                    result.UserProfiles.Add(new AirspaceProfile(
                        id,
                        valid!.Name,
                        valid.Lat,
                        valid.Lon,
                        valid.DefaultRangeKm,
                        "user",
                        note));
                }
            }

            if (result.UserProfiles.Count + Builtins.Count > MaxProfiles)
            {
                error = $"プロファイル数が上限（{MaxProfiles} 件）を超えている";
                return false;
            }

            state = result;
            error = null;
            return true;
        }
    }

    private sealed class ProfileFileDto
    {
        [JsonPropertyName("version")]
        public int Version { get; set; } = 1;

        [JsonPropertyName("current_id")]
        public string CurrentId { get; set; } = string.Empty;

        [JsonPropertyName("default_id")]
        public string DefaultId { get; set; } = string.Empty;

        [JsonPropertyName("range_overrides")]
        public SortedDictionary<string, int> RangeOverrides { get; set; } = new(StringComparer.Ordinal);

        [JsonPropertyName("profiles")]
        public List<UserProfileDto> Profiles { get; set; } = new();
    }

    private sealed class UserProfileDto
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = string.Empty;

        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("lat")]
        public double Lat { get; set; }

        [JsonPropertyName("lon")]
        public double Lon { get; set; }

        [JsonPropertyName("default_range_km")]
        public int DefaultRangeKm { get; set; }

        [JsonPropertyName("kind")]
        public string Kind { get; set; } = "user";

        [JsonPropertyName("note")]
        public string? Note { get; set; }
    }
}
