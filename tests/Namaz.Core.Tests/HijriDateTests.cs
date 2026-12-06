using Namaz.Core.Calculation;
using Xunit;

namespace Namaz.Core.Tests;

public sealed class HijriDateTests
{
    [Fact]
    public void DateAdvancesAtLocalMaghribAndStaysTheSameAtMidnight()
    {
        var today = new DateOnly(2026, 12, 3);
        var maghrib = new DateTimeOffset(2026, 12, 3, 17, 42, 0, TimeSpan.FromHours(5));
        var midnight = maghrib.AddHours(6).AddMinutes(18);
        var nextMaghrib = maghrib.AddDays(1);

        Assert.Equal(today, HijriDate.ReferenceDate(today, maghrib.AddSeconds(-1), maghrib));
        var afterMaghrib = HijriDate.ReferenceDate(today, maghrib.ToUniversalTime(), maghrib);
        Assert.Equal(today.AddDays(1), afterMaghrib);
        Assert.Equal(afterMaghrib, HijriDate.ReferenceDate(today.AddDays(1), midnight, nextMaghrib));
        Assert.Equal(today, HijriDate.ReferenceDate(today, maghrib, null));
    }

    [Fact]
    public void IncludesHijriMonthAndYear()
    {
        Assert.Equal("1 Ramadan 1445 AH", HijriDate.Format(new DateOnly(2024, 3, 11)));
    }

    [Fact]
    public void DateAdjustmentChangesFirstCivilDayOfRamadan()
    {
        var day = new DateOnly(2024, 3, 10);
        Assert.False(HijriDate.IsRamadan(day, 0));
        Assert.True(HijriDate.IsRamadan(day, 1));
        Assert.Equal("1 Ramadan 1445 AH", HijriDate.Format(HijriDate.Adjust(day, 1)));
    }
}
