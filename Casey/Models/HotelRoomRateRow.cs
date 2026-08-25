using System.Text.Json.Serialization;

namespace Casey.Models
{
    // One row of the deliverable: a (room, rate plan, date range) triple.
    public sealed class HotelRoomRateRow
    {
        [JsonPropertyName("check_in_date")]
        public DateOnly CheckInDate { get; set; }

        [JsonPropertyName("check_out_date")]
        public DateOnly CheckOutDate { get; set; }

        [JsonPropertyName("room_name")]
        public string? RoomName { get; set; }

        [JsonPropertyName("max_occupancy")]
        public int? MaxOccupancy { get; set; }

        [JsonPropertyName("room_size_sqm")]
        public double? RoomSizeSqm { get; set; }

        [JsonPropertyName("bed_type")]
        public string? BedType { get; set; }

        // Semicolon-separated list, e.g. "No smoking; A/C; Minibar".
        [JsonPropertyName("amenities")]
        public string? Amenities { get; set; }

        [JsonPropertyName("price")]
        public decimal? Price { get; set; }

        [JsonPropertyName("currency")]
        public string Currency { get; set; } = "USD";

        // One of the AvailabilityStatuses values.
        [JsonPropertyName("availability_status")]
        public string AvailabilityStatus { get; set; } = AvailabilityStatuses.Available;

        [JsonPropertyName("scraped_at")]
        public DateTimeOffset ScrapedAt { get; set; }
    }

    // Allowed values for AvailabilityStatus.
    public static class AvailabilityStatuses
    {
        public const string Available = "available";

        // One status value used consistently; UnavailableReason carries the distinction.
        public const string SoldOut = "sold_out";
    }

    // Allowed values for UnavailableReason.
    public static class UnavailableReasons
    {
        // The rate plan exists and is priced, but wants more nights than were asked for.
        public const string MinStayNotMet = "min_stay_not_met";

        // The site flagged the rate unbookable for a reason it did not spell out.
        public const string NotBookableForWindow = "not_bookable_for_window";

        // The room card came back with no rate plans at all.
        public const string NoRateOffered = "no_rate_offered";

        // The window returned no room cards whatsoever.
        public const string NoRoomsReturned = "no_rooms_returned";

        // Every attempt at this window was blocked, so the window is recorded as a gap.
        public const string ScrapeBlocked = "scrape_blocked";
    }
}
