using Namaz.Core.Calculation;
using Namaz.Core.Domain;
var loc = new GeoLocation { City="London", Latitude=51.5074, Longitude=-0.1278, TimeZoneId="Europe/London" };
foreach (var rule in new[]{HighLatitudeRule.MiddleOfTheNight, HighLatitudeRule.SeventhOfTheNight, HighLatitudeRule.TwilightAngle})
{
    var t = PrayerCalculator.Calculate(new DateOnly(2026,7,15), loc, new CalculationOptions { MethodId="MWL", HighLatitudeRule=rule });
    Console.WriteLine($"{rule}: Fajr {t.Fajr:yyyy-MM-dd HH:mm} Sunrise {t.Sunrise:HH:mm} Dhuhr {t.Dhuhr:HH:mm} Asr {t.Asr:HH:mm} Maghrib {t.Maghrib:HH:mm} Isha {t.Isha:yyyy-MM-dd HH:mm} adj={t.HighLatitudeAdjusted}");
}
var t16 = PrayerCalculator.Calculate(new DateOnly(2026,7,16), loc, new CalculationOptions { MethodId="MWL" });
Console.WriteLine($"Jul16: Sunrise {t16.Sunrise:HH:mm} Sunset {t16.Maghrib:HH:mm}");
