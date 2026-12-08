using Petrroll.Helpers;
using PowerSwitcher.Wrappers;
using System;
using System.Collections.Generic;

namespace PowerSwitcher.KeepAwake
{
    public enum KeepAwakeChangeReason
    {
        Started,
        Updated,
        Extended,
        StoppedManually,
        Expired,
        CancelledOnBattery,
        ScreenOnChanged,
    }

    /// <summary>
    /// Manages temporary or indefinite "keep system awake" holds independently of Windows power plans.
    /// Uses wall-clock UTC deadlines so sleep/resume or clock jumps cannot stretch a timer past its target.
    /// </summary>
    public sealed class KeepAwakeController : ObservableObject, IDisposable
    {
        public event Action<KeepAwakeChangeReason> StateChanged;
        public static readonly IReadOnlyList<(string Label, string ShortLabel, TimeSpan Duration)> Presets = new[]
        {
            ("30 minutes", "30m", TimeSpan.FromMinutes(30)),
            ("1 hour", "1h", TimeSpan.FromHours(1)),
            ("2 hours", "2h", TimeSpan.FromHours(2)),
            ("4 hours", "4h", TimeSpan.FromHours(4)),
        };

        readonly IPowerRequestBackend backend;
        readonly Func<DateTime> utcNow;
        bool disposed;

        bool isActive;
        DateTime? expiresAtUtc;
        bool keepScreenOn;

        public KeepAwakeController(IPowerRequestBackend backend = null, Func<DateTime> utcNow = null, bool initialKeepScreenOn = false)
        {
            this.backend = backend ?? new Win32PowerRequestBackend();
            this.utcNow = utcNow ?? (() => DateTime.UtcNow);
            keepScreenOn = initialKeepScreenOn;
        }

        public bool IsActive => isActive;

        public bool IsIndefinite => isActive && expiresAtUtc == null;

        public bool IsTimed => isActive && expiresAtUtc != null;

        public DateTime? ExpiresAtUtc => expiresAtUtc;

        public bool KeepScreenOn => keepScreenOn;

        /// <summary>Time left on a timed hold, or null when inactive or indefinite.</summary>
        public TimeSpan? Remaining
        {
            get
            {
                if (!isActive || expiresAtUtc == null) { return null; }
                var diff = expiresAtUtc.Value - utcNow();
                return diff > TimeSpan.Zero ? diff : TimeSpan.Zero;
            }
        }

        /// <summary>Starts (or replaces) a timed keep-awake hold for <paramref name="duration"/>.</summary>
        public void StartFor(TimeSpan duration, bool? screenOn = null)
        {
            if (disposed || duration <= TimeSpan.Zero) { return; }
            var wasActive = isActive;
            if (screenOn.HasValue) { keepScreenOn = screenOn.Value; }

            isActive = true;
            expiresAtUtc = utcNow() + duration;
            applyBackend();
            raiseAllChanged();
            StateChanged?.Invoke(wasActive ? KeepAwakeChangeReason.Updated : KeepAwakeChangeReason.Started);
        }

        /// <summary>Starts (or replaces) a timed keep-awake hold until <paramref name="deadlineUtc"/>.</summary>
        public void StartUntilUtc(DateTime deadlineUtc, bool? screenOn = null)
        {
            var utc = deadlineUtc.Kind == DateTimeKind.Utc ? deadlineUtc : deadlineUtc.ToUniversalTime();
            var duration = utc - utcNow();
            if (duration <= TimeSpan.Zero) { return; }
            StartFor(duration, screenOn);
        }

        /// <summary>Starts (or replaces) an indefinite keep-awake hold until turned off.</summary>
        public void StartIndefinitely(bool? screenOn = null)
        {
            if (disposed) { return; }
            var wasActive = isActive;
            if (screenOn.HasValue) { keepScreenOn = screenOn.Value; }

            isActive = true;
            expiresAtUtc = null;
            applyBackend();
            raiseAllChanged();
            StateChanged?.Invoke(wasActive ? KeepAwakeChangeReason.Updated : KeepAwakeChangeReason.Started);
        }

        /// <summary>
        /// Extends an active timed hold by <paramref name="additional"/>. If inactive, starts a new hold for
        /// that duration; if indefinite, leaves it indefinite.
        /// </summary>
        public void Extend(TimeSpan additional)
        {
            if (disposed || additional <= TimeSpan.Zero) { return; }
            if (!isActive) { StartFor(additional); return; }
            if (expiresAtUtc == null) { return; }

            var now = utcNow();
            var baseTime = expiresAtUtc.Value > now ? expiresAtUtc.Value : now;
            expiresAtUtc = baseTime + additional;
            applyBackend();
            raiseAllChanged();
            StateChanged?.Invoke(KeepAwakeChangeReason.Extended);
        }

        /// <summary>Updates whether the display should also stay on, reapplying immediately if active.</summary>
        public void SetKeepScreenOn(bool screenOn)
        {
            if (disposed || keepScreenOn == screenOn) { return; }
            keepScreenOn = screenOn;
            if (isActive) { applyBackend(); }
            RaisePropertyChangedEvent(nameof(KeepScreenOn));
            StateChanged?.Invoke(KeepAwakeChangeReason.ScreenOnChanged);
        }

        /// <summary>Ends any active keep-awake hold and releases the Windows power request.</summary>
        public void Stop() => stop(KeepAwakeChangeReason.StoppedManually);

        private void stop(KeepAwakeChangeReason reason)
        {
            if (!isActive && expiresAtUtc == null) { return; }

            isActive = false;
            expiresAtUtc = null;
            backend.Apply(false, false, null);
            raiseAllChanged();
            StateChanged?.Invoke(reason);
        }

        /// <summary>Stops the hold if its deadline has passed. Returns true when an active hold just expired.</summary>
        public bool CheckExpiration()
        {
            if (!isActive || expiresAtUtc == null) { return false; }
            if (utcNow() < expiresAtUtc.Value) { return false; }

            stop(KeepAwakeChangeReason.Expired);
            return true;
        }

        /// <summary>
        /// Cancels an active hold when the PC transitions from plugged in to battery and <paramref name="cancelOnBattery"/> is enabled.
        /// Explicitly starting Keep Awake while already on battery is still allowed.
        /// </summary>
        public bool HandlePowerSourceTransition(PowerPlugStatus previousStatus, PowerPlugStatus newStatus, bool cancelOnBattery)
        {
            if (!isActive || !cancelOnBattery) { return false; }
            if (previousStatus == PowerPlugStatus.Online && newStatus == PowerPlugStatus.Offline)
            {
                stop(KeepAwakeChangeReason.CancelledOnBattery);
                return true;
            }
            return false;
        }

        /// <summary>
        /// Given a local current time and a target time of day, returns the next upcoming local DateTime
        /// (today if strictly in the future, otherwise tomorrow).
        /// </summary>
        public static DateTime ComputeNextLocalOccurrence(DateTime nowLocal, TimeSpan targetTimeOfDay)
        {
            var candidate = nowLocal.Date + targetTimeOfDay;
            if (candidate <= nowLocal) { candidate = candidate.AddDays(1); }
            return candidate;
        }

        /// <summary>Formats a remaining duration compactly for tray tooltips, menus and the flyout.</summary>
        public static string FormatDuration(TimeSpan duration)
        {
            if (duration <= TimeSpan.Zero) { return "0m"; }
            if (duration < TimeSpan.FromMinutes(1)) { return "< 1m"; }

            var totalMinutes = (int)Math.Ceiling(duration.TotalMinutes);
            var hours = totalMinutes / 60;
            var minutes = totalMinutes % 60;

            if (hours == 0) { return $"{minutes}m"; }
            if (minutes == 0) { return $"{hours}h"; }
            return $"{hours}h {minutes}m";
        }

        /// <summary>Short summary for active state, e.g. "42m left" or "indefinitely"; null when inactive.</summary>
        public string FormatStatus()
        {
            if (!isActive) { return null; }
            if (expiresAtUtc == null) { return "indefinitely"; }
            return $"{FormatDuration(Remaining ?? TimeSpan.Zero)} left";
        }

        /// <summary>
        /// Builds the tray notification title and message for a state change, or null when no notification
        /// should be shown (e.g. natural expiration, so we don't wake a dimmed screen).
        /// </summary>
        public (string Title, string Body)? FormatNotification(KeepAwakeChangeReason reason)
        {
            switch (reason)
            {
                case KeepAwakeChangeReason.Started:
                case KeepAwakeChangeReason.Updated:
                case KeepAwakeChangeReason.Extended:
                    if (!isActive) { return null; }
                    var title = reason == KeepAwakeChangeReason.Started ? "Keep awake is on" : "Keep awake updated";
                    var target = keepScreenOn ? "this PC and screen" : "this PC";
                    if (expiresAtUtc == null)
                    {
                        return (title, $"Keeping {target} awake until cancelled.");
                    }
                    var remaining = FormatDuration(Remaining ?? TimeSpan.Zero);
                    var localEnd = expiresAtUtc.Value.ToLocalTime();
                    return (title, $"Keeping {target} awake for {remaining} (until {localEnd:t}).");

                case KeepAwakeChangeReason.CancelledOnBattery:
                    return ("Keep awake cancelled", "Switched to battery, so Keep awake was cancelled.");

                default:
                    return null;
            }
        }

        public static string BuildReason(DateTime? expiresAtUtc, bool screenOn)
        {
            var suffix = screenOn ? " (screen on)" : "";
            if (expiresAtUtc == null) { return $"PowerPlanSwitcher: Keep awake indefinitely{suffix}"; }

            var local = expiresAtUtc.Value.ToLocalTime();
            return $"PowerPlanSwitcher: Keep awake until {local:t}{suffix}";
        }

        public void Dispose()
        {
            if (disposed) { return; }
            disposed = true;
            Stop();
            backend.Dispose();
        }

        private void applyBackend()
        {
            backend.Apply(isActive, isActive && keepScreenOn, BuildReason(expiresAtUtc, keepScreenOn));
        }

        private void raiseAllChanged()
        {
            RaisePropertyChangedEvent(nameof(IsActive));
            RaisePropertyChangedEvent(nameof(IsIndefinite));
            RaisePropertyChangedEvent(nameof(IsTimed));
            RaisePropertyChangedEvent(nameof(ExpiresAtUtc));
            RaisePropertyChangedEvent(nameof(KeepScreenOn));
            RaisePropertyChangedEvent(nameof(Remaining));
        }
    }
}
