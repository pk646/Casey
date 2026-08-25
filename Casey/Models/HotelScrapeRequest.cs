using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;

namespace Casey.Models
{
    // Query parameters for GET /Hotel?arrivalDate=2026-09-01&departureDate=2026-09-04.
    public sealed class HotelScrapeRequest : IValidatableObject
    {
        [FromQuery(Name = "arrivalDate")]
        public DateOnly ArrivalDate { get; init; }

        [FromQuery(Name = "departureDate")]
        public DateOnly DepartureDate { get; init; }

        // Maps to the booking page's selectedAdultCount parameter.
        [FromQuery(Name = "adults")]
        public int Adults { get; init; } = 2;

        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            if (ArrivalDate == default)
            {
                yield return new ValidationResult(
                    "arrivalDate is required and must be in yyyy-MM-dd format.", new[] { nameof(ArrivalDate) });
            }

            if (DepartureDate == default)
            {
                yield return new ValidationResult(
                    "departureDate is required and must be in yyyy-MM-dd format.", new[] { nameof(DepartureDate) });
            }

            if (ArrivalDate != default && DepartureDate != default && DepartureDate <= ArrivalDate)
            {
                yield return new ValidationResult(
                    "departureDate must be after arrivalDate.", new[] { nameof(DepartureDate) });
            }

            if (Adults < 1)
            {
                yield return new ValidationResult("adults must be at least 1.", new[] { nameof(Adults) });
            }
        }
    }
}
