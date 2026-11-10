using Namaz.Core.Domain;

namespace Namaz.Core.Calculation;

public sealed record CalculationMethodDefinition(
    string Id,
    string Name,
    string Description,
    double FajrAngle,
    double IshaAngle,
    int IshaIntervalMinutes = 0,
    int SunriseAdjustmentMinutes = 0,
    int DhuhrAdjustmentMinutes = 1,
    int AsrAdjustmentMinutes = 0,
    int MaghribAdjustmentMinutes = 0,
    int IshaAdjustmentMinutes = 0);

public static class CalculationMethodCatalog
{
    public const string DefaultId = "MWL";

    public static readonly IReadOnlyList<CalculationMethodDefinition> All = new List<CalculationMethodDefinition>
    {
        new("MWL", "Muslim World League", "18° / 17°. Widely used across Europe, Africa and the Far East.", 18, 17),
        new("ISNA", "Islamic Society of North America (ISNA)", "15° / 15°. Common in North America.", 15, 15),
        new("KARACHI", "University of Islamic Sciences, Karachi", "18° / 18°. Common in Pakistan and South Asia.", 18, 18),
        new("UMM_AL_QURA", "Umm al-Qura University, Makkah", "18.5° Fajr, Isha 90 minutes after Maghrib.", 18.5, 0, 90, DhuhrAdjustmentMinutes: 0),
        new("EGYPT", "Egyptian General Authority of Survey", "19.5° / 17.5°. Common in Egypt and parts of Africa.", 19.5, 17.5),
        new("DUBAI", "Dubai", "18.2° / 18.2°, with the Dubai method offsets.", 18.2, 18.2, 0, -3, 3, 3, 3),
        new("QATAR", "Qatar", "18° Fajr, Isha 90 minutes after Maghrib.", 18, 0, 90, DhuhrAdjustmentMinutes: 0),
        new("KUWAIT", "Kuwait", "18° / 17.5°.", 18, 17.5, DhuhrAdjustmentMinutes: 0),
        new("SINGAPORE", "Singapore (MUIS)", "20° / 18°. Common in Singapore and South-East Asia.", 20, 18),
        new("TURKEY", "Diyanet İşleri Başkanlığı (Turkey)", "18° / 17°.", 18, 17),
        new("CUSTOM", "Custom", "Base of 18° / 17°, with your own angle or interval overrides.", 18, 17)
    };

    public static CalculationMethodDefinition Get(string? id)
        => All.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase)) ?? All[0];

    public static bool IsKnown(string? id)
        => All.Any(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase));
}
