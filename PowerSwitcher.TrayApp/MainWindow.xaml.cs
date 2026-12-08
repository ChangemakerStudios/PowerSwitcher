using PowerSwitcher.TrayApp.Extensions;
using PowerSwitcher.TrayApp.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace PowerSwitcher.TrayApp
{
    ////
    //  Code heavily inspired by https://github.com/File-New-Project/EarTrumpet/blob/master/EarTrumpet/MainWindow.xaml.cs
    ////

    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        readonly DispatcherTimer flyoutRefreshTimer;

        public MainWindow()
        {
            flyoutRefreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
            flyoutRefreshTimer.Tick += (s, e) => ViewModel.RefreshKeepAwake();

            InitializeComponent();
            createAndHideWindow();

            // Move keyboard focus to the first element. Disabled this since it is ugly but not sure invisible
            // visuals are preferrable.
            Activated += (s, e) =>
            {
                var container = ElementsList.ItemContainerGenerator.ContainerFromItem(ElementsList.SelectedItem) as FrameworkElement;
                if (container != null) { container.Focus(); }
            };
            SourceInitialized += (s, e) => UpdateTheme();
        }

        private void createAndHideWindow()
        {
            // Ensure the Win32 and WPF windows are created to fix first show issues with DPI Scaling
            Opacity = 0;
            Show();
            Hide();
            Opacity = 1;
        }

        #region ShowingHiding
        public void ToggleWindowVisibility()
        {
            if (this.Visibility == Visibility.Visible)
            {
                flyoutRefreshTimer.Stop();
                this.HideWithAnimation();
            }
            else
            {
                ViewModel.Refresh();
                UpdateTheme();
                UpdateWindowPosition();
                flyoutRefreshTimer.Start();
                this.ShowWithAnimation();
            }
        }

        private void Window_Deactivated(object sender, EventArgs e)
        {
            flyoutRefreshTimer?.Stop();
            this.HideWithAnimation();
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                flyoutRefreshTimer.Stop();
                this.HideWithAnimation();
            }
            else if (e.Key == Key.Enter && !(Keyboard.FocusedElement is ButtonBase))
            {
                flyoutRefreshTimer.Stop();
                this.HideWithAnimation();
            }
            else if ((e.Key == Key.Down || e.Key == Key.Up) && ElementsList.IsKeyboardFocusWithin)
            {
                handleUpDownArrows(sender, e);
            }
        }

        private static void handleUpDownArrows(object sender, KeyEventArgs e)
        {
            var focusedElement = Keyboard.FocusedElement as UIElement;
            if (focusedElement == null) { return; }

            FocusNavigationDirection direction = e.Key == Key.Down ? FocusNavigationDirection.Next : FocusNavigationDirection.Previous;
            focusedElement.MoveFocus(new TraversalRequest(direction));
            e.Handled = true;
        }
        #endregion

        #region ServicesUpdates
        public void RefreshThemeIfVisible()
        {
            // A hidden window picks up the current theme the next time it's shown.
            if (IsVisible) { UpdateTheme(); }
        }

        private void UpdateTheme()
        {
            // Call UpdateTheme before UpdateWindowPosition in case sizes change with the theme.
            ThemeService.UpdateThemeResources(Resources);
            if (ThemeService.IsWindowTransparencyEnabled)
            {
                this.EnableBlur();
            }
            else
            {
                this.DisableBlur();
            }
        }

        private void UpdateWindowPosition()
        {
            RootGrid.UpdateLayout();
            RootGrid.Measure(new Size(Width, MaxHeight));
            Height = Math.Min(MaxHeight, RootGrid.DesiredSize.Height);

            var taskbarState = TaskbarService.GetWinTaskbarState();
            switch (taskbarState.TaskbarPosition)
            {
                case TaskbarPosition.Left:
                    Left = (taskbarState.TaskbarSize.right / this.DpiWidthFactor());
                    Top = (taskbarState.TaskbarSize.bottom / this.DpiHeightFactor()) - Height;
                    break;
                case TaskbarPosition.Right:
                    Left = (taskbarState.TaskbarSize.left / this.DpiWidthFactor()) - Width;
                    Top = (taskbarState.TaskbarSize.bottom / this.DpiHeightFactor()) - Height;
                    break;
                case TaskbarPosition.Top:
                    Left = (taskbarState.TaskbarSize.right / this.DpiWidthFactor()) - Width;
                    Top = (taskbarState.TaskbarSize.bottom / this.DpiHeightFactor());
                    break;
                case TaskbarPosition.Bottom:
                    Left = (taskbarState.TaskbarSize.right / this.DpiWidthFactor()) - Width;
                    Top = (taskbarState.TaskbarSize.top / this.DpiHeightFactor()) - Height;
                    break;
            }
        }
        #endregion

        private void Label_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            var currApp = Application.Current as App;
            if (currApp == null) { return; }

            var config = currApp.Configuration;
            if (config.Data.AutomaticFlyoutHideAfterClick)
            {
                flyoutRefreshTimer.Stop();
                this.HideWithAnimation();
            }
        }

        private void LayoutRoot_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            ScrollViewer scv = (ScrollViewer)sender;
            scv.ScrollToVerticalOffset(scv.VerticalOffset - e.Delta);
            e.Handled = true;
        }

        private void KeepAwakePreset_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is string minutesText && int.TryParse(minutesText, out var minutes))
            {
                ViewModel.StartKeepAwake(TimeSpan.FromMinutes(minutes));
            }
        }

        private void KeepAwakeIndefinite_Click(object sender, RoutedEventArgs e) => ViewModel.StartKeepAwakeIndefinitely();

        private void KeepAwakeExtend_Click(object sender, RoutedEventArgs e) => ViewModel.ExtendKeepAwake(TimeSpan.FromMinutes(30));

        private void KeepAwakeStop_Click(object sender, RoutedEventArgs e) => ViewModel.StopKeepAwake();

        private void KeepAwakeCustom_Click(object sender, RoutedEventArgs e)
        {
            flyoutRefreshTimer.Stop();
            this.HideWithAnimation();
            (Application.Current as App)?.TrayApp?.ShowCustomKeepAwakeDialog();
        }
    }
}
