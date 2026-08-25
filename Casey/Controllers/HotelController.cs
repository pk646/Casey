using System.Text;
using Casey.Models;
using Casey.Scrapers;
using Casey.Serialization;
using Microsoft.AspNetCore.Mvc;

namespace Casey.Controllers
{
    [ApiController]
    [Route("[controller]")]
    public class HotelController : ControllerBase
    {
        private readonly HotelScraper _scraper;
        private readonly CsvFileSink _csvFile;

        public HotelController(HotelScraper scraper, CsvFileSink csvFile)
        {
            _scraper = scraper;
            _csvFile = csvFile;
        }

        // One stay window: a row per room per rate plan, sold-out rooms included.
        [HttpGet(Name = "ScrapeHotelRoomRates")]
        [ProducesResponseType(typeof(IReadOnlyList<HotelRoomRateRow>), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> Get(
            [FromQuery] HotelScrapeRequest request,
            [FromQuery(Name = "format")] OutputFormat format = OutputFormat.Json,
            CancellationToken cancellationToken = default)
        {
            var rows = await _scraper.ScrapeAsync(request, cancellationToken);
            await AppendToDeliverableAsync(rows, cancellationToken);

            if (format == OutputFormat.Csv)
            {
                var csv = CsvSerializer.Serialize(rows);
                var fileName = $"hotel_rates_{request.ArrivalDate:yyyy-MM-dd}_{request.DepartureDate:yyyy-MM-dd}.csv";
                return File(Encoding.UTF8.GetBytes(csv), "text/csv", fileName);
            }

            return Ok(rows);
        }

        // Builds the whole deliverable across consecutive stay windows.
        [HttpGet("dataset", Name = "ScrapeHotelDataset")]
        [ProducesResponseType(typeof(IReadOnlyList<HotelRoomRateRow>), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> GetDataset(
            [FromQuery] HotelDatasetRequest request,
            [FromQuery(Name = "format")] OutputFormat format = OutputFormat.Json,
            CancellationToken cancellationToken = default)
        {
            var rows = await _scraper.ScrapeDatasetAsync(request, cancellationToken);
            await AppendToDeliverableAsync(rows, cancellationToken);

            if (format == OutputFormat.Csv)
            {
                var csv = CsvSerializer.Serialize(rows);
                var fileName = $"hotel_rates_dataset_{request.StartDate:yyyy-MM-dd}_{rows.Count}rows.csv";
                return File(Encoding.UTF8.GetBytes(csv), "text/csv", fileName);
            }

            return Ok(rows);
        }

        // Adds the run's rows to the accumulating deliverable and reports where they went.
        private async Task AppendToDeliverableAsync(
            IReadOnlyList<HotelRoomRateRow> rows,
            CancellationToken cancellationToken)
        {
            var appended = await _csvFile.AppendHotelRowsAsync(rows, cancellationToken);
            if (appended is null)
            {
                return;
            }

            Response.Headers["X-Csv-Output-Path"] = appended.Path;
            Response.Headers["X-Csv-Rows-Appended"] =
                $"{appended.AppendedRows} after {appended.ExistingRows}";
        }
    }
}
