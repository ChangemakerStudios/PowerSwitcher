using PowerSwitcher.KeepAwake;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace PowerSwitcher.TrayApp
{
    /// <summary>
    /// Lets the user choose a custom duration or target clock time for Keep Awake.
    /// </summary>
    public partial class KeepAwakeDialog : ThemedDialogWindow
    {
        public sealed class TimeChoice
        {
            public DateTime LocalDeadline { get; }
            public string Label { get; }

            public TimeChoice(DateTime localDeadline, string label)
            {
                LocalDeadline = localDeadline;
                Label = label;
            }
        }

        public TimeSpan? SelectedDuration { get; private set; }
        public DateTime? SelectedDeadlineUtc { get; private set; }
        public bool KeepScreenOn => ScreenOnToggle.IsChecked == true;

        bool initialized;

        public KeepAwakeDialog(bool initialKeepScreenOn)
        {
            InitializeComponent();

            ScreenOnToggle.IsChecked = initialKeepScreenOn;
            populateUntilChoices();

            initialized = true;
            updateSummary();

            Loaded += (s, e) =>
            {
                HoursBox.Focus();
                HoursBox.SelectAll();
            };
        }

        private void populateUntilChoices()
        {
            var now = DateTime.Now;
            // Start at the next 15-minute boundary at least 5 minutes from now.
            var minsPastHour = now.Minute;
            var nextQuarter = ((minsPastHour / 15) + 1) * 15;
            var first = new DateTime(now.Year, now.Month, now.Day, now.Hour, 0, 0, DateTimeKind.Local).AddMinutes(nextQuarter);
            if (first - now < TimeSpan.FromMinutes(5)) { first = first.AddMinutes(15); }

            var choices = new List<TimeChoice>();
            for (var i = 0; i < 96; i++) // 24 hours in 15-minute steps
            {
                var target = first.AddMinutes(i * 15);
                var delta = target - now;
                var daySuffix = target.Date == now.Date ? "" : " tomorrow";
                var label = $"{target:t}{daySuffix}  ({KeepAwakeController.FormatDuration(delta)})";
                choices.Add(new TimeChoice(target, label));
            }

            UntilTimeBox.ItemsSource = choices;
            // Default to ~1 hour from now (4th item) when available.
            UntilTimeBox.SelectedIndex = Math.Min(3, choices.Count - 1);
        }

        private void ModeButton_Checked(object sender, RoutedEventArgs e)
        {
            if (!initialized) { return; }

            var isDuration = DurationModeButton.IsChecked == true;
            DurationCard.Visibility = isDuration ? Visibility.Visible : Visibility.Collapsed;
            UntilCard.Visibility = isDuration ? Visibility.Collapsed : Visibility.Visible;
            updateSummary();
        }

        private void NumericBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            e.Handled = !e.Text.All(char.IsDigit);
        }

        private void Input_Changed(object sender, TextChangedEventArgs e)
        {
            if (!initialized) { return; }
            updateSummary();
        }

        private void UntilTimeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!initialized) { return; }
            updateSummary();
        }

        private void ScreenOnToggle_Changed(object sender, RoutedEventArgs e)
        {
            if (!initialized) { return; }
            updateSummary();
        }

        private bool tryReadDuration(out TimeSpan duration)
        {
            duration = TimeSpan.Zero;
            var hours = string.IsNullOrWhiteSpace(HoursBox.Text) ? 0 : (int.TryParse(HoursBox.Text, out var h) ? h : -1);
            var minutes = string.IsNullOrWhiteSpace(MinutesBox.Text) ? 0 : (int.TryParse(MinutesBox.Text, out var m) ? m : -1);
            if (hours < 0 || minutes < 0) { return false; }

            var totalMinutes = (long)hours * 60 + minutes;
            if (totalMinutes <= 0 || totalMinutes > 99 * 60) { return false; }

            duration = TimeSpan.FromMinutes(totalMinutes);
            return true;
        }

        private void updateSummary()
        {
            var screenSuffix = KeepScreenOn ? ", with the screen on" : "";

            if (DurationModeButton.IsChecked == true)
            {
                if (!tryReadDuration(out var duration))
                {
                    SummaryText.Text = "Enter a duration of at least 1 minute.";
                    SummaryText.SetResourceReference(TextBlock.ForegroundProperty, "Critical");
                    StartButton.IsEnabled = false;
                    return;
                }

                var target = DateTime.Now + duration;
                var daySuffix = target.Date == DateTime.Now.Date ? "" : " tomorrow";
                SummaryText.Text = $"Will stay awake until {target:t}{daySuffix} ({KeepAwakeController.FormatDuration(duration)}){screenSuffix}.";
                SummaryText.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
                StartButton.IsEnabled = true;
            }
            else
            {
                if (!(UntilTimeBox.SelectedItem is TimeChoice choice))
                {
                    SummaryText.Text = "Choose a time.";
                    SummaryText.SetResourceReference(TextBlock.ForegroundProperty, "Critical");
                    StartButton.IsEnabled = false;
                    return;
                }

                var remaining = choice.LocalDeadline - DateTime.Now;
                var daySuffix = choice.LocalDeadline.Date == DateTime.Now.Date ? "" : " tomorrow";
                SummaryText.Text = $"Will stay awake until {choice.LocalDeadline:t}{daySuffix} ({KeepAwakeController.FormatDuration(remaining)}){screenSuffix}.";
                SummaryText.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondary");
                StartButton.IsEnabled = true;
            }
        }

        private void StartButton_Click(object sender, RoutedEventArgs e)
        {
            if (DurationModeButton.IsChecked == true)
            {
                if (!tryReadDuration(out var duration)) { return; }
                SelectedDuration = duration;
                SelectedDeadlineUtc = null;
            }
            else
            {
                if (!(UntilTimeBox.SelectedItem is TimeChoice choice)) { return; }
                var deadline = choice.LocalDeadline > DateTime.Now
                    ? choice.LocalDeadline
                    : KeepAwakeController.ComputeNextLocalOccurrence(DateTime.Now, choice.LocalDeadline.TimeOfDay);
                SelectedDeadlineUtc = deadline.ToUniversalTime();
                SelectedDuration = null;
            }

            DialogResult = true;
            Close();
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
