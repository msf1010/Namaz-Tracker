using Namaz.Core.Domain;
using Namaz.Core.Time;

namespace Namaz.Core.Calculation;

/// <summary>
/// Astronomical prayer time calculation. Solar position is computed from Meeus' low-precision
/// solar formulas, iterated at the estimated event time to keep error well below one minute.
/// Times are produced in the location's timezone, so daylight saving and historical offsets are
/// handled by the platform tz database rather than by hardcoded offsets.
/// </summary>
public static class PrayerCalculator
{
    private const double SunAltitudeAtHorizon = -0.833; // refraction + solar radius
    private const double MinutesPerDegree = 4.0;

    public static DailyPrayerTimes Calculate(
        DateOnly date,
        GeoLocation location,
        CalculationOptions? options = null)
    {
        options ??= CalculationOptions.Default;
        ValidateCoordinates(location.Latitude, location.Longitude);

        var latitude = location.Latitude;
        var longitude = location.Longitude;
        var zone = location.ResolveTimeZone();
        var method = options.Method;

        var sunriseUtc = EventTimeAtAltitude(date, latitude, longitude, SunAltitudeAtHorizon, afterNoon: false);
        var sunsetUtc = EventTimeAtAltitude(date, latitude, longitude, SunAltitudeAtHorizon, afterNoon: true);
        var transitUtc = SolarNoonUtc(date, longitude);

        var extreme = sunriseUtc is null || sunsetUtc is null;
        if (extreme)
        {
            // Polar day/night: no horizon crossing exists. Use a bounded estimate around solar
            // noon so the app remains usable, and flag it so the UI can explain the estimate.
            sunriseUtc = transitUtc - 6.0;
            sunsetUtc = transitUtc + 6.0;
        }

        var sunriseHours = sunriseUtc!.Value;
        var sunsetHours = sunsetUtc!.Value;

        var nextSunriseUtc = EventTimeAtAltitude(date.AddDays(1), latitude, longitude, SunAltitudeAtHorizon, afterNoon: false);
        var nightHours = nextSunriseUtc is not null
            ? nextSunriseUtc.Value + 24.0 - sunsetHours
            : 24.0 - (sunsetHours - sunriseHours);
        nightHours = Math.Clamp(nightHours, 1.0, 23.9);

        var shadowFactor = options.Madhab == AsrMadhab.Hanafi ? 2 : 1;

        var fajrUtc = EventTimeAtAltitude(date, latitude, longitude, -options.EffectiveFajrAngle, afterNoon: false);
        var asrUtc = EventTimeAtAsr(date, latitude, longitude, shadowFactor);
        var ishaUtc = options.UsesIshaInterval
            ? null
            : EventTimeAtAltitude(date, latitude, longitude, -options.EffectiveIshaAngle, afterNoon: true);

        var portions = NightPortions(options);
        var adjusted = extreme;

        // Standard high-latitude safety bounds: twilight cannot extend past the portion of the
        // night used by the selected rule.
        var safeFajr = sunriseHours - portions.Fajr * nightHours;
        var safeIsha = sunsetHours + portions.Isha * nightHours;

        if (fajrUtc is null || fajrUtc < safeFajr)
        {
            fajrUtc = safeFajr;
            adjusted = true;
        }

        if (!options.UsesIshaInterval && (ishaUtc is null || ishaUtc > safeIsha))
        {
            ishaUtc = safeIsha;
            adjusted = true;
        }

        var fajr = ToLocal(date, fajrUtc.Value, zone).AddMinutes(options.FajrAdjustmentMinutes);
        var sunrise = ToLocal(date, sunriseHours, zone).AddMinutes(options.SunriseAdjustmentMinutes + method.SunriseAdjustmentMinutes);
        var dhuhrAdjustment = date.DayOfWeek == DayOfWeek.Friday
            ? options.JumuahAdjustmentMinutes ?? options.DhuhrAdjustmentMinutes
            : options.DhuhrAdjustmentMinutes;
        var dhuhr = ToLocal(date, transitUtc, zone).AddMinutes(dhuhrAdjustment + method.DhuhrAdjustmentMinutes);
        var asr = ToLocal(date, asrUtc, zone).AddMinutes(options.AsrAdjustmentMinutes + method.AsrAdjustmentMinutes);
        var maghrib = ToLocal(date, sunsetHours, zone).AddMinutes(options.MaghribAdjustmentMinutes + method.MaghribAdjustmentMinutes);

        DateTimeOffset isha;
        if (options.UsesIshaInterval)
        {
            isha = maghrib.AddMinutes(options.EffectiveIshaIntervalMinutes);
        }
        else
        {
            isha = ToLocal(date, ishaUtc!.Value, zone)
                .AddMinutes(options.IshaAdjustmentMinutes + method.IshaAdjustmentMinutes);
        }

        // Tahajjud begins when the last third of the night between the previous evening's
        // Maghrib and this morning's Fajr starts. The span is measured in absolute time because
        // the two ends can sit on opposite sides of a daylight-saving change.
        var previousSunsetUtc = EventTimeAtAltitude(
            date.AddDays(-1), latitude, longitude, SunAltitudeAtHorizon, afterNoon: true);
        var nightStart = previousSunsetUtc is not null
            ? ToLocal(date.AddDays(-1), previousSunsetUtc.Value, zone)
                .AddMinutes(options.MaghribAdjustmentMinutes + method.MaghribAdjustmentMinutes)
            : fajr.AddHours(-6.0);

        var nightSpan = fajr - nightStart;
        var lastThird = nightSpan > TimeSpan.FromHours(1) && nightSpan <= TimeSpan.FromHours(20)
            ? nightStart + TimeSpan.FromTicks(nightSpan.Ticks * 2 / 3)
            : fajr.AddHours(-2.0);

        DateTimeOffset Scheduled(TimeOnly? fixedTime, DateTimeOffset calculated)
        {
            if (fixedTime is not { } time) return RoundToMinute(calculated);

            var local = date.ToDateTime(time);
            // When the clock skips over the requested time, use the first valid minute.
            while (zone.IsInvalidTime(local)) local = local.AddMinutes(1);
            return new DateTimeOffset(local, zone.GetUtcOffset(local));
        }

        var fixedTimes = options.FixedTimes;
        return new DailyPrayerTimes
        {
            Date = date,
            Location = location,
            MethodId = method.Id,
            MethodName = method.Name,
            Madhab = options.Madhab,
            HighLatitudeRule = options.HighLatitudeRule,
            HighLatitudeAdjusted = adjusted,
            ExtremeLatitudeEstimated = extreme,
            Fajr = Scheduled(fixedTimes.For(Prayer.Fajr, date), fajr),
            Sunrise = RoundToMinute(sunrise),
            Dhuhr = Scheduled(fixedTimes.For(Prayer.Dhuhr, date), dhuhr),
            Asr = Scheduled(fixedTimes.For(Prayer.Asr, date), asr),
            Maghrib = Scheduled(fixedTimes.For(Prayer.Maghrib, date), maghrib),
            Isha = Scheduled(fixedTimes.For(Prayer.Isha, date), isha),
            CalculatedFajr = RoundToMinute(fajr),
            CalculatedMaghrib = RoundToMinute(maghrib),
            Tahajjud = RoundToMinute(lastThird.ToOffset(fajr.Offset))
        };
    }

    private static void ValidateCoordinates(double latitude, double longitude)
    {
        if (latitude is < -90 or > 90 || double.IsNaN(latitude))
        {
            throw new ArgumentOutOfRangeException(nameof(latitude), "Latitude must be between -90 and 90.");
        }

        if (longitude is < -180 or > 180 || double.IsNaN(longitude))
        {
            throw new ArgumentOutOfRangeException(nameof(longitude), "Longitude must be between -180 and 180.");
        }
    }

    private static (double Fajr, double Isha) NightPortions(CalculationOptions options)
        => options.HighLatitudeRule switch
        {
            HighLatitudeRule.SeventhOfTheNight => (1.0 / 7.0, 1.0 / 7.0),
            HighLatitudeRule.TwilightAngle => (
                Math.Clamp(options.EffectiveFajrAngle / 60.0, 1.0 / 7.0, 0.5),
                Math.Clamp((options.UsesIshaInterval ? options.EffectiveFajrAngle : options.EffectiveIshaAngle) / 60.0, 1.0 / 7.0, 0.5)),
            _ => (0.5, 0.5)
        };

    private static double? EventTimeAtAltitude(
        DateOnly date,
        double latitude,
        double longitude,
        double altitudeDegrees,
        bool afterNoon)
    {
        var time = afterNoon ? 15.0 : 9.0;
        for (var i = 0; i < 3; i++)
        {
            var (declination, equationOfTime) = SolarCoordinates(JulianDay(date) + time / 24.0);
            var noon = 12.0 - longitude / 15.0 - equationOfTime / 60.0;
            var hourAngle = HourAngle(altitudeDegrees, latitude, declination);
            if (hourAngle is null)
            {
                return null;
            }

            time = afterNoon ? noon + hourAngle.Value / 15.0 : noon - hourAngle.Value / 15.0;
        }

        return time;
    }

    private static double EventTimeAtAsr(DateOnly date, double latitude, double longitude, int shadowFactor)
    {
        var time = 15.0;
        for (var i = 0; i < 3; i++)
        {
            var (declination, equationOfTime) = SolarCoordinates(JulianDay(date) + time / 24.0);
            var noon = 12.0 - longitude / 15.0 - equationOfTime / 60.0;
            var denominator = shadowFactor + Math.Tan(ToRadians(Math.Abs(latitude - declination)));
            if (denominator <= 0.0001)
            {
                denominator = 0.0001;
            }

            var altitude = ToDegrees(Math.Atan(1.0 / denominator));
            var hourAngle = HourAngle(altitude, latitude, declination);
            if (hourAngle is null)
            {
                // The sun never reaches the Asr shadow length on this date (polar night).
                // Keep a deterministic time after Dhuhr so ordering holds.
                return noon + 1.0;
            }

            time = noon + hourAngle.Value / 15.0;
        }

        return time;
    }

    private static double? HourAngle(double altitudeDegrees, double latitudeDegrees, double declinationDegrees)
    {
        var numerator = Math.Sin(ToRadians(altitudeDegrees))
                        - Math.Sin(ToRadians(latitudeDegrees)) * Math.Sin(ToRadians(declinationDegrees));
        var denominator = Math.Cos(ToRadians(latitudeDegrees)) * Math.Cos(ToRadians(declinationDegrees));
        if (Math.Abs(denominator) < 1e-12)
        {
            return null;
        }

        var cosH = numerator / denominator;
        if (cosH is < -1 or > 1 || double.IsNaN(cosH))
        {
            return null;
        }

        return ToDegrees(Math.Acos(cosH));
    }

    private static double SolarNoonUtc(DateOnly date, double longitude)
    {
        var (_, equationOfTime) = SolarCoordinates(JulianDay(date));
        return 12.0 - longitude / 15.0 - equationOfTime / 60.0;
    }

    private static (double Declination, double EquationOfTimeMinutes) SolarCoordinates(double julianDay)
    {
        var t = (julianDay - 2451545.0) / 36525.0;

        var l0 = NormalizeDegrees(280.4664567 + 36000.76983 * t + 0.0003032 * t * t);
        var meanAnomaly = ToRadians(NormalizeDegrees(357.52911 + 35999.05029 * t - 0.0001537 * t * t));
        var eccentricity = 0.016708634 - 0.000042037 * t - 0.0000001267 * t * t;

        var center = (1.914602 - 0.004817 * t - 0.000014 * t * t) * Math.Sin(meanAnomaly)
                     + (0.019993 - 0.000101 * t) * Math.Sin(2 * meanAnomaly)
                     + 0.000289 * Math.Sin(3 * meanAnomaly);

        var trueLongitude = l0 + center;
        var omega = 125.04 - 1934.136 * t;
        var apparentLongitude = trueLongitude - 0.00569 - 0.00478 * Math.Sin(ToRadians(omega));

        var meanObliquity = 23.0 + 26.0 / 60.0 + 21.448 / 3600.0
                            - (46.815 * t + 0.00059 * t * t - 0.001813 * t * t * t) / 3600.0;
        var obliquity = meanObliquity + 0.00256 * Math.Cos(ToRadians(omega));

        var declination = ToDegrees(
            Math.Asin(Math.Sin(ToRadians(obliquity)) * Math.Sin(ToRadians(apparentLongitude))));

        var y = Math.Pow(Math.Tan(ToRadians(obliquity) / 2.0), 2);
        var equation = y * Math.Sin(2 * ToRadians(l0))
                       - 2 * eccentricity * Math.Sin(meanAnomaly)
                       + 4 * eccentricity * y * Math.Sin(meanAnomaly) * Math.Cos(2 * ToRadians(l0))
                       - 0.5 * y * y * Math.Sin(4 * ToRadians(l0))
                       - 1.25 * eccentricity * eccentricity * Math.Sin(2 * meanAnomaly);

        var equationOfTimeMinutes = ToDegrees(equation) * MinutesPerDegree;

        return (declination, equationOfTimeMinutes);
    }

    private static double JulianDay(DateOnly date)
    {
        var year = date.Year;
        var month = date.Month;
        var day = date.Day;

        if (month <= 2)
        {
            year -= 1;
            month += 12;
        }

        var a = Math.Floor(year / 100.0);
        var b = 2 - a + Math.Floor(a / 4.0);

        return Math.Floor(365.25 * (year + 4716))
               + Math.Floor(30.6001 * (month + 1))
               + day + b - 1524.5;
    }

    private static DateTimeOffset ToLocal(DateOnly localDate, double utcHours, TimeZoneInfo zone)
    {
        var baseUtc = new DateTime(localDate.Year, localDate.Month, localDate.Day, 0, 0, 0, DateTimeKind.Utc);
        var utc = baseUtc.AddHours(utcHours);
        var offset = zone.GetUtcOffset(utc);
        return new DateTimeOffset(utc).ToOffset(offset);
    }

    private static DateTimeOffset RoundToMinute(DateTimeOffset value)
    {
        var remainder = value.Ticks % TimeSpan.TicksPerMinute;
        var roundedTicks = remainder >= TimeSpan.TicksPerMinute / 2
            ? value.Ticks + (TimeSpan.TicksPerMinute - remainder)
            : value.Ticks - remainder;
        return new DateTimeOffset(roundedTicks, value.Offset);
    }

    private static double NormalizeDegrees(double angle)
    {
        angle %= 360.0;
        return angle < 0 ? angle + 360.0 : angle;
    }

    private static double ToRadians(double degrees) => degrees * Math.PI / 180.0;

    private static double ToDegrees(double radians) => radians * 180.0 / Math.PI;
}
