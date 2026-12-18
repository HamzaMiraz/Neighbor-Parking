using System.Collections.Frozen;
using System.Text.Json;

namespace NeighborParking.Api.Common;

/// <summary>
/// Converts enums to and from SCREAMING_SNAKE_CASE text. The same mapping is used by JSON
/// serialization and by the database value converters, so API values match stored values.
/// </summary>
public static class EnumText<T> where T : struct, Enum
{
    private static readonly FrozenDictionary<T, string> ToTextMap =
        Enum.GetValues<T>().ToFrozenDictionary(v => v, v => JsonNamingPolicy.SnakeCaseUpper.ConvertName(v.ToString()));

    private static readonly FrozenDictionary<string, T> FromTextMap =
        ToTextMap.ToFrozenDictionary(x => x.Value, x => x.Key, StringComparer.Ordinal);

    public static string ToText(T value) => ToTextMap[value];

    public static T Parse(string text) =>
        FromTextMap.TryGetValue(text, out var value)
            ? value
            : throw new InvalidOperationException($"Unknown {typeof(T).Name} value '{text}'.");

    public static bool TryParse(string? text, out T value)
    {
        if (text is not null && FromTextMap.TryGetValue(text.Trim().ToUpperInvariant(), out value)) return true;
        value = default;
        return false;
    }

    public static IEnumerable<string> AllText => ToTextMap.Values;
}

public static class JsonDefaults
{
    public static void Configure(JsonSerializerOptions options)
    {
        options.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        options.DictionaryKeyPolicy = JsonNamingPolicy.CamelCase;
        options.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper, allowIntegerValues: false));
        options.DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull;
        options.UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Skip;
        options.MaxDepth = 16;
    }

    public static readonly JsonSerializerOptions Options = Create();

    private static JsonSerializerOptions Create()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        Configure(options);
        return options;
    }
}

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount)
{
    public int TotalPages => PageSize == 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);
}

public static class Paging
{
    public static (int Page, int PageSize) Clamp(int? page, int? pageSize, int defaultSize = 25, int maxSize = 100) =>
        (Math.Max(1, page ?? 1), Math.Clamp(pageSize ?? defaultSize, 1, maxSize));
}
