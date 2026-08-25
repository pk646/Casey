using System.Globalization;
using System.Text.Json;
using Casey.Models;
using Casey.Scrapers.Browser;
using Microsoft.Extensions.Options;
using Microsoft.Playwright;

namespace Casey.Scrapers
{
    // Part A — scrapes store locations and fuel prices from caseys.com.
    public sealed class CaseyScraper
    {
        internal const string SiteRoot = "https://www.caseys.com";
        internal const string LocationsUrl = SiteRoot + "/locations";

        private const string SearchBoxSelector = "#locations-search";
        private const string SuggestionSelector = "#radar-autocomplete-results-list [role=option]";
        private const string FuelPricesSelector = "[data-testid='fuel-prices']";

        // The store search the site itself fires when a suggestion is chosen.
        private const string StoreSearchOperation = "GetStoresByFilters";

        private readonly IPlaywrightSessionFactory _sessionFactory;
        private readonly ScrapingOptions _options;
        private readonly ILogger<CaseyScraper> _logger;

        public CaseyScraper(
            IPlaywrightSessionFactory sessionFactory,
            IOptions<ScrapingOptions> options,
            ILogger<CaseyScraper> logger)
        {
            _sessionFactory = sessionFactory;
            _options = options.Value;
            _logger = logger;
        }

        // Returns one row per (store, fuel type) for the requested location.
        public async Task<IReadOnlyList<CaseyFuelPriceRow>> ScrapeAsync(
            CaseyScrapeRequest request,
            CancellationToken cancellationToken = default)
        {
            var attempts = Math.Max(1, _options.SearchAttempts);
            var failures = new List<string>();

            for (var attempt = 1; attempt <= attempts; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    return await ScrapeOnceAsync(request, cancellationToken);
                }
                // A bad exit IP usually shows up as a Playwright timeout after the page opened.
                catch (Exception ex) when (ex is ScrapingException or TimeoutException or PlaywrightException)
                {
                    failures.Add($"#{attempt}: {ex.Message.ReplaceLineEndings(" ")}");
                    _logger.LogWarning(
                        "Scrape attempt {Attempt}/{Attempts} for '{SearchTerm}' failed: {Reason}",
                        attempt, attempts, request.SearchTerm, ex.Message);

                    if (attempt < attempts)
                    {
                        _logger.LogInformation("Retrying '{SearchTerm}' on a fresh session.", request.SearchTerm);
                    }
                }
            }

            throw new ScrapingException(
                $"Could not scrape '{request.SearchTerm}' after {attempts} attempts. " +
                string.Join(" | ", failures));
        }

        // One end-to-end attempt on its own browser session and exit IP.
        private async Task<IReadOnlyList<CaseyFuelPriceRow>> ScrapeOnceAsync(
            CaseyScrapeRequest request,
            CancellationToken cancellationToken)
        {
            // One stamp for the whole run so every row from a search agrees, as the template shows.
            var scrapedAt = DateTime.Now;

            await using var session = await _sessionFactory.OpenAsync(LocationsUrl, IsLocatorReadyAsync, cancellationToken);
            var page = session.Page;
            _logger.LogInformation(
                "Scraping Casey's for '{SearchTerm}' via {Proxy}.", request.SearchTerm, session.ProxyLabel);

            var stores = await SearchStoresAsync(page, request, cancellationToken);
            _logger.LogInformation(
                "Store search returned {Count} stores across {Locations}.",
                stores.Count,
                string.Join(" | ", stores.Select(s => $"{s.City}, {s.State} {s.PostalCode}").Distinct()));

            var matches = FilterToRequestedLocation(stores, request);

            if (matches.Count == 0)
            {
                // A location that yields nothing is still recorded, never dropped.
                if (stores.Count == 0)
                {
                    _logger.LogWarning(
                        "The store search for '{SearchTerm}' came back empty, so there was nothing to match.",
                        request.SearchTerm);
                }
                else
                {
                    _logger.LogWarning(
                        "{Count} stores came back for '{SearchTerm}' but none of them were in {City}, {State}.",
                        stores.Count, request.SearchTerm, request.City, request.State);
                }

                return new[] { BuildNotFoundRow(request, scrapedAt) };
            }

            var rows = new List<CaseyFuelPriceRow>();
            foreach (var store in matches)
            {
                cancellationToken.ThrowIfCancellationRequested();
                rows.AddRange(await ScrapeStoreFuelAsync(page, store, scrapedAt, cancellationToken));
            }

            _logger.LogInformation(
                "Collected {RowCount} rows across {StoreCount} stores for '{SearchTerm}'.",
                rows.Count, matches.Count, request.SearchTerm);

            return rows;
        }

        // Ready only once the search box exists, which also rules out the error screen.
        private async Task<bool> IsLocatorReadyAsync(IPage page)
        {
            try
            {
                await page.WaitForSelectorAsync(SearchBoxSelector, new PageWaitForSelectorOptions
                {
                    State = WaitForSelectorState.Visible,
                    Timeout = _options.ReadinessTimeoutMs
                });
                return true;
            }
            catch (TimeoutException)
            {
                return false;
            }
            catch (PlaywrightException)
            {
                return false;
            }
        }

        // Types the location, picks the suggestion, returns the stores from the GraphQL reply.
        private async Task<IReadOnlyList<CaseyStore>> SearchStoresAsync(
            IPage page,
            CaseyScrapeRequest request,
            CancellationToken cancellationToken)
        {
            // Search by zip when we have one — it is the most selective thing the box accepts.
            var query = string.IsNullOrWhiteSpace(request.Zip) ? request.SearchTerm : request.Zip!;

            var box = page.Locator(SearchBoxSelector);
            await box.ClickAsync();
            await box.FillAsync(string.Empty);
            // Results appear as you type, so there is no search button to click.
            await box.PressSequentiallyAsync(query, new LocatorPressSequentiallyOptions { Delay = 150 });
            await Task.Delay(1000);
            try
            {
                await page.WaitForSelectorAsync(SuggestionSelector, new PageWaitForSelectorOptions
                {
                    State = WaitForSelectorState.Visible,
                    Timeout = 60_000
                });
            }
            catch (Exception ex) when (ex is TimeoutException or PlaywrightException)
            {
                // Name the failure.
                throw new ScrapingException(
                    $"The autocomplete offered no suggestion for '{query}' within 60s. That list is a " +
                    "third-party (Radar) call, so an exit IP it refuses fails here even when the " +
                    "locator page loaded fine.", ex);
            }

            var suggestions = page.Locator(SuggestionSelector);
            var index = await PickSuggestionIndexAsync(suggestions, request, cancellationToken);

            // Attach the listener before the click so the resulting search cannot be missed.
            var capture = CaptureStoreSearchAsync(page);
            await suggestions.Nth(index).ClickAsync();

            var payload = await WaitForStoreSearchAsync(page, capture, cancellationToken);
            return ParseStores(payload);
        }

        // Prefers the suggestion naming the requested city; falls back to the first one.
        private async Task<int> PickSuggestionIndexAsync(
            ILocator suggestions,
            CaseyScrapeRequest request,
            CancellationToken cancellationToken)
        {
            var count = await suggestions.CountAsync();
            if (count == 0)
            {
                throw new ScrapingException($"The search box returned no suggestions for '{request.SearchTerm}'.");
            }

            if (!string.IsNullOrWhiteSpace(request.City))
            {
                for (var i = 0; i < count; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var text = await suggestions.Nth(i).InnerTextAsync();
                    if (text.Contains(request.City!, StringComparison.OrdinalIgnoreCase))
                    {
                        _logger.LogInformation("Chose suggestion {Index}: {Text}", i, text.Replace('\n', ' '));
                        return i;
                    }
                }

                _logger.LogWarning(
                    "No suggestion mentioned '{City}'; falling back to the first of {Count}.", request.City, count);
            }

            return 0;
        }

        private TaskCompletionSource<string> CaptureStoreSearchAsync(IPage page)
        {
            var completion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

            page.Response += async (_, response) =>
            {
                if (completion.Task.IsCompleted ||
                    !response.Url.Contains("/api/graphql", StringComparison.OrdinalIgnoreCase) ||
                    response.Request.Method != "POST" ||
                    response.Request.PostData?.Contains(StoreSearchOperation, StringComparison.Ordinal) != true)
                {
                    return;
                }

                try
                {
                    var body = await response.TextAsync();
                    var stores = CountStores(body);
                    if (stores > 0)
                    {
                        completion.TrySetResult(body);
                        return;
                    }

                    _logger.LogDebug(
                        "Ignored a {Operation} response carrying {Count} stores; still waiting for the real one.",
                        StoreSearchOperation, stores);
                }
                catch (PlaywrightException)
                {
                    // Body already discarded by the browser; a later response can still satisfy us.
                }
            };

            return completion;
        }

        // How many stores a captured payload actually carries, or -1 if it is not a store search at all.
        private static int CountStores(string body)
        {
            try
            {
                using var document = JsonDocument.Parse(body);
                return document.RootElement.TryGetProperty("data", out var data) &&
                       data.TryGetProperty("storesByCoordinate", out var results) &&
                       results.ValueKind == JsonValueKind.Array
                    ? results.GetArrayLength()
                    : -1;
            }
            catch (JsonException)
            {
                return -1;
            }
        }

        // Awaits the store-search response.
        private async Task<string> WaitForStoreSearchAsync(
            IPage page,
            TaskCompletionSource<string> capture,
            CancellationToken cancellationToken)
        {
            if (await Task.WhenAny(capture.Task, Task.Delay(_options.ApiCaptureTimeoutMs, cancellationToken)) == capture.Task)
            {
                return await capture.Task;
            }

            _logger.LogWarning("No {Operation} response after selecting a suggestion; reloading once.", StoreSearchOperation);

            var retry = CaptureStoreSearchAsync(page);
            await page.ReloadAsync(new PageReloadOptions { WaitUntil = WaitUntilState.DOMContentLoaded });

            if (await Task.WhenAny(retry.Task, Task.Delay(_options.ApiCaptureTimeoutMs, cancellationToken)) == retry.Task)
            {
                return await retry.Task;
            }

            throw new ScrapingException(
                $"Timed out waiting for a {StoreSearchOperation} response carrying at least one store " +
                $"from {page.Url}.");
        }

        private static IReadOnlyList<CaseyStore> ParseStores(string payload)
        {
            using var document = JsonDocument.Parse(payload);

            if (!document.RootElement.TryGetProperty("data", out var data) ||
                !data.TryGetProperty("storesByCoordinate", out var results) ||
                results.ValueKind != JsonValueKind.Array)
            {
                throw new ScrapingException("The store search response did not contain a storesByCoordinate array.");
            }

            var stores = new List<CaseyStore>();
            foreach (var result in results.EnumerateArray())
            {
                if (!result.TryGetProperty("store", out var store))
                {
                    continue;
                }

                var address = store.GetPropertyOrDefault("address");
                var geo = store.GetPropertyOrDefault("geoPoint");

                stores.Add(new CaseyStore(
                    StoreId: store.GetPropertyOrDefault("storeNumber").ToStringValue(),
                    Line1: address.GetPropertyOrDefault("line1").ToStringValue(),
                    City: address.GetPropertyOrDefault("city").ToStringValue(),
                    State: address.GetPropertyOrDefault("stateAbbreviation").ToStringValue(),
                    PostalCode: address.GetPropertyOrDefault("postalCode").ToStringValue(),
                    Latitude: geo.GetPropertyOrDefault("latitude").ToDoubleValue(),
                    Longitude: geo.GetPropertyOrDefault("longitude").ToDoubleValue(),
                    Brand: store.GetPropertyOrDefault("brand").ToStringValue() ?? "Casey's",
                    LocationUrl: store.GetPropertyOrDefault("locationUrl").ToStringValue()));
            }

            return stores;
        }

        // A search spills into neighbouring towns, so keep only the requested city.
        private static IReadOnlyList<CaseyStore> FilterToRequestedLocation(
            IReadOnlyList<CaseyStore> stores,
            CaseyScrapeRequest request)
        {
            IEnumerable<CaseyStore> filtered = stores;

            if (!string.IsNullOrWhiteSpace(request.City))
            {
                filtered = filtered.Where(s => SameText(s.City, request.City));
            }

            if (!string.IsNullOrWhiteSpace(request.State))
            {
                filtered = filtered.Where(s => SameText(s.State, request.State));
            }

            var matches = filtered.ToList();

            // Zip only narrows further when it still leaves something.
            if (!string.IsNullOrWhiteSpace(request.Zip))
            {
                var zipPrefix = request.Zip!.Split('-')[0];
                var byZip = matches
                    .Where(s => (s.PostalCode ?? string.Empty).StartsWith(zipPrefix, StringComparison.Ordinal))
                    .ToList();

                if (byZip.Count > 0)
                {
                    return byZip;
                }
            }

            return matches;
        }

        // Case- and whitespace-insensitive match against the site's own spelling.
        private static bool SameText(string? left, string? right) =>
            string.Equals(left?.Trim(), right?.Trim(), StringComparison.OrdinalIgnoreCase);

        // Opens one store page and turns its fuel board into rows.
        private async Task<IReadOnlyList<CaseyFuelPriceRow>> ScrapeStoreFuelAsync(
            IPage page,
            CaseyStore store,
            DateTime scrapedAt,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(store.LocationUrl))
            {
                _logger.LogWarning("Store {StoreId} has no location URL; recording it without fuel prices.", store.StoreId);
                return new[] { BuildRow(store, fuelType: null, price: null, scrapedAt) };
            }

            var url = store.LocationUrl!.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                ? store.LocationUrl!
                : SiteRoot + store.LocationUrl;

            await page.GotoAsync(url, new PageGotoOptions
            {
                WaitUntil = WaitUntilState.DOMContentLoaded,
                Timeout = _options.NavigationTimeoutMs
            });

            try
            {
                await page.WaitForSelectorAsync(FuelPricesSelector, new PageWaitForSelectorOptions
                {
                    State = WaitForSelectorState.Attached,
                    Timeout = 30_000
                });
            }
            catch (TimeoutException)
            {
                // Not every Casey's sells fuel, and the brief wants that noted rather than dropped.
                _logger.LogWarning("Store {StoreId} ({Url}) published no fuel prices.", store.StoreId, url);
                return new[] { BuildRow(store, fuelType: null, price: null, scrapedAt) };
            }

            var readings = await ReadFuelPricesAsync(page);
            if (readings.Count == 0)
            {
                return new[] { BuildRow(store, fuelType: null, price: null, scrapedAt) };
            }

            cancellationToken.ThrowIfCancellationRequested();
            return readings.Select(r => BuildRow(store, r.FuelType, r.Price, scrapedAt)).ToList();
        }

        // Read the price from the data-testid attribute; the visible text is split across spans.
        private static async Task<IReadOnlyList<FuelReading>> ReadFuelPricesAsync(IPage page)
        {
            const string script = """
                () => Array.from(document.querySelectorAll("[data-testid^='fuel-description-']")).map(node => {
                    const priceNode = node.parentElement
                        ? node.parentElement.querySelector("[data-testid^='fuel-price-']")
                        : null;
                    return {
                        fuelType: node.getAttribute('data-testid').replace('fuel-description-', ''),
                        price: priceNode ? priceNode.getAttribute('data-testid').replace('fuel-price-', '') : null
                    };
                })
                """;

            var raw = await page.EvaluateAsync<JsonElement>(script);
            var readings = new List<FuelReading>();

            foreach (var entry in raw.EnumerateArray())
            {
                var fuelType = entry.GetPropertyOrDefault("fuelType").ToStringValue();
                if (string.IsNullOrWhiteSpace(fuelType))
                {
                    continue;
                }

                decimal? price = null;
                var rawPrice = entry.GetPropertyOrDefault("price").ToStringValue();
                if (decimal.TryParse(rawPrice, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed))
                {
                    price = parsed;
                }

                readings.Add(new FuelReading(fuelType!, price));
            }

            return readings;
        }

        private static CaseyFuelPriceRow BuildRow(CaseyStore store, string? fuelType, decimal? price, DateTime scrapedAt)
        {
            // The template writes address parts in upper case; match it so the deliverable lines up.
            var address = string.IsNullOrWhiteSpace(store.Line1)
                ? null
                : $"{store.Line1}, {store.City}, {store.State} {store.PostalCode}".ToUpperInvariant();

            return new CaseyFuelPriceRow
            {
                Address = address,
                City = store.City?.ToUpperInvariant(),
                State = store.State?.ToUpperInvariant(),
                Zip = store.PostalCode,
                Country = "USA",
                Lat = store.Latitude,
                Long = store.Longitude,
                StoreId = store.StoreId,
                FuelType = fuelType,
                FuelPrice = price,
                Brand = store.Brand,
                ScrappedTimeStamp = scrapedAt
            };
        }

        private static CaseyFuelPriceRow BuildNotFoundRow(CaseyScrapeRequest request, DateTime scrapedAt) => new()
        {
            Address = null,
            City = request.City?.ToUpperInvariant(),
            State = request.State?.ToUpperInvariant(),
            Zip = request.Zip,
            Country = "USA",
            StoreId = null,
            FuelType = null,
            FuelPrice = null,
            Brand = "Casey's",
            ScrappedTimeStamp = scrapedAt
        };

        private sealed record CaseyStore(
            string? StoreId,
            string? Line1,
            string? City,
            string? State,
            string? PostalCode,
            double? Latitude,
            double? Longitude,
            string Brand,
            string? LocationUrl);

        private sealed record FuelReading(string FuelType, decimal? Price);
    }
}
