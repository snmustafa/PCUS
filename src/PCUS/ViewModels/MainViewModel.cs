using System.Collections.ObjectModel;
using Pcus.Core;
using Pcus.Services;

namespace Pcus.ViewModels;

public sealed class NavItemViewModel : ObservableObject
{
    private bool _isSelected;
    private readonly string _key;

    public NavItemViewModel(string key, string iconKey, object page)
    {
        _key = key;
        IconKey = iconKey;
        Page = page;
        Loc.Changed += () =>
        {
            OnPropertyChanged(nameof(Title));
            OnPropertyChanged(nameof(ShortTitle));
        };
    }

    /// <summary>Translation key; also the page id (e.g. "nav_cpu").</summary>
    public string Key => _key;
    public string Title => Loc.T(_key);
    /// <summary>Short name shown under the icon in the sidebar.</summary>
    public string ShortTitle => Loc.T(_key + "_s");
    /// <summary>Geometry key in Themes/Icons.xaml.</summary>
    public string IconKey { get; }
    public object Page { get; }
    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }
}

public sealed class MainViewModel : ObservableObject
{
    private object? _currentPage;
    private object? _pageBeforeHide;
    private string? _sensorError;
    private string? _driverStatusKey;
    private int _snapshotsSeen;

    public MainViewModel(HardwareMonitorService service, SynchronizationContext ui, bool isAdmin, AppActions actions)
    {
        IsAdmin = isAdmin;
        Dashboard = new DashboardViewModel(service, ui);
        Settings = new SettingsViewModel(actions);
        Settings.Account = new AccountViewModel(new AccountService(), actions.SettingsRestored, ui);
        Info = new InfoViewModel(actions);
        Drivers = new DriversViewModel();
        service.SensorError += msg => ui.Post(_ => SensorError = msg, null);
        service.SnapshotReady += snapshot => CheckSensorAccess(snapshot, ui);

        NavItems = new ObservableCollection<NavItemViewModel>
        {
            new("nav_home", "Icon.Home", Dashboard),
            new("nav_cpu", "Icon.Cpu", new CpuDetailViewModel(service, ui)),
            new("nav_gpu", "Icon.Gpu", new GpuDetailViewModel(service, ui)),
            new("nav_ram", "Icon.Ram", new RamDetailViewModel(service, ui)),
            new("nav_storage", "Icon.Disk", new StorageDetailViewModel(service, ui)),
            new("nav_board", "Icon.Board", new BoardDetailViewModel(service, ui)),
            new("nav_cooling", "Icon.Fan", new CoolingViewModel(service, ui)),
            // Drivers: graphics card and processor/chipset drivers only
            new("nav_drivers", "Icon.Driver", Drivers),
            // System page: operating system + About + Let's build a project
            new("nav_system", "Icon.Info", new SystemViewModel(service, ui, actions, Info)),
        };
        BottomItems = new ObservableCollection<NavItemViewModel>
        {
            new("nav_settings", "Icon.Settings", Settings),
        };

        _currentPage = Dashboard;
        NavItems[0].IsSelected = true;
        NavigateCommand = new RelayCommand(p => { if (p is NavItemViewModel item) Navigate(item); });
        // Clicking a dashboard card opens the matching detail page
        Dashboard.NavigateRequested = key =>
        {
            var item = NavItems.Concat(BottomItems).FirstOrDefault(n => n.Key == key);
            if (item is not null) Navigate(item);
        };
        Loc.Changed += () => OnPropertyChanged(nameof(DriverStatus));
    }

    public DashboardViewModel Dashboard { get; }
    public SettingsViewModel Settings { get; }
    public InfoViewModel Info { get; }
    public DriversViewModel Drivers { get; }
    public ObservableCollection<NavItemViewModel> NavItems { get; }
    public ObservableCollection<NavItemViewModel> BottomItems { get; }
    public RelayCommand NavigateCommand { get; }
    public bool IsAdmin { get; }

    public object? CurrentPage { get => _currentPage; private set => Set(ref _currentPage, value); }

    /// <summary>
    /// When the window is hidden to the tray, the page view is unloaded (drawings, animations and the visual tree leave memory).
    /// Data and chart history are kept in the view models; the page comes back as it was when the window opens.
    /// </summary>
    public void SetWindowHidden(bool hidden)
    {
        if (hidden)
        {
            if (_currentPage is null) return;
            _pageBeforeHide = _currentPage;
            CurrentPage = null;
        }
        else if (_currentPage is null)
        {
            CurrentPage = _pageBeforeHide ?? Dashboard;
        }
    }

    public string? SensorError
    {
        get => _sensorError;
        private set { if (Set(ref _sensorError, value)) OnPropertyChanged(nameof(HasSensorError)); }
    }

    public bool HasSensorError => !string.IsNullOrEmpty(_sensorError);

    /// <summary>PawnIO driver install status banner (e.g. "installing…").</summary>
    public string? DriverStatus => _driverStatusKey is null ? null : Loc.T(_driverStatusKey);
    public bool HasDriverStatus => _driverStatusKey is not null;

    public void SetDriverStatus(string? key)
    {
        _driverStatusKey = key;
        OnPropertyChanged(nameof(DriverStatus));
        OnPropertyChanged(nameof(HasDriverStatus));
        if (key == "pawnio_done") SensorError = null;
    }

    /// <summary>
    /// If no CPU temperature arrives in the first few readings, the kernel driver isn't accessible.
    /// (Automatic PawnIO install is attempted in App; only an explanation is shown here.)
    /// </summary>
    private void CheckSensorAccess(Models.SensorSnapshot snapshot, SynchronizationContext ui)
    {
        if (_snapshotsSeen < 0) return;
        if (snapshot.Cpu?.Temperature is not null)
        {
            _snapshotsSeen = -1;
            ui.Post(_ => { if (_driverStatusKey == "pawnio_missing") SetDriverStatus(null); }, null);
            return;
        }
        if (++_snapshotsSeen < 5) return;
        _snapshotsSeen = -1;
        if (!IsAdmin) return; // the administrator warning is already shown
        ui.Post(_ => { if (_driverStatusKey is null) SetDriverStatus("pawnio_missing"); }, null);
    }

    public void NavigateTo(object page)
    {
        var item = NavItems.Concat(BottomItems).FirstOrDefault(n => n.Page == page);
        if (item is not null) Navigate(item);
    }

    private void Navigate(NavItemViewModel item)
    {
        foreach (var n in NavItems.Concat(BottomItems)) n.IsSelected = n == item;
        CurrentPage = item.Page;
        if (item.Page is DriversViewModel drivers) drivers.EnsureChecked();
    }
}
