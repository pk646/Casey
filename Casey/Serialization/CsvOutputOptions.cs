namespace Casey.Serialization
{
    // Bound from the "CsvOutput" section of appsettings.json.
    public sealed class CsvOutputOptions
    {
        public const string SectionName = "CsvOutput";

        // Set false to stop the API writing to the filesystem at all.
        public bool Enabled { get; set; } = true;

        // Where the file lives on Windows.
        public string CaseyPathWindows { get; set; } =
            @"%USERPROFILE%\OneDrive\Documents\CASEYS_TEMPLATE.csv";

        // The same file on macOS and Linux.
        public string CaseyPathMacOs { get; set; } =
            "~/OneDrive/Documents/CASEYS_TEMPLATE.csv";

        // The hotel deliverable on Windows.
        public string HotelPathWindows { get; set; } =
            @"%USERPROFILE%\OneDrive\Documents\HOTEL_TEMPLATE.csv";

        // The hotel deliverable on macOS and Linux.
        public string HotelPathMacOs { get; set; } =
            "~/OneDrive/Documents/HOTEL_TEMPLATE.csv";
    }
}
