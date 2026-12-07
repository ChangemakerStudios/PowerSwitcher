using PowerSwitcher.Settings;
using Xunit;

namespace PowerSwitcher.Tests
{
    public class DurationsTests
    {
        [Theory]
        [InlineData(0u, "0 seconds")]
        [InlineData(1u, "1 second")]
        [InlineData(45u, "45 seconds")]
        [InlineData(60u, "1 minute")]
        [InlineData(900u, "15 minutes")]
        [InlineData(3600u, "1 hour")]
        [InlineData(5400u, "1 hour 30 minutes")]
        [InlineData(18000u, "5 hours")]
        [InlineData(3661u, "1 hour 1 minute 1 second")]
        [InlineData(2147483647u, "about 68 years")]
        [InlineData(4294967295u, "about 136 years")]
        public void FormatsTimesAsPeopleSayThem(uint seconds, string expected)
        {
            Assert.Equal(expected, Durations.Format(seconds));
        }

        [Theory]
        [InlineData(0u, DurationUnit.Seconds)]
        [InlineData(45u, DurationUnit.Seconds)]
        [InlineData(90u, DurationUnit.Seconds)]
        [InlineData(900u, DurationUnit.Minutes)]
        [InlineData(5400u, DurationUnit.Minutes)]
        [InlineData(3600u, DurationUnit.Hours)]
        [InlineData(18000u, DurationUnit.Hours)]
        [InlineData(2147483647u, DurationUnit.Hours)] // about 68 years: whole hours are close enough
        public void PicksTheLargestWholeUnit(uint seconds, DurationUnit expected)
        {
            Assert.Equal(expected, Durations.BestUnit(seconds));
        }

        [Theory]
        [InlineData("5", DurationUnit.Hours, 18000u)]
        [InlineData("15", DurationUnit.Minutes, 900u)]
        [InlineData("1.5", DurationUnit.Hours, 5400u)]
        [InlineData("1,5", DurationUnit.Hours, 5400u)]
        [InlineData("30", DurationUnit.Seconds, 30u)]
        [InlineData("0", DurationUnit.Minutes, 0u)]
        [InlineData("5h", DurationUnit.Seconds, 18000u)]
        [InlineData("5 hours", DurationUnit.Seconds, 18000u)]
        [InlineData("90 min", DurationUnit.Hours, 5400u)]
        [InlineData("90m", DurationUnit.Hours, 5400u)]
        [InlineData("1h 30m", DurationUnit.Seconds, 5400u)]
        [InlineData("1h30m", DurationUnit.Seconds, 5400u)]
        [InlineData("2 hours and 15 minutes", DurationUnit.Seconds, 8100u)]
        [InlineData("1 hour, 1 minute, 1 second", DurationUnit.Seconds, 3661u)]
        [InlineData("45s", DurationUnit.Hours, 45u)]
        [InlineData("  10 MIN ", DurationUnit.Seconds, 600u)]
        public void ReadsTypedTimes(string text, DurationUnit unit, uint expected)
        {
            Assert.True(Durations.TryParse(text, unit, out var seconds));
            Assert.Equal(expected, seconds);
        }

        [Theory]
        [InlineData("")]
        [InlineData("soon")]
        [InlineData("5 days")]
        [InlineData("5h later")]
        [InlineData("-5")]
        [InlineData("0.5")]  // half a second
        [InlineData("99999999999")]
        public void RefusesWhatIsntATime(string text)
        {
            Assert.False(Durations.TryParse(text, DurationUnit.Seconds, out _));
        }
    }
}
