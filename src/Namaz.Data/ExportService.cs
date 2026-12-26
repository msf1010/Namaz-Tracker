using System.Globalization;
using System.Text;
using System.Text.Json;
using Namaz.Core.Domain;

namespace Namaz.Data;

public sealed record ExportResult(string Path, int RecordCount, long SizeBytes);

public sealed class ExportService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public ExportResult ExportCsv(IEnumerable<PrayerOccurrence> occurrences, string path)
    {
        var rows = occurrences.OrderBy(o => o.LocalDate).ThenBy(o => o.Prayer).ToList();
        var builder = new StringBuilder();
        builder.AppendLine(
            "date,prayer,status,scheduled_local,scheduled_utc,utc_offset_minutes,timezone," +
            "city,region,country,country_code,latitude,longitude,location_source,accuracy_meters," +
            "calculation_method,asr_madhab,confirmed_utc,confirmation_source,retroactive,recovered,notes,made_up_utc");

        foreach (var o in rows)
        {
            builder.AppendJoin(',',
                Csv(o.LocalDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                Csv(o.Prayer.ToDisplayName()),
                Csv(o.Status.ToDisplayName()),
                Csv(o.ScheduledLocalText),
                Csv(o.Scheduled.UtcDateTime.ToString("O", CultureInfo.InvariantCulture)),
                Csv(((int)o.Scheduled.Offset.TotalMinutes).ToString(CultureInfo.InvariantCulture)),
                Csv(o.Location.TimeZoneId),
                Csv(o.Location.City),
                Csv(o.Location.Region),
                Csv(o.Location.Country),
                Csv(o.Location.CountryCode),
                Csv(o.Location.Latitude.ToString("0.#######", CultureInfo.InvariantCulture)),
                Csv(o.Location.Longitude.ToString("0.#######", CultureInfo.InvariantCulture)),
                Csv(o.Location.Source.ToString()),
                Csv(o.Location.AccuracyMeters?.ToString("0.#", CultureInfo.InvariantCulture) ?? string.Empty),
                Csv(o.CalculationMethodId),
                Csv(o.Madhab.ToString()),
                Csv(o.ConfirmedAt?.UtcDateTime.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty),
                Csv(o.ConfirmationSource.ToString()),
                Csv(o.IsRetroactive ? "true" : "false"),
                Csv(o.IsRecovered ? "true" : "false"),
                Csv(o.Notes ?? string.Empty),
                Csv(DbConvert.Iso(o.MadeUpAt) ?? string.Empty));
            builder.AppendLine();
        }

        File.WriteAllText(path, builder.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        return new ExportResult(path, rows.Count, new FileInfo(path).Length);
    }

    public ExportResult ExportJson(IEnumerable<PrayerOccurrence> occurrences, string path)
    {
        var rows = occurrences.OrderBy(o => o.LocalDate).ThenBy(o => o.Prayer).ToList();
        var payload = new
        {
            format = "namaz-prayer-history",
            version = 1,
            exportedAt = DateTimeOffset.UtcNow,
            recordCount = rows.Count,
            records = rows.Select(o => new
            {
                id = o.Id,
                date = o.LocalDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                prayer = o.Prayer.ToString(),
                prayerNumber = (int)o.Prayer,
                status = o.Status.ToString(),
                scheduledLocal = o.ScheduledLocalText,
                scheduledUtc = o.Scheduled.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
                utcOffsetMinutes = (int)o.Scheduled.Offset.TotalMinutes,
                timezone = o.Location.TimeZoneId,
                city = o.Location.City,
                region = o.Location.Region,
                country = o.Location.Country,
                countryCode = o.Location.CountryCode,
                latitude = o.Location.Latitude,
                longitude = o.Location.Longitude,
                locationSource = o.Location.Source.ToString(),
                accuracyMeters = o.Location.AccuracyMeters,
                calculationMethod = o.CalculationMethodId,
                asrMadhab = o.Madhab.ToString(),
                confirmedUtc = o.ConfirmedAt?.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
                madeUpUtc = DbConvert.Iso(o.MadeUpAt),
                confirmationSource = o.ConfirmationSource.ToString(),
                retroactive = o.IsRetroactive,
                recovered = o.IsRecovered,
                notes = o.Notes
            })
        };

        File.WriteAllText(path, JsonSerializer.Serialize(payload, JsonOptions), Encoding.UTF8);
        return new ExportResult(path, rows.Count, new FileInfo(path).Length);
    }

    private static string Csv(string value)
    {
        if (value.Length == 0)
        {
            return string.Empty;
        }

        return value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0
            ? "\"" + value.Replace("\"", "\"\"") + "\""
            : value;
    }
}
