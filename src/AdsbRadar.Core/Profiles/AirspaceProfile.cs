namespace AdsbRadar.Core.Profiles;

/// <summary>
/// 空域プロファイル1件のモデル。組み込みプリセットまたはユーザー作成。
/// </summary>
public sealed record AirspaceProfile(
    string Id,
    string Name,
    double Lat,
    double Lon,
    int DefaultRangeKm,
    string Kind,
    string? Note = null)
{
    public bool IsBuiltin => string.Equals(Kind, "builtin", StringComparison.Ordinal);
}

/// <summary>
/// プロファイルの入力検証結果。
/// </summary>
public sealed record ValidatedProfileInput(
    string Name,
    double Lat,
    double Lon,
    int DefaultRangeKm);

/// <summary>
/// Kindle 版 profiles.json と互換の永続状態。
/// 組み込みプリセット本体はコードに置き、既定レンジの変更分のみ RangeOverrides で保持する。
/// </summary>
public sealed class ProfileState
{
    public string CurrentId { get; set; } = string.Empty;
    public string DefaultId { get; set; } = string.Empty;
    public Dictionary<string, int> RangeOverrides { get; set; } = new(StringComparer.Ordinal);
    public List<AirspaceProfile> UserProfiles { get; set; } = new();
}
