using PowerSwitcher.KeepAwake;
using PowerSwitcher.Wrappers;
using System;
using System.Collections.Generic;
using Xunit;

namespace PowerSwitcher.Tests
{
    public class KeepAwakeTests
    {
        private sealed class FakePowerRequestBackend : IPowerRequestBackend
        {
            public readonly List<(bool System, bool Display, string Reason)> Calls = new List<(bool, bool, string)>();
            public bool SystemAwake { get; private set; }
            public bool DisplayOn { get; private set; }
            public string LastReason { get; private set; }
            public bool Disposed { get; private set; }

            public void Apply(bool keepSystemAwake, bool keepDisplayOn, string reason)
            {
                SystemAwake = keepSystemAwake;
                DisplayOn = keepDisplayOn;
                LastReason = reason;
                Calls.Add((keepSystemAwake, keepDisplayOn, reason));
            }

            public void Dispose() => Disposed = true;
        }

        static readonly DateTime StartUtc = new DateTime(2026, 12, 7, 15, 0, 0, DateTimeKind.Utc);

        [Fact]
        public void StartForAppliesSystemAwakeAndComputesDeadline()
        {
            var now = StartUtc;
            var backend = new FakePowerRequestBackend();
            using var controller = new KeepAwakeController(backend, () => now);

            controller.StartFor(TimeSpan.FromMinutes(30));

            Assert.True(controller.IsActive);
            Assert.True(controller.IsTimed);
            Assert.False(controller.IsIndefinite);
            Assert.Equal(StartUtc.AddMinutes(30), controller.ExpiresAtUtc);
            Assert.Equal(TimeSpan.FromMinutes(30), controller.Remaining);
            Assert.True(backend.SystemAwake);
            Assert.False(backend.DisplayOn);
            Assert.Contains("PowerPlanSwitcher", backend.LastReason);
        }

        [Fact]
        public void ZeroOrNegativeDurationIsIgnored()
        {
            var backend = new FakePowerRequestBackend();
            using var controller = new KeepAwakeController(backend, () => StartUtc);

            controller.StartFor(TimeSpan.Zero);
            controller.StartFor(TimeSpan.FromMinutes(-5));

            Assert.False(controller.IsActive);
            Assert.Empty(backend.Calls);
        }

        [Fact]
        public void StartIndefinitelyHasNoExpiration()
        {
            var backend = new FakePowerRequestBackend();
            using var controller = new KeepAwakeController(backend, () => StartUtc);

            controller.StartIndefinitely(screenOn: true);

            Assert.True(controller.IsActive);
            Assert.True(controller.IsIndefinite);
            Assert.False(controller.IsTimed);
            Assert.Null(controller.ExpiresAtUtc);
            Assert.Null(controller.Remaining);
            Assert.Equal("indefinitely", controller.FormatStatus());
            Assert.True(backend.SystemAwake);
            Assert.True(backend.DisplayOn);
        }

        [Fact]
        public void KeepScreenOnCanBeToggledLiveAndRememberedWhileIdle()
        {
            var backend = new FakePowerRequestBackend();
            using var controller = new KeepAwakeController(backend, () => StartUtc);

            controller.SetKeepScreenOn(true);
            Assert.False(controller.IsActive);
            Assert.Empty(backend.Calls);

            controller.StartFor(TimeSpan.FromHours(1));
            Assert.True(backend.SystemAwake);
            Assert.True(backend.DisplayOn);

            controller.SetKeepScreenOn(false);
            Assert.True(backend.SystemAwake);
            Assert.False(backend.DisplayOn);
        }

        [Fact]
        public void ExtendAddsToActiveTimerStartsWhenIdleAndPreservesIndefinite()
        {
            var now = StartUtc;
            var backend = new FakePowerRequestBackend();
            using var controller = new KeepAwakeController(backend, () => now);

            controller.Extend(TimeSpan.FromMinutes(30));
            Assert.Equal(StartUtc.AddMinutes(30), controller.ExpiresAtUtc);

            now = StartUtc.AddMinutes(10);
            controller.Extend(TimeSpan.FromMinutes(30));
            Assert.Equal(StartUtc.AddMinutes(60), controller.ExpiresAtUtc);

            controller.StartIndefinitely();
            controller.Extend(TimeSpan.FromMinutes(30));
            Assert.True(controller.IsIndefinite);
            Assert.Null(controller.ExpiresAtUtc);
        }

        [Fact]
        public void CheckExpirationReleasesBackendOnceDeadlinePasses()
        {
            var now = StartUtc;
            var backend = new FakePowerRequestBackend();
            using var controller = new KeepAwakeController(backend, () => now);

            controller.StartFor(TimeSpan.FromHours(1));

            now = StartUtc.AddMinutes(59);
            Assert.False(controller.CheckExpiration());
            Assert.True(controller.IsActive);
            Assert.True(backend.SystemAwake);

            now = StartUtc.AddHours(1);
            Assert.True(controller.CheckExpiration());
            Assert.False(controller.IsActive);
            Assert.False(backend.SystemAwake);
            Assert.False(backend.DisplayOn);

            // Second check is a no-op.
            Assert.False(controller.CheckExpiration());
        }

        [Fact]
        public void UnpluggingCancelsOnlyWhenSettingEnabledAndTransitioningFromAC()
        {
            var backend = new FakePowerRequestBackend();
            using var controller = new KeepAwakeController(backend, () => StartUtc);

            controller.StartFor(TimeSpan.FromHours(2));

            // Setting off -> stays awake when unplugged.
            Assert.False(controller.HandlePowerSourceTransition(PowerPlugStatus.Online, PowerPlugStatus.Offline, cancelOnBattery: false));
            Assert.True(controller.IsActive);

            // Already on battery -> stays awake.
            Assert.False(controller.HandlePowerSourceTransition(PowerPlugStatus.Offline, PowerPlugStatus.Offline, cancelOnBattery: true));
            Assert.True(controller.IsActive);

            // Plugging in -> stays awake.
            Assert.False(controller.HandlePowerSourceTransition(PowerPlugStatus.Offline, PowerPlugStatus.Online, cancelOnBattery: true));
            Assert.True(controller.IsActive);

            // Unplugging with setting on -> cancels and releases backend.
            Assert.True(controller.HandlePowerSourceTransition(PowerPlugStatus.Online, PowerPlugStatus.Offline, cancelOnBattery: true));
            Assert.False(controller.IsActive);
            Assert.False(backend.SystemAwake);
        }

        [Fact]
        public void ComputeNextLocalOccurrenceWrapsToTomorrowWhenInPast()
        {
            var now = new DateTime(2026, 12, 7, 14, 30, 0, DateTimeKind.Local);

            Assert.Equal(new DateTime(2026, 12, 7, 17, 0, 0, DateTimeKind.Local),
                KeepAwakeController.ComputeNextLocalOccurrence(now, TimeSpan.FromHours(17)));

            Assert.Equal(new DateTime(2026, 12, 8, 14, 30, 0, DateTimeKind.Local),
                KeepAwakeController.ComputeNextLocalOccurrence(now, new TimeSpan(14, 30, 0)));

            Assert.Equal(new DateTime(2026, 12, 8, 9, 0, 0, DateTimeKind.Local),
                KeepAwakeController.ComputeNextLocalOccurrence(now, TimeSpan.FromHours(9)));
        }

        [Theory]
        [InlineData(0, "0m")]
        [InlineData(30, "< 1m")]
        [InlineData(60, "1m")]
        [InlineData(29 * 60 + 1, "30m")]
        [InlineData(30 * 60, "30m")]
        [InlineData(60 * 60, "1h")]
        [InlineData(90 * 60, "1h 30m")]
        [InlineData(125 * 60, "2h 5m")]
        public void FormatDurationProducesCompactReadableStrings(int seconds, string expected)
        {
            Assert.Equal(expected, KeepAwakeController.FormatDuration(TimeSpan.FromSeconds(seconds)));
        }

        [Fact]
        public void DisposeStopsAndDisposesBackend()
        {
            var backend = new FakePowerRequestBackend();
            var controller = new KeepAwakeController(backend, () => StartUtc);
            controller.StartIndefinitely(screenOn: true);

            controller.Dispose();
            controller.Dispose(); // idempotent

            Assert.False(controller.IsActive);
            Assert.False(backend.SystemAwake);
            Assert.False(backend.DisplayOn);
            Assert.True(backend.Disposed);
        }

        [Fact]
        public void StateChangedAndNotificationsCoverStartExtendBatteryAndSkipExpiration()
        {
            var now = StartUtc;
            var backend = new FakePowerRequestBackend();
            using var controller = new KeepAwakeController(backend, () => now);
            var reasons = new List<KeepAwakeChangeReason>();
            controller.StateChanged += reasons.Add;

            controller.StartFor(TimeSpan.FromHours(1));
            var startNotice = controller.FormatNotification(KeepAwakeChangeReason.Started);
            Assert.NotNull(startNotice);
            Assert.Equal("Keep awake is on", startNotice.Value.Title);
            Assert.Contains("1h", startNotice.Value.Body);

            controller.Extend(TimeSpan.FromMinutes(30));
            var extendNotice = controller.FormatNotification(KeepAwakeChangeReason.Extended);
            Assert.NotNull(extendNotice);
            Assert.Equal("Keep awake updated", extendNotice.Value.Title);
            Assert.Contains("1h 30m", extendNotice.Value.Body);

            controller.StartIndefinitely(screenOn: true);
            var indefNotice = controller.FormatNotification(KeepAwakeChangeReason.Updated);
            Assert.NotNull(indefNotice);
            Assert.Contains("screen", indefNotice.Value.Body);
            Assert.Contains("until cancelled", indefNotice.Value.Body);

            Assert.True(controller.HandlePowerSourceTransition(PowerPlugStatus.Online, PowerPlugStatus.Offline, cancelOnBattery: true));
            Assert.NotNull(controller.FormatNotification(KeepAwakeChangeReason.CancelledOnBattery));

            controller.StartFor(TimeSpan.FromMinutes(10));
            now = StartUtc.AddMinutes(10);
            Assert.True(controller.CheckExpiration());
            Assert.Null(controller.FormatNotification(KeepAwakeChangeReason.Expired));
            Assert.Null(controller.FormatNotification(KeepAwakeChangeReason.StoppedManually));

            Assert.Equal(new[]
            {
                KeepAwakeChangeReason.Started,
                KeepAwakeChangeReason.Extended,
                KeepAwakeChangeReason.Updated,
                KeepAwakeChangeReason.CancelledOnBattery,
                KeepAwakeChangeReason.Started,
                KeepAwakeChangeReason.Expired,
            }, reasons);
        }

        [Fact]
        public void Win32BackendAppliesAndReleasesCleanly()
        {
            using var backend = new Win32PowerRequestBackend();
            backend.Apply(true, false, "PowerPlanSwitcher test: system");
            backend.Apply(true, true, "PowerPlanSwitcher test: system");
            backend.Apply(true, true, "PowerPlanSwitcher test: updated reason");
            backend.Apply(false, false, null);
        }
    }
}
