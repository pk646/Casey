using System.Text.Json;

namespace Casey.Scrapers
{
    // Missing fields read as null instead of throwing; both sites change without notice.
    internal static class JsonElementExtensions
    {
        public static JsonElement GetPropertyOrDefault(this JsonElement element, string name) =>
            element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value)
                ? value
                : default;

        public static string? ToStringValue(this JsonElement element) => element.ValueKind switch
        {
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Number => element.ToString(),
            _ => null
        };

        public static double? ToDoubleValue(this JsonElement element) =>
            element.ValueKind == JsonValueKind.Number && element.TryGetDouble(out var value) ? value : null;

        public static int? ToIntValue(this JsonElement element) =>
            element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out var value) ? value : null;

        public static decimal? ToDecimalValue(this JsonElement element) =>
            element.ValueKind == JsonValueKind.Number && element.TryGetDecimal(out var value) ? value : null;
    }
}
