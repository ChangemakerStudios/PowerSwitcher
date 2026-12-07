using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace PowerSwitcher.Settings
{
    /// <summary>A unit to show a time in, by how many seconds it holds.</summary>
    public enum DurationUnit : uint
    {
        Seconds = 1,
        Minutes = 60,
        Hours = 3600,
    }

    /// <summary>
    /// Times that Windows stores in seconds (sleep after, turn off display after, …), shown and typed in the unit
    /// that suits them: "1 hour 30 minutes" rather than 5400, and "5h" or "90 min" accepted as well as plain numbers.
    /// </summary>
    public static class Durations
    {
        /// <summary>Whether a setting is a time in seconds. Windows' units text is in English here; other languages show plain numbers.</summary>
        public static bool IsInSeconds(PowerSettingDefinition setting) =>
            setting.Kind == PowerSettingKind.Range && string.Equals(setting.Units?.Trim(), "Seconds", StringComparison.OrdinalIgnoreCase);

        // Windows uses huge timeouts, such as 2147483647 seconds (about 68 years), to mean "never" in practice.
        const uint Year = 365 * 24 * 3600;

        /// <summary>
        /// The largest unit the time is a whole number of: 3600 is 1 hour, 5400 is 90 minutes, 45 is 45 seconds.
        /// Past a year it's hours whatever, as the leftover seconds stop mattering.
        /// </summary>
        public static DurationUnit BestUnit(uint seconds)
        {
            if (seconds >= Year) { return DurationUnit.Hours; }
            if (seconds > 0 && seconds % (uint)DurationUnit.Hours == 0) { return DurationUnit.Hours; }
            if (seconds > 0 && seconds % (uint)DurationUnit.Minutes == 0) { return DurationUnit.Minutes; }
            return DurationUnit.Seconds;
        }

        public static string UnitName(DurationUnit unit, bool plural = true) => unit switch
        {
            DurationUnit.Hours => plural ? "hours" : "hour",
            DurationUnit.Minutes => plural ? "minutes" : "minute",
            _ => plural ? "seconds" : "second",
        };

        /// <summary>A time as people say it: "45 seconds", "15 minutes", "1 hour 30 minutes".</summary>
        public static string Format(uint seconds)
        {
            if (seconds == 0) { return "0 seconds"; }
            if (seconds >= Year) { return $"about {seconds / Year} {(seconds / Year == 1 ? "year" : "years")}"; }

            var parts = new List<string>();
            void add(uint amount, DurationUnit unit) { if (amount > 0) { parts.Add($"{amount} {UnitName(unit, amount != 1)}"); } }

            add(seconds / 3600, DurationUnit.Hours);
            add(seconds % 3600 / 60, DurationUnit.Minutes);
            add(seconds % 60, DurationUnit.Seconds);

            return string.Join(" ", parts);
        }

        static readonly Regex part = new Regex(
            @"(?<amount>\d+(?:[.,]\d+)?)\s*(?<unit>hours?|hrs?|h|minutes?|mins?|m|seconds?|secs?|s)(?![a-z])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>
        /// Reads a typed time: a plain number in <paramref name="unit"/> ("5", "1.5"), or amounts with their own units
        /// ("5h", "90 min", "1h 30m", "2 hours 15 minutes"). Fails on anything else, or on a fraction of a second.
        /// </summary>
        public static bool TryParse(string text, DurationUnit unit, out uint seconds)
        {
            seconds = 0;
            text = text?.Trim() ?? "";
            if (text.Length == 0) { return false; }

            if (tryNumber(text, out var plain)) { return toSeconds(plain * (uint)unit, out seconds); }

            // Every character has to belong to a recognised amount, apart from spaces and joining words.
            var matches = part.Matches(text);
            var leftover = part.Replace(text, "");
            if (matches.Count == 0 || Regex.Replace(leftover, @"[\s,]|\band\b", "", RegexOptions.IgnoreCase).Length > 0) { return false; }

            decimal total = 0;
            foreach (Match match in matches)
            {
                if (!tryNumber(match.Groups["amount"].Value, out var amount)) { return false; }

                var name = match.Groups["unit"].Value.ToLowerInvariant();
                var factor = name.StartsWith("h") ? DurationUnit.Hours : name.StartsWith("m") ? DurationUnit.Minutes : DurationUnit.Seconds;
                total += amount * (uint)factor;
            }

            return toSeconds(total, out seconds);
        }

        // Either decimal point, whatever the PC's number format.
        private static bool tryNumber(string text, out decimal value) =>
            decimal.TryParse(text.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);

        private static bool toSeconds(decimal total, out uint seconds)
        {
            seconds = 0;
            if (total < 0 || total > uint.MaxValue || total != decimal.Truncate(total)) { return false; }

            seconds = (uint)total;
            return true;
        }
    }
}
