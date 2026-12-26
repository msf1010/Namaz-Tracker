using System.Globalization;
using System.Text;
using System.Text.Json;
using Namaz.Core.Domain;

namespace Namaz.Data;

public sealed record ImportSummary(int Inserted, int Updated, int Skipped, IReadOnlyList<string> Problems)
{
    public int Total => Inserted + Updated;
}

/// <summary>
/// Imports history produced by this application's CSV/JSON export. Existing occurrences keep
/// their original scheduled times and location snapshot; only user-recorded state is merged.
/// </summary>
public sealed class ImportService
{
    private readonly OccurrenceRepository _occurrences;

    public ImportService(OccurrenceRepository occurrences) => _occurrences = occurrences;

    public ImportSummary Import(string path)
    {
        var extension = Path.GetExtension(path);
        return extension.Equals(".json", StringComparison.OrdinalIgnoreCase)
            ? ImportJson(path)
            : ImportCsv(path);
    }

    public ImportSummary ImportJson(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        if (!document.RootElement.TryGetProperty("records", out var records) || records.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("This JSON file does not contain a Namaz history export.");
        }

        var problems = new List<string>();
        var rows = new List<ImportRow>();
        var index = 0;
        foreach (var record in records.EnumerateArray())
        {
            index++;
            var row = ReadJsonRow(record);
            if (row is null)
            {
                problems.Add($"Record {index} is missing a valid date or prayer name.");
                continue;
            }

            rows.Add(row);
        }

        return Merge(rows, problems);
    }

    public ImportSummary ImportCsv(string path)
    {
        var lines = ParseCsv(File.ReadAllLines(path));
        var problems = new List<string>();
        if (lines.Count == 0)
        {
            return new ImportSummary(0, 0, 0, new[] { "The file is empty." });
        }

        var header = lines[0];
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < header.Count; i++)
        {
            map[header[i].Trim()] = i;
        }

        if (!map.ContainsKey("date") || !map.ContainsKey("prayer"))
        {
            throw new InvalidDataException("This CSV is not a Namaz history export (date and prayer columns are required).");
        }

        string? Get(IReadOnlyList<string> cells, string column)
            => map.TryGetValue(column, out var i) && i < cells.Count ? cells[i] : null;

        var rows = new List<ImportRow>();
        for (var line = 1; line < lines.Count; line++)
        {
            var cells = lines[line];
            if (cells.All(string.IsNullOrWhiteSpace))
            {
                continue;
            }

            var dateText = Get(cells, "date");
            if (!DateOnly.TryParseExact(dateText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                || !TryParsePrayer(Get(cells, "prayer"), out var prayer))
            {
                problems.Add($"Row {line + 1} is missing a valid date or prayer name.");
                continue;
            }

            rows.Add(new ImportRow
            {
                Date = date,
                Prayer = prayer,
                Status = ParseStatus(Get(cells, "status")),
                ScheduledLocal = Get(cells, "scheduled_local"),
                ScheduledUtc = Get(cells, "scheduled_utc"),
                OffsetMinutes = int.TryParse(Get(cells, "utc_offset_minutes"), out var offset) ? offset : null,
                TimeZone = Get(cells, "timezone"),
                City = Get(cells, "city"),
                Region = Get(cells, "region"),
                Country = Get(cells, "country"),
                CountryCode = Get(cells, "country_code"),
                Latitude = ParseDouble(Get(cells, "latitude")) ?? 0,
                Longitude = ParseDouble(Get(cells, "longitude")) ?? 0,
                Method = Get(cells, "calculation_method"),
                Madhab = Enum.TryParse<AsrMadhab>(Get(cells, "asr_madhab"), true, out var madhab) ? madhab : AsrMadhab.Shafii,
                ConfirmedUtc = Get(cells, "confirmed_utc"),
                MadeUpUtc = Get(cells, "made_up_utc"),
                Notes = Get(cells, "notes")
            });
        }

        return Merge(rows, problems);
    }

    private ImportSummary Merge(List<ImportRow> rows, List<string> problems)
    {
        var inserted = 0;
        var updated = 0;
        var skipped = 0;
        var now = DateTimeOffset.UtcNow;

        foreach (var group in rows.GroupBy(r => (r.Date, r.Prayer)))
        {
            var row = group.Last();
            var existing = _occurrences.GetByPrayerDate(row.Date, row.Prayer);
            if (existing is null)
            {
                var occurrence = BuildOccurrence(row, now);
                if (occurrence is null)
                {
                    problems.Add($"{row.Date:yyyy-MM-dd} {row.Prayer.ToDisplayName()}: no scheduled time in the file, skipped.");
                    skipped++;
                    continue;
                }

                _occurrences.InsertMissing(new[] { occurrence });
                if (row.Status.IsResolved())
                {
                    _occurrences.UpdateStatus(
                        occurrence.Id,
                        row.Status,
                        ConfirmationSource.Import,
                        row.ConfirmedAt ?? now,
                        retroactive: true,
                        row.Notes,
                        updateNotes: !string.IsNullOrWhiteSpace(row.Notes), madeUpAt: row.MadeUpAt);
                }

                inserted++;
                continue;
            }

            if (!row.Status.IsResolved())
            {
                skipped++;
                continue;
            }

            _occurrences.UpdateStatus(
                existing.Id,
                row.Status,
                ConfirmationSource.Import,
                row.ConfirmedAt ?? now,
                retroactive: true,
                row.Notes,
                updateNotes: !string.IsNullOrWhiteSpace(row.Notes), madeUpAt: row.MadeUpAt);
            updated++;
        }

        return new ImportSummary(inserted, updated, skipped, problems);
    }

    private static PrayerOccurrence? BuildOccurrence(ImportRow row, DateTimeOffset now)
    {
        DateTimeOffset scheduled;
        string localText;
        var offsetMinutes = row.OffsetMinutes ?? 0;

        if (!string.IsNullOrWhiteSpace(row.ScheduledLocal)
            && DateTime.TryParseExact(row.ScheduledLocal, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var wall))
        {
            localText = wall.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            scheduled = new DateTimeOffset(wall, TimeSpan.FromMinutes(offsetMinutes));
        }
        else if (!string.IsNullOrWhiteSpace(row.ScheduledUtc)
                 && DateTimeOffset.TryParse(row.ScheduledUtc, CultureInfo.InvariantCulture,
                     DateTimeStyles.RoundtripKind, out var utc))
        {
            scheduled = utc.ToUniversalTime();
            var local = scheduled.ToOffset(TimeSpan.FromMinutes(offsetMinutes));
            localText = local.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        }
        else
        {
            return null;
        }

        return new PrayerOccurrence
        {
            LocalDate = row.Date,
            Prayer = row.Prayer,
            Scheduled = scheduled,
            ScheduledLocalText = localText,
            Location = new GeoLocation
            {
                City = string.IsNullOrWhiteSpace(row.City) ? "Imported location" : row.City,
                Region = row.Region ?? string.Empty,
                Country = row.Country ?? string.Empty,
                CountryCode = row.CountryCode ?? string.Empty,
                Latitude = row.Latitude,
                Longitude = row.Longitude,
                TimeZoneId = string.IsNullOrWhiteSpace(row.TimeZone) ? "UTC" : row.TimeZone,
                Source = LocationSource.Manual
            },
            CalculationMethodId = string.IsNullOrWhiteSpace(row.Method) ? "MWL" : row.Method,
            Madhab = row.Madhab,
            Status = row.Status,
            ConfirmedAt = row.ConfirmedAt,
            ConfirmationSource = row.Status.IsResolved() ? ConfirmationSource.Import : ConfirmationSource.None,
            IsRetroactive = true,
            Notes = row.Notes,
            CreatedAt = now,
            UpdatedAt = now
        };
    }

    private static ImportRow? ReadJsonRow(JsonElement record)
    {
        if (record.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        string? Text(string name) =>
            record.TryGetProperty(name, out var value)
                ? value.ValueKind == JsonValueKind.String ? value.GetString() : value.ToString()
                : null;

        if (!DateOnly.TryParseExact(Text("date"), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var date)
            || !TryParsePrayer(Text("prayer"), out var prayer))
        {
            return null;
        }

        double? Number(string name) =>
            record.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
                ? value.GetDouble()
                : ParseDouble(Text(name));

        return new ImportRow
        {
            Date = date,
            Prayer = prayer,
            Status = ParseStatus(Text("status")),
            ScheduledLocal = Text("scheduledLocal"),
            ScheduledUtc = Text("scheduledUtc"),
            OffsetMinutes = Number("utcOffsetMinutes") is { } offset ? (int)offset : null,
            TimeZone = Text("timezone"),
            City = Text("city"),
            Region = Text("region"),
            Country = Text("country"),
            CountryCode = Text("countryCode"),
            Latitude = Number("latitude") ?? 0,
            Longitude = Number("longitude") ?? 0,
            Method = Text("calculationMethod"),
            Madhab = Enum.TryParse<AsrMadhab>(Text("asrMadhab"), true, out var madhab) ? madhab : AsrMadhab.Shafii,
            ConfirmedUtc = Text("confirmedUtc"),
            MadeUpUtc = Text("madeUpUtc"),
            Notes = Text("notes")
        };
    }

    private sealed class ImportRow
    {
        public DateOnly Date { get; init; }
        public Prayer Prayer { get; init; }
        public PrayerStatus Status { get; init; }
        public string? ScheduledLocal { get; init; }
        public string? ScheduledUtc { get; init; }
        public int? OffsetMinutes { get; init; }
        public string? TimeZone { get; init; }
        public string? City { get; init; }
        public string? Region { get; init; }
        public string? Country { get; init; }
        public string? CountryCode { get; init; }
        public double Latitude { get; init; }
        public double Longitude { get; init; }
        public string? Method { get; init; }
        public AsrMadhab Madhab { get; init; }
        public DateTimeOffset? ConfirmedAt => DateTimeOffset.TryParse(ConfirmedUtc, CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind, out var value) ? value.ToUniversalTime() : null;
        public string? ConfirmedUtc { get; init; }
        public string? MadeUpUtc { get; init; }
        public DateTimeOffset? MadeUpAt => DateTimeOffset.TryParse(MadeUpUtc, CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind, out var value) ? value.ToUniversalTime() : null;
        public string? Notes { get; init; }
    }

    private static PrayerStatus ParseStatus(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return PrayerStatus.Unknown;
        }

        // "Excused" (numeric 4) was retired; older exports still carry it. Treat it as Missed.
        if (int.TryParse(text, out var number))
        {
            if (number == 4)
            {
                return PrayerStatus.Missed;
            }

            if (Enum.IsDefined(typeof(PrayerStatus), number))
            {
                return (PrayerStatus)number;
            }
        }

        var name = text.Replace(" ", string.Empty);
        if (name.Equals("Excused", StringComparison.OrdinalIgnoreCase))
        {
            return PrayerStatus.Missed;
        }

        if (Enum.TryParse<PrayerStatus>(name, true, out var parsed))
        {
            return parsed;
        }

        return PrayerStatus.Unknown;
    }

    private static bool TryParsePrayer(string? text, out Prayer prayer)
    {
        prayer = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        if (int.TryParse(text, out var number) && Enum.IsDefined(typeof(Prayer), number))
        {
            prayer = (Prayer)number;
            return true;
        }

        if (Enum.TryParse(text, true, out prayer) && prayer.IsValid())
        {
            return true;
        }

        foreach (var candidate in PrayerExtensions.Tracked)
        {
            if (string.Equals(candidate.ToDisplayName(), text.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                prayer = candidate;
                return true;
            }
        }

        return false;
    }

    private static double? ParseDouble(string? text)
        => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;

    /// <summary>Minimal RFC 4180 reader: handles quoted fields, embedded commas, CRLF and escaped quotes.</summary>
    private static List<List<string>> ParseCsv(IEnumerable<string> lines)
    {
        var rows = new List<List<string>>();
        var current = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;

        foreach (var line in lines)
        {
            for (var i = 0; i < line.Length; i++)
            {
                var c = line[i];
                if (inQuotes)
                {
                    if (c == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"')
                        {
                            field.Append('"');
                            i++;
                        }
                        else
                        {
                            inQuotes = false;
                        }
                    }
                    else
                    {
                        field.Append(c);
                    }
                }
                else if (c == '"')
                {
                    inQuotes = true;
                }
                else if (c == ',')
                {
                    current.Add(field.ToString());
                    field.Clear();
                }
                else if (c != '\r')
                {
                    field.Append(c);
                }
            }

            current.Add(field.ToString());
            field.Clear();
            rows.Add(current);
            current = new List<string>();
        }

        return rows;
    }
}
