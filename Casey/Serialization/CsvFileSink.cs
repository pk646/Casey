using System.Text;
using Microsoft.Extensions.Options;

namespace Casey.Serialization
{
    // Where the rows landed, and what the file looked like before they did.
    public sealed record CsvAppendResult(string Path, int ExistingRows, int AppendedRows, bool CreatedFile);

    // Appends deliverable rows to a CSV file on disk, continuing after whatever is already in it.
    public sealed class CsvFileSink
    {
        // Two scrapes can be in flight at once (Part A's four locations are often run together).
        private static readonly SemaphoreSlim Gate = new(1, 1);

        // No BOM: one written mid-file would corrupt the append.
        private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

        private readonly CsvOutputOptions _options;
        private readonly ILogger<CsvFileSink> _logger;

        public CsvFileSink(IOptions<CsvOutputOptions> options, ILogger<CsvFileSink> logger)
        {
            _options = options.Value;
            _logger = logger;
        }

        // The Casey's file path for this OS, or null when file output is off.
        public string? CaseyPath => PathOrNull(_options.CaseyPathWindows, _options.CaseyPathMacOs);

        // The same, for the hotel deliverable.
        public string? HotelPath => PathOrNull(_options.HotelPathWindows, _options.HotelPathMacOs);

        // Appends rows to the Casey's deliverable.
        public Task<CsvAppendResult?> AppendCaseyRowsAsync<T>(
            IReadOnlyCollection<T> rows,
            CancellationToken cancellationToken = default) =>
            AppendToAsync(rows, _options.CaseyPathWindows, _options.CaseyPathMacOs, cancellationToken);

        // Appends rows to the hotel deliverable.
        public Task<CsvAppendResult?> AppendHotelRowsAsync<T>(
            IReadOnlyCollection<T> rows,
            CancellationToken cancellationToken = default) =>
            AppendToAsync(rows, _options.HotelPathWindows, _options.HotelPathMacOs, cancellationToken);

        private Task<CsvAppendResult?> AppendToAsync<T>(
            IReadOnlyCollection<T> rows,
            string windowsPath,
            string macOsPath,
            CancellationToken cancellationToken)
        {
            if (!_options.Enabled)
            {
                _logger.LogDebug("CSV file output is disabled; nothing written.");
                return Task.FromResult<CsvAppendResult?>(null);
            }

            return rows.Count == 0
                ? Task.FromResult<CsvAppendResult?>(null)
                : AppendAsync(rows, ExpandPath(Pick(windowsPath, macOsPath)), cancellationToken);
        }

        private string? PathOrNull(string windowsPath, string macOsPath) =>
            _options.Enabled ? ExpandPath(Pick(windowsPath, macOsPath)) : null;

        private static string Pick(string windowsPath, string macOsPath) =>
            OperatingSystem.IsWindows() ? windowsPath : macOsPath;

        private async Task<CsvAppendResult?> AppendAsync<T>(
            IReadOnlyCollection<T> rows,
            string path,
            CancellationToken cancellationToken)
        {
            var header = CsvSerializer.Header<T>();
            var body = CsvSerializer.SerializeRows(rows);

            await Gate.WaitAsync(cancellationToken);
            try
            {
                var directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                var existing = File.Exists(path)
                    ? await File.ReadAllTextAsync(path, cancellationToken)
                    : null;

                // Whitespace-only counts as empty, so the file still gets a header.
                if (string.IsNullOrWhiteSpace(existing))
                {
                    await File.WriteAllTextAsync(
                        path, header + Environment.NewLine + body, Utf8, cancellationToken);

                    _logger.LogInformation(
                        "Created {Path} with a header and {Count} rows.", path, rows.Count);
                    return new CsvAppendResult(path, 0, rows.Count, CreatedFile: true);
                }

                var existingRows = CountFilledRows(existing, header);
                WarnOnHeaderDrift(existing, header, path);

                // Start on a clean line.
                var trimmed = existing.TrimEnd('\r', '\n', ' ', '\t');
                if (trimmed.Length != existing.Length)
                {
                    await File.WriteAllTextAsync(
                        path, trimmed + Environment.NewLine + body, Utf8, cancellationToken);
                }
                else
                {
                    await File.AppendAllTextAsync(
                        path, Environment.NewLine + body, Utf8, cancellationToken);
                }

                _logger.LogInformation(
                    "Appended {Count} rows to {Path} after its existing {Existing} rows.",
                    rows.Count, path, existingRows);
                return new CsvAppendResult(path, existingRows, rows.Count, CreatedFile: false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A locked or unreachable file must not fail the scrape
                _logger.LogError(ex, "Could not write the CSV deliverable to {Path}.", path);
                return null;
            }
            finally
            {
                Gate.Release();
            }
        }

        // How many data rows the file already holds.
        private static int CountFilledRows(string existing, string header)
        {
            var lines = existing.Split('\n')
                .Select(line => line.TrimEnd('\r'))
                .Where(line => !string.IsNullOrWhiteSpace(line))
                .ToList();

            if (lines.Count > 0 && lines[0] == header)
            {
                lines.RemoveAt(0);
            }

            return lines.Count;
        }

        private void WarnOnHeaderDrift(string existing, string header, string path)
        {
            var firstLine = existing.Split('\n').FirstOrDefault()?.TrimEnd('\r');
            if (!string.IsNullOrWhiteSpace(firstLine) && firstLine != header)
            {
                _logger.LogWarning(
                    "{Path} starts with a different header than the current row model, so appended " +
                    "columns may not line up. File: '{FileHeader}'. Expected: '{ModelHeader}'.",
                    path, firstLine, header);
            }
        }

        // Expands "%USERPROFILE%"-style variables and a leading "~".
        private static string ExpandPath(string raw)
        {
            var expanded = Environment.ExpandEnvironmentVariables(raw);

            if (expanded.StartsWith('~'))
            {
                var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                expanded = Path.Join(home, expanded.TrimStart('~').TrimStart('/', '\\'));
            }

            return Path.GetFullPath(expanded);
        }
    }
}
