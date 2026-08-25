namespace Casey.Scrapers.Browser
{
    // Raised when a target site could not be reached or read on any proxy tier.
    public sealed class ScrapingException : Exception
    {
        public ScrapingException(string message) : base(message)
        {
        }

        public ScrapingException(string message, Exception innerException) : base(message, innerException)
        {
        }
    }
}
