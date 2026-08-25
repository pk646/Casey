namespace Casey.Scrapers.Browser
{
    // Bound from the "Scraping" section of appsettings.json.
    public sealed class ScrapingOptions
    {
        public const string SectionName = "Scraping";

        // Casey's Cloudflare edge blocks headless Chromium outright, so this defaults to false.
        public bool Headless { get; set; }

        // Bright Data residential proxy as "host:port:username:password".
        public string? ResidentialProxy { get; set; }

        // Exit country appended to the Bright Data username as "-country-xx".
        public string? ProxyCountry { get; set; } = "us";

        // When true a per-attempt "-session-xxxx" flag pins one exit IP for the whole scrape.
        public bool StickySession { get; set; } = true;

        // Residential failures are per-IP, so a retry on a fresh IP often works.
        public int Attempts { get; set; } = 3;

        // How many times the whole scrape may be run, each on a fresh session and so a fresh exit IP.
        public int SearchAttempts { get; set; } = 2;

        // How long a page gets to become usable before an attempt is written off.
        public int ReadinessTimeoutMs { get; set; } = 30_000;

        public int NavigationTimeoutMs { get; set; } = 120_000;

        // How long to wait for the store-search API response after picking a suggestion.
        public int ApiCaptureTimeoutMs { get; set; } = 45_000;
    }
}
