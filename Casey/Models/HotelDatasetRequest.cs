using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;

namespace Casey.Models
{
    // Query parameters for GET /Hotel/dataset?startDate=2026-09-03.
    public sealed class HotelDatasetRequest : IValidatableObject
    {
        [FromQuery(Name = "startDate")]
        public DateOnly StartDate { get; init; }

        // Length of each stay window.
        [FromQuery(Name = "nights")]
        public int Nights { get; init; } = 1;

        // Days between the start of one window and the start of the next.
        [FromQuery(Name = "strideDays")]
        public int StrideDays { get; init; } = 2;

        // Row count to stop at.
        [FromQuery(Name = "targetRows")]
        public int TargetRows { get; init; } = 100;

        [FromQuery(Name = "adults")]
        public int Adults { get; init; } = 2;

        // Hard stop so an unreachable target cannot walk the calendar forever.
        [FromQuery(Name = "maxWindows")]
        public int MaxWindows { get; init; } = 12;

        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            if (StartDate == default)
            {
                yield return new ValidationResult(
                    "startDate is required and must be in yyyy-MM-dd format.", new[] { nameof(StartDate) });
            }

            if (Nights < 1)
            {
                yield return new ValidationResult("nights must be at least 1.", new[] { nameof(Nights) });
            }

            if (StrideDays < 1)
            {
                yield return new ValidationResult("strideDays must be at least 1.", new[] { nameof(StrideDays) });
            }

            if (TargetRows < 1)
            {
                yield return new ValidationResult("targetRows must be at least 1.", new[] { nameof(TargetRows) });
            }

            if (Adults < 1)
            {
                yield return new ValidationResult("adults must be at least 1.", new[] { nameof(Adults) });
            }

            if (MaxWindows is < 1 or > 60)
            {
                yield return new ValidationResult(
                    "maxWindows must be between 1 and 60.", new[] { nameof(MaxWindows) });
            }
        }
    }
}
