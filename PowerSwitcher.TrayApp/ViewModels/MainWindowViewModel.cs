using Petrroll.Helpers;
using PowerSwitcher.KeepAwake;
using PowerSwitcher.TrayApp.Configuration;
using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Windows;

namespace PowerSwitcher.TrayApp.ViewModels
{
    public class MainWindowViewModel : ObservableObject
    {
        private IPowerManager pwrManager;
        private KeepAwakeController keepAwake;
        private ConfigurationInstance<PowerSwitcherSettings> config;

        public INotifyCollectionChanged Schemas { get; private set; }
        public IPowerSchema ActiveSchema
        {
            get { return pwrManager.CurrentSchema; }
            set { if (value != null && !value.IsActive) { pwrManager.SetPowerSchema(value); } }
        }

        public bool IsKeepAwakeActive => keepAwake?.IsActive == true;
        public Visibility KeepAwakeActiveVisibility => IsKeepAwakeActive ? Visibility.Visible : Visibility.Collapsed;
        public Visibility KeepAwakeIdleVisibility => IsKeepAwakeActive ? Visibility.Collapsed : Visibility.Visible;
        public Visibility KeepAwakeExtendVisibility => keepAwake?.IsTimed == true ? Visibility.Visible : Visibility.Collapsed;

        public bool KeepAwakeScreenOn
        {
            get => keepAwake?.KeepScreenOn == true;
            set
            {
                if (config == null || keepAwake == null) { return; }
                config.Data.KeepAwakeScreenOn = value;
                config.Save();
                keepAwake.SetKeepScreenOn(value);
            }
        }

        public string KeepAwakeStatusText
        {
            get
            {
                if (keepAwake == null || !keepAwake.IsActive) { return "Keep awake"; }
                return $"Awake · {keepAwake.FormatStatus()}";
            }
        }

        public string KeepAwakeScreenTooltip => KeepAwakeScreenOn
            ? "Keep screen on: On (click to allow display sleep)"
            : "Keep screen on: Off (click to keep display on too)";

        public MainWindowViewModel()
        {
            App currApp = System.Windows.Application.Current as App;
            if (currApp == null) { return; }

            this.pwrManager = currApp.PowerManager;
            this.keepAwake = currApp.KeepAwake;
            this.config = currApp.Configuration;

            pwrManager.PropertyChanged += PwrManager_PropertyChanged;
            if (keepAwake != null) { keepAwake.PropertyChanged += KeepAwake_PropertyChanged; }
            config.Data.PropertyChanged += SettingsData_PropertyChanged;

            Schemas = pwrManager.Schemas.WhereObservableSwitchable<ObservableCollection<IPowerSchema>, IPowerSchema>
                (
                sch => WellKnownSchemas.IsStandardPlan(sch.Guid, sch.Name) || sch.IsActive,
                config.Data.ShowOnlyDefaultSchemas
                );
        }

        private void KeepAwake_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            raiseKeepAwakeProperties();
        }

        private void raiseKeepAwakeProperties()
        {
            RaisePropertyChangedEvent(nameof(IsKeepAwakeActive));
            RaisePropertyChangedEvent(nameof(KeepAwakeActiveVisibility));
            RaisePropertyChangedEvent(nameof(KeepAwakeIdleVisibility));
            RaisePropertyChangedEvent(nameof(KeepAwakeExtendVisibility));
            RaisePropertyChangedEvent(nameof(KeepAwakeScreenOn));
            RaisePropertyChangedEvent(nameof(KeepAwakeStatusText));
            RaisePropertyChangedEvent(nameof(KeepAwakeScreenTooltip));
        }

        private void SettingsData_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(PowerSwitcherSettings.ShowOnlyDefaultSchemas))
            {
                updateOnlyDefaultSchemasSetting();
            }
        }

        private void updateOnlyDefaultSchemasSetting()
        {

            (Schemas as ObservableCollectionWhereSwitchableShim<ObservableCollection<IPowerSchema>, IPowerSchema>).FilterOn = config.Data.ShowOnlyDefaultSchemas;
        }

        private void PwrManager_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(IPowerManager.CurrentSchema)) { RaisePropertyChangedEvent(nameof(ActiveSchema)); }
        }

        public void SetGuidAsActive(Guid guid)
        {
            pwrManager.SetPowerSchema(guid);
        }

        public void Refresh()
        {
            pwrManager.UpdateSchemas();
            RefreshKeepAwake();
        }

        public void RefreshKeepAwake()
        {
            keepAwake?.CheckExpiration();
            raiseKeepAwakeProperties();
        }

        public void StartKeepAwake(TimeSpan duration) => keepAwake?.StartFor(duration);

        public void StartKeepAwakeIndefinitely() => keepAwake?.StartIndefinitely();

        public void ExtendKeepAwake(TimeSpan additional) => keepAwake?.Extend(additional);

        public void StopKeepAwake() => keepAwake?.Stop();
    }
}
