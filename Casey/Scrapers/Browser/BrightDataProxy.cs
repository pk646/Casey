using System.Globalization;
using System.Text;

namespace Casey.Scrapers.Browser
{
    // A Bright Data super-proxy endpoint, parsed from the "host:port:username:password" form.
    public sealed record BrightDataProxy(string Host, int Port, string Username, string Password)
    {
        public string Server => $"http://{Host}:{Port}";

        // Returns null for blank configuration so a tier can simply be left unset.
        public static BrightDataProxy? Parse(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return null;
            }

            var parts = raw.Split(':');
            if (parts.Length != 4 || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var port))
            {
                throw new FormatException(
                    $"Proxy must be 'host:port:username:password' but was '{raw}'.");
            }

            return new BrightDataProxy(parts[0], port, parts[2], parts[3]);
        }

        // Bright Data reads its targeting flags out of the username rather than a separate API.
        public string BuildUsername(string? country, string? session)
        {
            var builder = new StringBuilder(Username);

            if (!string.IsNullOrWhiteSpace(country))
            {
                builder.Append("-country-").Append(country.Trim().ToLowerInvariant());
            }

            if (!string.IsNullOrWhiteSpace(session))
            {
                builder.Append("-session-").Append(session);
            }

            return builder.ToString();
        }
    }
}
