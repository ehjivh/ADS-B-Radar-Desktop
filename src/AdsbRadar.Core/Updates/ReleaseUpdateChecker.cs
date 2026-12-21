using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using AdsbRadar.Core.Http;
using AdsbRadar.Core.Internal;

namespace AdsbRadar.Core.Updates;

/// <summary>
/// GitHub Releases の添付アセット情報。
/// </summary>
public sealed record ReleaseAsset(
    string Name,
    string DownloadUrl,
    long? SizeBytes);

/// <summary>
/// GitHub Releases 最新版情報。
/// </summary>
public sealed record ReleaseInfo(
    string Tag,
    string? Name,
    string? HtmlUrl,
    string? Notes,
    IReadOnlyList<ReleaseAsset> Assets);

/// <summary>
/// GitHub Releases による更新確認ロジック（デスクトップ版は確認と案内のみ行い自己置換はしない）。
/// Kindle 版 adsbradar_update.lua をベースにデスクトップ向けに整理したものである。
/// </summary>
public static class ReleaseUpdateChecker
{
    public const string DefaultRepository = "ehjivh/ADS-B-Radar-Desktop";

    public static string BuildLatestReleaseUrl(string repository = DefaultRepository) =>
        $"https://api.github.com/repos/{repository}/releases/latest";

    /// <summary>
    /// 版文字列を比較する（"v0.3.1" と "0.3.1" は同値）。a が新しければ 1、古ければ -1、同じなら 0。
    /// </summary>
    public static int CompareVersions(string? a, string? b)
    {
        var pa = ExtractVersionParts(a);
        var pb = ExtractVersionParts(b);
        var maxLen = Math.Max(pa.Count, pb.Count);

        for (var i = 0; i < maxLen; i++)
        {
            var x = i < pa.Count ? pa[i] : 0;
            var y = i < pb.Count ? pb[i] : 0;
            if (x != y)
            {
                return x > y ? 1 : -1;
            }
        }

        return 0;
    }

    public static bool IsNewer(string? tag, string? current) =>
        CompareVersions(tag, current) > 0;

    private static List<int> ExtractVersionParts(string? version)
    {
        var list = new List<int>();
        if (string.IsNullOrWhiteSpace(version))
        {
            return list;
        }

        var trimmed = version.Trim();
        if (trimmed.StartsWith("v", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[1..];
        }

        var number = 0;
        var inNumber = false;
        foreach (var ch in trimmed)
        {
            if (ch >= '0' && ch <= '9')
            {
                number = number * 10 + (ch - '0');
                inNumber = true;
            }
            else if (inNumber)
            {
                list.Add(number);
                number = 0;
                inNumber = false;
            }
        }

        if (inNumber)
        {
            list.Add(number);
        }

        return list;
    }

    /// <summary>
    /// GitHub Releases API の JSON 応答を解析する。
    /// </summary>
    public static bool TryParseLatestReleaseJson(string? json, out ReleaseInfo? release)
    {
        release = null;
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            return false;
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            var tag = JsonHelpers.GetTrimmedString(root, "tag_name");
            if (tag is null)
            {
                return false;
            }

            var assets = new List<ReleaseAsset>();
            if (root.TryGetProperty("assets", out var assetsProp) && assetsProp.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in assetsProp.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    var name = JsonHelpers.GetTrimmedString(item, "name");
                    var url = JsonHelpers.GetTrimmedString(item, "browser_download_url");
                    if (name is null || url is null)
                    {
                        continue;
                    }

                    long? size = null;
                    if (item.TryGetProperty("size", out var sizeProp) &&
                        sizeProp.ValueKind == JsonValueKind.Number &&
                        sizeProp.TryGetInt64(out var s))
                    {
                        size = s;
                    }

                    assets.Add(new ReleaseAsset(name, url, size));
                }
            }

            var notes = root.TryGetProperty("body", out var bodyProp) && bodyProp.ValueKind == JsonValueKind.String
                ? bodyProp.GetString()
                : null;

            release = new ReleaseInfo(
                Tag: tag,
                Name: JsonHelpers.GetTrimmedString(root, "name"),
                HtmlUrl: JsonHelpers.GetTrimmedString(root, "html_url"),
                Notes: notes,
                Assets: assets);
            return true;
        }
    }

    /// <summary>
    /// リリースノート本文から見出し記号や Markdown リンクを落とした短い要約を生成する。
    /// </summary>
    public static string? SummarizeNotes(string? body, int maxLines = 6, int maxChars = 400)
    {
        if (string.IsNullOrEmpty(body))
        {
            return null;
        }

        var lines = new List<string>(maxLines);
        foreach (var rawLine in body.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            line = Regex.Replace(line, @"^\s*#+\s*", string.Empty);
            line = Regex.Replace(line, @"\[([^\]]+)\]\([^)]*\)", "$1");
            line = Regex.Replace(line, @"^\s*[-*]\s+", "・");
            line = line.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            lines.Add(line);
            if (lines.Count >= maxLines)
            {
                break;
            }
        }

        if (lines.Count == 0)
        {
            return null;
        }

        var text = string.Join('\n', lines);
        if (text.Length > maxChars)
        {
            text = text[..maxChars] + "…";
        }

        return text;
    }

    /// <summary>
    /// GitHub Releases の最新版情報を取得する。404 は「リリース未公開」として null を返す。
    /// </summary>
    public static async Task<ReleaseInfo?> FetchLatestAsync(
        IHttpTransport transport,
        string repository = DefaultRepository,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(transport);

        var url = BuildLatestReleaseUrl(repository);
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Accept"] = "application/vnd.github+json",
        };

        var response = await transport.GetAsync(
            new HttpTransportRequest(url, headers, TimeSpan.FromSeconds(15)),
            cancellationToken).ConfigureAwait(false);

        if (response.StatusCode == 404)
        {
            return null;
        }

        if (!response.IsSuccess)
        {
            throw new InvalidOperationException($"GitHub Releases HTTP {response.StatusCode}");
        }

        return TryParseLatestReleaseJson(response.BodyAsUtf8(), out var release) ? release : null;
    }
}
