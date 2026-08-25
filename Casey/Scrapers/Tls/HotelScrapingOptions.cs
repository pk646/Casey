namespace Casey.Scrapers.Tls
{
    // Bound from the "HotelScraping" section of appsettings.json.
    public sealed class HotelScrapingOptions
    {
        public const string SectionName = "HotelScraping";

        public string BaseUrl { get; set; } = "https://www.secure-hotel-booking.com/d-edgebackend/redirect/J1HM";

        // Page the requests claim to come from; DataDome checks it against the origin.
        public string Referer { get; set; } =
            "https://www.secure-hotel-booking.com/d-edge/redirect/J1HM/en-US/RoomSelection";

        // A tls-client profile name, e.g. chrome_120.
        public string TlsProfile { get; set; } = "chrome_120";

        public string UserAgent { get; set; } =
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36";

        public string SecChUa { get; set; } =
            "\"Not_A Brand\";v=\"8\", \"Chromium\";v=\"120\", \"Google Chrome\";v=\"120\"";

        // Every price in the deliverable has to be in this currency.
        public string Currency { get; set; } = "USD";

        // Bright Data residential proxy as "host:port:username:password".
        public string? ResidentialProxy { get; set; }

        // Exit country appended to the Bright Data username as "-country-xx".
        public string? ProxyCountry { get; set; } = "us";

        // Pins one exit IP for a whole scrape with a "-session-xxxx" flag.
        public bool StickySession { get; set; } = true;

        public int TimeoutSeconds { get; set; } = 45;

        // DataDome's tolerance drops as request volume climbs.
        public int Attempts { get; set; } = 4;

        public int RetryDelayMs { get; set; } = 3000;

        // Pause between date windows to keep the request rate closer to a real user's.
        public int DelayBetweenWindowsMs { get; set; } = 1500;

        // Safety valve so a runaway totalPage can't loop forever.
        public int MaxPages { get; set; } = 10;
    }
}
