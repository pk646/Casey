using System.Text;
using Casey.Models;
using Casey.Scrapers;
using Casey.Serialization;
using Microsoft.AspNetCore.Mvc;

namespace Casey.Controllers
{
    [ApiController]
    [Route("[controller]")]
    public class CaseyController : ControllerBase
    {
        private readonly CaseyScraper _scraper;
        private readonly CsvFileSink _csvFile;

        public CaseyController(CaseyScraper scraper, CsvFileSink csvFile)
        {
            _scraper = scraper;
            _csvFile = csvFile;
        }

        [HttpGet(Name = "ScrapeCaseyStores")]
        [ProducesResponseType(typeof(IReadOnlyList<CaseyFuelPriceRow>), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> Get(
            [FromQuery] CaseyScrapeRequest request,
            [FromQuery(Name = "format")] OutputFormat format = OutputFormat.Json,
            CancellationToken cancellationToken = default)
        {
            var rows = await _scraper.ScrapeAsync(request, cancellationToken);

            var appended = await _csvFile.AppendCaseyRowsAsync(rows, cancellationToken);
            if (appended is not null)
            {
                Response.Headers["X-Csv-Output-Path"] = appended.Path;
                Response.Headers["X-Csv-Rows-Appended"] = $"{appended.AppendedRows} after {appended.ExistingRows}";
            }

            if (format == OutputFormat.Csv)
            {
                var csv = CsvSerializer.Serialize(rows);
                return File(Encoding.UTF8.GetBytes(csv), "text/csv", "CASEYS_TEMPLATE.csv");
            }

            return Ok(rows);
        }
    }
}
