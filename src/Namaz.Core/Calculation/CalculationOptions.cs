using Namaz.Core.Domain;

namespace Namaz.Core.Calculation;

/// <summary>Pure calculation inputs, independent of persisted settings.</summary>
public sealed record CalculationOptions
{
    public string MethodId { get; init; } = CalculationMethodCatalog.DefaultId;
    public AsrMadhab Madhab { get; init; } = AsrMadhab.Shafii;
    public HighLatitudeRule HighLatitudeRule { get; init; } = HighLatitudeRule.MiddleOfTheNight;

    public double? CustomFajrAngle { get; init; }
    public double? CustomIshaAngle { get; init; }
    public int? CustomIshaIntervalMinutes { get; init; }

    public int FajrAdjustmentMinutes { get; init; }
    public int SunriseAdjustmentMinutes { get; init; }
    public int DhuhrAdjustmentMinutes { get; init; }
    public int? JumuahAdjustmentMinutes { get; init; }
    public int AsrAdjustmentMinutes { get; init; }
    public int MaghribAdjustmentMinutes { get; init; }
    public int IshaAdjustmentMinutes { get; init; }
    public FixedPrayerTimes FixedTimes { get; init; } = new();

    public static CalculationOptions Default { get; } = new();

    public CalculationMethodDefinition Method => CalculationMethodCatalog.Get(MethodId);

    public double EffectiveFajrAngle => CustomFajrAngle ?? Method.FajrAngle;

    public double EffectiveIshaAngle => CustomIshaAngle ?? Method.IshaAngle;

    public int EffectiveIshaIntervalMinutes => CustomIshaIntervalMinutes ?? Method.IshaIntervalMinutes;

    public bool UsesIshaInterval => EffectiveIshaIntervalMinutes > 0 && CustomIshaAngle is null;
}
