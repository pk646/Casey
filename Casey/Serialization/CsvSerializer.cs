using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json.Serialization;

namespace Casey.Serialization
{
    // Writes rows as CSV, using each JsonPropertyName as the column header.
    public static class CsvSerializer
    {
        // Casey's template renders timestamps like "6/1/2026 6:50".
        private const string DateTimeFormat = "M/d/yyyy H:mm";

        // The hotel brief asks for ISO-8601 UTC, e.g. "2026-08-23T10:15:00Z".
        private const string DateTimeOffsetFormat = "yyyy-MM-dd'T'HH:mm:ss'Z'";

        public static string Serialize<T>(IEnumerable<T> rows) =>
            Header<T>() + Environment.NewLine + SerializeRows(rows);

        // The header alone, to check an existing file's columns before appending.
        public static string Header<T>() =>
            string.Join(',', Columns<T>().Select(c => Escape(c.Header)));

        // The data rows with no header, for appending to a file that already carries one.
        public static string SerializeRows<T>(IEnumerable<T> rows)
        {
            var columns = Columns<T>();
            var builder = new StringBuilder();

            foreach (var row in rows)
            {
                builder.AppendLine(string.Join(',', columns.Select(c => Escape(Format(c.Property.GetValue(row))))));
            }

            return builder.ToString();
        }

        // Declaration order is the column order the templates expect.
        private static (string Header, PropertyInfo Property)[] Columns<T>() => typeof(T)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.GetIndexParameters().Length == 0)
            .Select(p => (Header: p.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? p.Name, Property: p))
            .ToArray();

        // Null becomes an empty cell — the brief requires blanks, never 0 or a guess.
        private static string Format(object? value) => value switch
        {
            null => string.Empty,
            DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            DateTimeOffset dto => dto.ToUniversalTime().ToString(DateTimeOffsetFormat, CultureInfo.InvariantCulture),
            DateTime dt => dt.ToString(DateTimeFormat, CultureInfo.InvariantCulture),
            bool b => b ? "true" : "false",
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? string.Empty
        };

        private static string Escape(string value)
        {
            if (value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) < 0)
            {
                return value;
            }

            return $"\"{value.Replace("\"", "\"\"")}\"";
        }
    }
}
