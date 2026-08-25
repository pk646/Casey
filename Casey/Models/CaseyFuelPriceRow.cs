using System.Text.Json.Serialization;

namespace Casey.Models
{
    // A single row of Casey's fuel price data, one per (store, fuel type).
    public sealed class CaseyFuelPriceRow
    {
        [JsonPropertyName("ADDRESS")]
        public string? Address { get; set; }

        [JsonPropertyName("CITY")]
        public string? City { get; set; }

        [JsonPropertyName("STATE")]
        public string? State { get; set; }

        [JsonPropertyName("ZIP")]
        public string? Zip { get; set; }

        [JsonPropertyName("COUNTRY")]
        public string? Country { get; set; } = "USA";

        [JsonPropertyName("LAT")]
        public double? Lat { get; set; }

        [JsonPropertyName("LONG")]
        public double? Long { get; set; }

        [JsonPropertyName("STORE_ID")]
        public string? StoreId { get; set; }

        [JsonPropertyName("FUELTYPE")]
        public string? FuelType { get; set; }

        [JsonPropertyName("FUELPRICE")]
        public decimal? FuelPrice { get; set; }

        [JsonPropertyName("BRAND")]
        public string? Brand { get; set; } = "Casey's";

        [JsonPropertyName("SCRAPPED_TIME_STAMP")]
        public DateTime ScrappedTimeStamp { get; set; }
    }
}
