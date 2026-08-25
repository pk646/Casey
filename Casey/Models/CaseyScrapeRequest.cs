using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;

namespace Casey.Models
{
    // Query parameters for GET /Casey?city=Springdale&state=AR&zip=72764.
    public sealed class CaseyScrapeRequest : IValidatableObject
    {
        private readonly string? _city;
        private readonly string? _state;
        private readonly string? _zip;

        [FromQuery(Name = "city")]
        public string? City
        {
            get => _city;
            init => _city = Clean(value);
        }

        [FromQuery(Name = "state")]
        public string? State
        {
            get => _state;
            init => _state = Clean(value);
        }

        [FromQuery(Name = "zip")]
        public string? Zip
        {
            get => _zip;
            init => _zip = Clean(value);
        }

        // Strips the whitespace and stray separators a hand-written query string leaves behind.
        private static string? Clean(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }

            var cleaned = value.Trim().Trim(',', ';', '.').Trim();
            return string.IsNullOrWhiteSpace(cleaned) ? null : cleaned;
        }

        // The parameters joined as typed into the site's search box, e.g. "Springdale, AR 72764".
        public string SearchTerm
        {
            get
            {
                var cityState = string.Join(", ", new[] { City, State }.Where(p => !string.IsNullOrWhiteSpace(p)));
                return string.Join(' ', new[] { cityState, Zip }.Where(p => !string.IsNullOrWhiteSpace(p))).Trim();
            }
        }

        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            if (string.IsNullOrWhiteSpace(SearchTerm))
            {
                yield return new ValidationResult(
                    "Supply at least one of city, state or zip.",
                    new[] { nameof(City), nameof(State), nameof(Zip) });
            }
        }
    }
}
