using System.Globalization;
using System.Text.Json;

namespace AdsbRadar.Core.Internal;

/// <summary>
/// 外部 API 応答の数値・文字列混在 JSON を安全に読み取るための内部補助。
/// </summary>
internal static class JsonHelpers
{
    public static string? GetTrimmedString(JsonElement obj, string propertyName)
    {
        if (obj.ValueKind != JsonValueKind.Object ||
            !obj.TryGetProperty(propertyName, out var prop))
        {
            return null;
        }

        return prop.ValueKind switch
        {
            JsonValueKind.String => TrimToNull(prop.GetString()),
            _ => null,
        };
    }

    public static string? GetStringOrNumber(JsonElement obj, string propertyName)
    {
        if (obj.ValueKind != JsonValueKind.Object ||
            !obj.TryGetProperty(propertyName, out var prop))
        {
            return null;
        }

        return prop.ValueKind switch
        {
            JsonValueKind.String => TrimToNull(prop.GetString()),
            JsonValueKind.Number => prop.GetRawText(),
            _ => null,
        };
    }

    public static double? GetDoubleOrNull(JsonElement obj, string propertyName)
    {
        if (obj.ValueKind != JsonValueKind.Object ||
            !obj.TryGetProperty(propertyName, out var prop))
        {
            return null;
        }

        return ToDoubleOrNull(prop);
    }

    public static double? ToDoubleOrNull(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Number && element.TryGetDouble(out var n))
        {
            return double.IsFinite(n) ? n : null;
        }

        if (element.ValueKind == JsonValueKind.String &&
            double.TryParse(
                element.GetString(),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var parsed) &&
            double.IsFinite(parsed))
        {
            return parsed;
        }

        return null;
    }

    public static int? GetIntOrNull(JsonElement obj, string propertyName)
    {
        if (obj.ValueKind != JsonValueKind.Object ||
            !obj.TryGetProperty(propertyName, out var prop))
        {
            return null;
        }

        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var i))
        {
            return i;
        }

        var d = ToDoubleOrNull(prop);
        if (d.HasValue && d.Value >= int.MinValue && d.Value <= int.MaxValue)
        {
            return (int)d.Value;
        }

        return null;
    }

    public static bool? GetBoolOrNull(JsonElement obj, string propertyName)
    {
        if (obj.ValueKind != JsonValueKind.Object ||
            !obj.TryGetProperty(propertyName, out var prop))
        {
            return null;
        }

        return prop.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null,
        };
    }

    public static string? TrimToNull(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }
}
