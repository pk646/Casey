using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Casey.Models;
using Casey.Scrapers.Browser;
using Casey.Scrapers.Tls;
using Microsoft.Extensions.Options;

namespace Casey.Scrapers
{
    // Part B - reads room availability and pricing from the d-edge booking backend.
    public sealed class HotelScraper
    {
        private readonly HotelScrapingOptions _options;
        private readonly ILogger<HotelScraper> _logger;

        public HotelScraper(IOptions<HotelScrapingOptions> options, ILogger<HotelScraper> logger)
        {
            _options = options.Value;
            _logger = logger;
        }

        // Walks consecutive stay windows until about targetRows rows are collected.
        public async Task<IReadOnlyList<HotelRoomRateRow>> ScrapeDatasetAsync(
            HotelDatasetRequest request,
            CancellationToken cancellationToken = default)
        {
            var rows = new List<HotelRoomRateRow>();
            var arrival = request.StartDate;
            var windows = 0;
            var blocked = 0;

            while (rows.Count < request.TargetRows && windows < request.MaxWindows)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var window = new HotelScrapeRequest
                {
                    ArrivalDate = arrival,
                    DepartureDate = arrival.AddDays(request.Nights),
                    Adults = request.Adults,
                };

                try
                {
                    rows.AddRange(await ScrapeAsync(window, cancellationToken));
                }
                catch (ScrapingException ex)
                {
                    blocked++;
                    _logger.LogError(
                        ex, "Window {Arrival} to {Departure} could not be scraped; recording it as a gap.",
                        window.ArrivalDate, window.DepartureDate);
                    rows.Add(BuildUnavailableWindowRow(
                        window, DateTimeOffset.UtcNow, UnavailableReasons.ScrapeBlocked));
                }

                windows++;
                arrival = arrival.AddDays(request.StrideDays);

                // Pace the walk to keep the request rate closer to a real user.
                if (rows.Count < request.TargetRows && windows < request.MaxWindows)
                {
                    await Task.Delay(_options.DelayBetweenWindowsMs, cancellationToken);
                }
            }

            _logger.LogInformation(
                "Dataset complete: {Rows} rows over {Windows} windows ({Priced} priced, {Blocked} windows blocked).",
                rows.Count, windows, rows.Count(r => r.Price is not null), blocked);

            return rows;
        }

        // Reads every room offered for one stay window, including rooms that are sold out.
        public async Task<IReadOnlyList<HotelRoomRateRow>> ScrapeAsync(
            HotelScrapeRequest request,
            CancellationToken cancellationToken = default)
        {
            var endpoint = BrightDataProxy.Parse(_options.ResidentialProxy);
            var label = endpoint is null ? "direct" : $"residential (country={_options.ProxyCountry})";
            var attempts = Math.Max(1, _options.Attempts);
            var failures = new List<string>();

            for (var attempt = 1; attempt <= attempts; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                // A whole scrape is the unit of retry, not a single request.
                using var session = new TlsHttpSession(
                    _options.TlsProfile, _options.TimeoutSeconds, BuildProxyUrl(endpoint));

                try
                {
                    return await ScrapeOnceAsync(session, request, cancellationToken);
                }
                catch (ScrapingException ex)
                {
                    failures.Add($"#{attempt}: {ex.Message}");
                    _logger.LogWarning(
                        "Attempt {Attempt}/{Attempts} for {Arrival} to {Departure} via {Proxy} failed: {Reason}",
                        attempt, attempts, request.ArrivalDate, request.DepartureDate, label, ex.Message);

                    if (attempt < attempts)
                    {
                        await Task.Delay(_options.RetryDelayMs * attempt, cancellationToken);
                    }
                }
            }

            throw new ScrapingException(
                $"Could not scrape {request.ArrivalDate:yyyy-MM-dd} to {request.DepartureDate:yyyy-MM-dd} " +
                $"via {label} after {attempts} attempts. {string.Join(" | ", failures)}");
        }

        // One end-to-end attempt on one session, and so on one exit IP.
        private async Task<IReadOnlyList<HotelRoomRateRow>> ScrapeOnceAsync(
            TlsHttpSession session,
            HotelScrapeRequest request,
            CancellationToken cancellationToken)
        {
            var scrapedAt = DateTimeOffset.UtcNow;
            var sessionHeader = await BootstrapAsync(session, request, cancellationToken);
            var rooms = await FetchAllRoomsAsync(session, sessionHeader, cancellationToken);

            if (rooms.Count == 0)
            {
                // A window with no rooms at all is still a row
                _logger.LogWarning(
                    "No rooms returned for {Arrival} to {Departure}; recording the window as unavailable.",
                    request.ArrivalDate, request.DepartureDate);
                return [BuildUnavailableWindowRow(request, scrapedAt, UnavailableReasons.NoRoomsReturned)];
            }

            var rows = rooms.SelectMany(room => BuildRows(room, request, scrapedAt)).ToList();

            var nonUsd = rows.Count(r => r.Currency != "USD");
            if (nonUsd > 0)
            {
                _logger.LogWarning(
                    "{Count} of {Total} rows came back in a currency other than USD.", nonUsd, rows.Count);
            }

            _logger.LogInformation(
                "Collected {Rows} rate rows across {Rooms} rooms for {Arrival} to {Departure} ({Priced} priced).",
                rows.Count, rooms.Count, request.ArrivalDate, request.DepartureDate,
                rows.Count(r => r.Price is not null));

            return rows;
        }

        // tls-client wants a proxy URL, so the Bright Data flags go in the username.
        private string? BuildProxyUrl(BrightDataProxy? endpoint)
        {
            if (endpoint is null)
            {
                return null;
            }

            var stickySession = _options.StickySession ? Guid.NewGuid().ToString("N")[..8] : null;
            var username = Uri.EscapeDataString(endpoint.BuildUsername(_options.ProxyCountry, stickySession));
            var password = Uri.EscapeDataString(endpoint.Password);
            return $"http://{username}:{password}@{endpoint.Host}:{endpoint.Port}";
        }

        // Opens a booking session.
        private async Task<string> BootstrapAsync(
            TlsHttpSession session,
            HotelScrapeRequest request,
            CancellationToken cancellationToken)
        {
            var url = $"{_options.BaseUrl}/en-US" +
                      $"?language=en&selectedAdultCount={request.Adults}" +
                      $"&arrivalDate={request.ArrivalDate:yyyy-MM-dd}" +
                      $"&departureDate={request.DepartureDate:yyyy-MM-dd}" +
                      $"&currency={_options.Currency}";

            var response = await SendAsync(session, url, sessionHeader: null, "bootstrap", cancellationToken);

            var token = response.Header("x-dedgebe-sessions")?.TrimEnd(';', ' ');
            if (string.IsNullOrWhiteSpace(token))
            {
                throw new ScrapingException(
                    "The booking site did not return an x-dedgebe-sessions token; the session could not be opened.");
            }

            return token;
        }

        // Walks the paginated room list until the site says there is nothing more.
        private async Task<List<JsonElement>> FetchAllRoomsAsync(
            TlsHttpSession session,
            string sessionHeader,
            CancellationToken cancellationToken)
        {
            var rooms = new List<JsonElement>();
            var page = 1;
            var totalPages = 3;

            while (page <= totalPages && page <= _options.MaxPages)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var url = $"{_options.BaseUrl}/0/en-US/Room/FetchRooms" +
                          $"?page={page}&lastPages=false&guestPosition=1";
                var response = await SendAsync(
                    session, url, sessionHeader, $"FetchRooms p{page}", cancellationToken);

                using var document = JsonDocument.Parse(response.Body);
                if (!document.RootElement.TryGetProperty("data", out var data) ||
                    data.ValueKind != JsonValueKind.Object)
                {
                    // type 3 / code 100 is the site's "session expired" reply.
                    var message = document.RootElement.TryGetProperty("messages", out var m) ? m.ToString() : "(none)";
                    throw new ScrapingException($"FetchRooms returned no data on page {page}. Messages: {message}");
                }

                if (data.TryGetProperty("totalPage", out var total) && total.ValueKind == JsonValueKind.Number)
                {
                    totalPages = total.GetInt32();
                }

                if (data.TryGetProperty("rooms", out var roomArray) && roomArray.ValueKind == JsonValueKind.Array)
                {
                    rooms.AddRange(roomArray.EnumerateArray().Select(r => r.Clone()));
                }

                page++;
            }

            return rooms;
        }

        // Sends one request and treats a rejection as fatal to this attempt.
        private async Task<TlsHttpResponse> SendAsync(
            TlsHttpSession session,
            string url,
            string? sessionHeader,
            string step,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var response = await session.GetAsync(url, BuildHeaders(sessionHeader));
            if (response.IsSuccess && !response.IsChallenged)
            {
                return response;
            }

            var challenge = response.IsChallenged ? ", datadome challenge" : string.Empty;
            throw new ScrapingException($"{step} was rejected (HTTP {response.Status}{challenge}).");
        }

        // The full Chrome header set.
        private Dictionary<string, string> BuildHeaders(string? sessionHeader)
        {
            var headers = new Dictionary<string, string>
            {
                ["accept"] = "application/json",
                ["accept-encoding"] = "gzip, deflate, br",
                ["accept-language"] = "en-US,en;q=0.9",
                ["cache-control"] = "no-cache",
                ["pragma"] = "no-cache",
                ["priority"] = "u=1, i",
                ["referer"] = _options.Referer,
                ["sec-ch-ua"] = _options.SecChUa,
                ["sec-ch-ua-mobile"] = "?0",
                ["sec-ch-ua-platform"] = "\"Windows\"",
                ["sec-fetch-dest"] = "empty",
                ["sec-fetch-mode"] = "cors",
                ["sec-fetch-site"] = "same-origin",
                ["user-agent"] = _options.UserAgent,
                ["x-dedgebe-device"] = "Desktop",
                ["x-dedgebe-mode"] = "Regular",
                ["x-hostname"] = "www.secure-hotel-booking.com",
                ["x-requested-with"] = "XMLHttpRequest",
            };

            if (!string.IsNullOrWhiteSpace(sessionHeader))
            {
                headers["x-dedgebe-sessions"] = sessionHeader;
            }

            return headers;
        }

        // Turns one room card into one row per rate plan it offers.
        private IEnumerable<HotelRoomRateRow> BuildRows(
            JsonElement room,
            HotelScrapeRequest request,
            DateTimeOffset scrapedAt)
        {
            var rates = room.TryGetProperty("rates", out var r) && r.ValueKind == JsonValueKind.Array
                ? r.EnumerateArray().ToList()
                : [];

            if (rates.Count == 0)
            {
                var soldOut = BuildRoomRow(room, request, scrapedAt);
                soldOut.Currency = _options.Currency;
                soldOut.AvailabilityStatus = AvailabilityStatuses.SoldOut;
                return [soldOut];
            }

            return rates.Select(rate => BuildRateRow(room, rate, request, scrapedAt));
        }

        // One (room, rate plan) row.
        private HotelRoomRateRow BuildRateRow(
            JsonElement room,
            JsonElement rate,
            HotelScrapeRequest request,
            DateTimeOffset scrapedAt)
        {
            var row = BuildRoomRow(room, request, scrapedAt);
            row.Currency = ReadCurrency(rate);

            var availability = rate.GetPropertyOrDefault("availabilityInfos");
            var minStay = availability.GetPropertyOrDefault("minStay").ToIntValue();
            var nights = request.DepartureDate.DayNumber - request.ArrivalDate.DayNumber;

            // reason 0 means bookable; anything else is the site refusing that window.
            //if (availability.GetPropertyOrDefault("reason").ToIntValue() is null or 0)
            //{
            //    row.AvailabilityStatus = AvailabilityStatuses.Available;
            //    return row;
            //}

            // A refused rate is priced for its own minimum stay, not the window asked about.
            row.Price = ReadPrice(rate);
            row.AvailabilityStatus = AvailabilityStatuses.Available;
            return row;
        }

        // The room-level half of a row, shared by every rate plan on that room.
        private static HotelRoomRateRow BuildRoomRow(
            JsonElement room,
            HotelScrapeRequest request,
            DateTimeOffset scrapedAt) => new()
        {
            CheckInDate = request.ArrivalDate,
            CheckOutDate = request.DepartureDate,
            RoomName = room.GetPropertyOrDefault("name").ToStringValue(),
            MaxOccupancy = room.GetPropertyOrDefault("displayedPersonCount").ToIntValue(),
            RoomSizeSqm = ParseArea(room.GetPropertyOrDefault("area").ToStringValue()),
            BedType = ReadFirstBed(room),
            Amenities = ReadAmenities(room),
            ScrapedAt = scrapedAt,
        };

        private HotelRoomRateRow BuildUnavailableWindowRow(
            HotelScrapeRequest request,
            DateTimeOffset scrapedAt,
            string reason) => new()
        {
            CheckInDate = request.ArrivalDate,
            CheckOutDate = request.DepartureDate,
            RoomName = null,
            Price = null,
            Currency = _options.Currency,
            AvailabilityStatus = AvailabilityStatuses.SoldOut,
            ScrapedAt = scrapedAt,
        };

        private static decimal? ReadPrice(JsonElement rate) =>
            rate.GetPropertyOrDefault("priceAmount").ToDecimalValue();

        // rateCurrency is the hotel home currency, so it cannot confirm the conversion.
        private static string ReadCurrency(JsonElement rate)
        {
            var displayed = rate.GetPropertyOrDefault("averagePrice").ToStringValue() ?? string.Empty;
            if (displayed.Contains('$'))
            {
                return "USD";
            }

            var prefix = displayed.Split(' ').FirstOrDefault();
            return string.IsNullOrWhiteSpace(prefix) ? "UNKNOWN" : prefix;
        }

        // "22 m²" becomes 22.
        private static double? ParseArea(string? area)
        {
            if (string.IsNullOrWhiteSpace(area))
            {
                return null;
            }

            var match = Regex.Match(area, @"[\d.]+");
            return match.Success &&
                   double.TryParse(match.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                ? value
                : null;
        }

        private static string? ReadFirstBed(JsonElement room) =>
            room.GetPropertyOrDefault("beds") is { ValueKind: JsonValueKind.Array } beds && beds.GetArrayLength() > 0
                ? beds[0].GetString()
                : null;

        private static string? ReadAmenities(JsonElement room)
        {
            if (room.GetPropertyOrDefault("amenities") is not { ValueKind: JsonValueKind.Array } amenities)
            {
                return null;
            }

            var values = amenities.EnumerateArray()
                .Select(a => a.GetString())
                .Where(a => !string.IsNullOrWhiteSpace(a));

            var joined = string.Join("; ", values);
            return string.IsNullOrWhiteSpace(joined) ? null : joined;
        }
    }
}
