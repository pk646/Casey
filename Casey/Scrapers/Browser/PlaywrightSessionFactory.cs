using Microsoft.Extensions.Options;
using Microsoft.Playwright;

namespace Casey.Scrapers.Browser
{
    public interface IPlaywrightSessionFactory
    {
        // Opens url through the residential proxy, retrying on a fresh exit IP until the page is usable.
        Task<BrowserSession> OpenAsync(
            string url,
            Func<IPage, Task<bool>> isReadyAsync,
            CancellationToken cancellationToken = default);
    }

    public sealed class PlaywrightSessionFactory : IPlaywrightSessionFactory, IAsyncDisposable
    {
        private readonly ScrapingOptions _options;
        private readonly ILogger<PlaywrightSessionFactory> _logger;
        private readonly SemaphoreSlim _initLock = new(1, 1);
        private IPlaywright? _playwright;

        public PlaywrightSessionFactory(IOptions<ScrapingOptions> options, ILogger<PlaywrightSessionFactory> logger)
        {
            _options = options.Value;
            _logger = logger;
        }

        public async Task<BrowserSession> OpenAsync(
            string url,
            Func<IPage, Task<bool>> isReadyAsync,
            CancellationToken cancellationToken = default)
        {
            var playwright = await GetPlaywrightAsync(cancellationToken);
            var endpoint = BrightDataProxy.Parse(_options.ResidentialProxy);
            var label = endpoint is null ? "direct" : $"residential (country={_options.ProxyCountry})";
            var attempts = Math.Max(1, _options.Attempts);
            var failures = new List<string>();

            for (var attempt = 1; attempt <= attempts; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                // A fresh session per attempt means a fresh exit IP, which is the whole point of retrying
                var proxy = BuildProxy(endpoint);

                IBrowser? browser = null;
                var succeeded = false;
                try
                {
                    browser = await playwright.Chromium.LaunchAsync(BuildLaunchOptions(proxy));
                    var context = await browser.NewContextAsync(BuildContextOptions());
                    var page = await context.NewPageAsync();
                    page.SetDefaultTimeout(_options.NavigationTimeoutMs);

                    var response = await page.GotoAsync(url, new PageGotoOptions
                    {
                        WaitUntil = WaitUntilState.DOMContentLoaded,
                        Timeout = _options.NavigationTimeoutMs
                    });

                    if (await isReadyAsync(page))
                    {
                        _logger.LogInformation(
                            "Opened {Url} via {Proxy} on attempt {Attempt}.", url, label, attempt);
                        succeeded = true;
                        return new BrowserSession(browser, context, page, label);
                    }

                    var title = await SafeTitleAsync(page);
                    failures.Add($"#{attempt}: HTTP {response?.Status.ToString() ?? "?"}, unusable page (title '{title}')");
                    _logger.LogWarning(
                        "Attempt {Attempt}/{Attempts} reached {Url} via {Proxy} (HTTP {Status}) but the page was not usable; title was '{Title}'.",
                        attempt, attempts, url, label, response?.Status, title);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    failures.Add($"#{attempt}: {ex.GetType().Name}: {ex.Message}");
                    _logger.LogWarning(ex, "Attempt {Attempt}/{Attempts} failed to open {Url} via {Proxy}.",
                        attempt, attempts, url, label);
                }
                finally
                {
                    if (!succeeded && browser is not null)
                    {
                        await browser.DisposeAsync();
                    }
                }
            }

            throw new ScrapingException(
                $"Could not open {url} via {label} after {attempts} attempts. {string.Join(" | ", failures)}");
        }

        private Proxy? BuildProxy(BrightDataProxy? endpoint)
        {
            if (endpoint is null)
            {
                return null;
            }

            var session = _options.StickySession ? Guid.NewGuid().ToString("N")[..8] : null;
            return new Proxy
            {
                Server = endpoint.Server,
                Username = endpoint.BuildUsername(_options.ProxyCountry, session),
                Password = endpoint.Password
            };
        }

        private BrowserTypeLaunchOptions BuildLaunchOptions(Proxy? proxy)
        {
            var args = new List<string> { "--disable-blink-features=AutomationControlled" };
            if (!_options.Headless)
            {
                // The assignment calls for a full-screen browser.
                args.Add("--start-maximized");
            }

            return new BrowserTypeLaunchOptions
            {
                Headless = _options.Headless,
                Timeout = _options.NavigationTimeoutMs,
                Args = args,
                Proxy = proxy
            };
        }

        private BrowserNewContextOptions BuildContextOptions() => new()
        {
            IgnoreHTTPSErrors = true,
            Locale = "en-US",
            TimezoneId = "America/Chicago",
            ViewportSize = _options.Headless ? null : ViewportSize.NoViewport
        };

        private static async Task<string> SafeTitleAsync(IPage page)
        {
            try
            {
                return await page.TitleAsync();
            }
            catch (PlaywrightException)
            {
                return "(unavailable)";
            }
        }

        private async Task<IPlaywright> GetPlaywrightAsync(CancellationToken cancellationToken)
        {
            if (_playwright is not null)
            {
                return _playwright;
            }

            await _initLock.WaitAsync(cancellationToken);
            try
            {
                return _playwright ??= await Playwright.CreateAsync();
            }
            finally
            {
                _initLock.Release();
            }
        }

        public ValueTask DisposeAsync()
        {
            _playwright?.Dispose();
            _initLock.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
