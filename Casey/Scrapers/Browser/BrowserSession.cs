using Microsoft.Playwright;

namespace Casey.Scrapers.Browser
{
    // An open browser, context and page that survive for one scrape run.
    public sealed class BrowserSession : IAsyncDisposable
    {
        private readonly IBrowser _browser;
        private readonly IBrowserContext _context;

        internal BrowserSession(IBrowser browser, IBrowserContext context, IPage page, string proxyLabel)
        {
            _browser = browser;
            _context = context;
            Page = page;
            ProxyLabel = proxyLabel;
        }

        public IPage Page { get; }

        // How the session reached the site, for logging and technical notes.
        public string ProxyLabel { get; }

        public async ValueTask DisposeAsync()
        {
            try
            {
                await _context.CloseAsync();
            }
            catch (PlaywrightException)
            {
                // Already gone — nothing to salvage during teardown.
            }

            try
            {
                await _browser.DisposeAsync();
            }
            catch (PlaywrightException)
            {
            }
        }
    }
}
