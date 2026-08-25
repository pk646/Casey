# Casey's & Hotel Scrapers

An ASP.NET Web API with two scrapers: **Part A** reads store and fuel-price data from
caseys.com, and **Part B** reads room availability and pricing from the d-edge hotel booking
backend. Each part is exposed as a GET endpoint that returns JSON, can return CSV, and also
appends its rows to a CSV file on disk.

## Running it

Requires the .NET 10 SDK and Windows x64 (Part B loads a native `tls-client-64.dll`).

```bash
dotnet build Casey/Casey.csproj
pwsh Casey/bin/Debug/net10.0/playwright.ps1 install chromium   # Part A drives a real browser
dotnet run --project Casey/Casey.csproj
```

The API listens on `http://localhost:5100`. Both scrapers need a **US residential proxy** set in
`Casey/appsettings.json` (`Scraping.ResidentialProxy` and `HotelScraping.ResidentialProxy`) —
neither site is reachable from a datacenter IP.

```
http://localhost:5100/Casey?city=Hinckley&state=IL&zip=60520
http://localhost:5100/Hotel?arrivalDate=2026-09-04&departureDate=2026-09-05
```

Add `&format=csv` to either one to download the rows instead of JSON. `GET /Hotel/dataset?startDate=2026-09-03`
walks consecutive stay windows until roughly 100 rows are collected. Every run also appends to the
CSV files configured under `CsvOutput` in appsettings (`CASEYS_TEMPLATE.csv` and
`HOTEL_TEMPLATE.csv`, with separate Windows and macOS paths); the file path used comes back in the
`X-Csv-Output-Path` response header. Close those files in Excel before a run, or the append is
skipped and logged.

## Assumptions

- **Part A** returns one row per (store, fuel type). A search returns every store near the
  coordinate, including neighbouring towns, so results are filtered to the requested city and
  state. A location that matches no store still produces one row with blank store fields rather
  than being dropped.
- **Part B** returns one row per room per rate plan, so a date range yields roughly 33 rows across
  11 rooms rather than 11. `price` is the **total for the stay**, not per night.
- Prices are requested in USD by passing `currency` on the bootstrap GET. The site's
  `rateCurrency` field always reports the hotel's home currency (MYR), so the applied currency is
  confirmed from the displayed price string instead.
- `availability_status` uses one value, `sold_out`, for anything not available, and `price` is left
  blank on those rows rather than zero.
- Casey's timestamps follow the CASEYS_TEMPLATE format; hotel timestamps are ISO-8601 UTC.
- Defaults: 2 adults for the hotel, 1-night windows two days apart for the dataset endpoint.

## Not reachable

- **Casey's fuel prices are not available from any JSON endpoint.** The store search
  (`POST /api/graphql`, `GetStoresByFilters`) returns store records only, so fuel prices are read
  from each store page's markup. Stores that publish no fuel board are recorded with blank fuel
  fields.
- **That store search has no pagination and caps at about 15 stores per coordinate.** Covering
  more than that needs additional coordinates, not another page.
- **Headless Chromium is refused outright by Cloudflare**, so Part A needs a headed browser. The
  address autocomplete is a third-party (Radar) call and is the least reliable step — an exit IP
  can render the locator page correctly and still return no suggestions.
- **The hotel site's currency and date-picker POST endpoints are blocked by DataDome.** The same
  values are accepted as query parameters on the bootstrap GET, which is the workaround used here.
- **Rate limits were not tested on either site.** No `429` or quota header was seen, but request
  volume stayed low. Both sites push back on IP reputation rather than request rate: Cloudflare
  serves an unusable page, DataDome answers `403` with a captcha link.
- Part B currently records every rate plan the site lists together with its price. Rate plans with
  a 2-night minimum stay are reported as available on a 1-night search, and the row carries no
  column naming which rate plan it is.
