using Pcus.Core;
using Pcus.Services;

namespace Pcus.ViewModels;

/// <summary>Account section of the Settings page: sign in with Google / GitHub, back up and restore settings.</summary>
public sealed class AccountViewModel : ObservableObject
{
    private readonly AccountService _service;
    private readonly Action _settingsRestored;
    private readonly SynchronizationContext _ui;
    private CancellationTokenSource? _signInCts;
    private CancellationTokenSource? _autoBackupCts;
    private bool _busy;
    private string? _messageKey;
    private string? _messageDetail;
    private bool _messageIsError;
    private DeviceCode? _deviceCode;
    private string? _waitingProvider;
    private bool _codeCopied;

    public AccountViewModel(AccountService service, Action settingsRestored, SynchronizationContext ui)
    {
        _service = service;
        _settingsRestored = settingsRestored;
        _ui = ui;
        GoogleCommand = new RelayCommand(_ => _ = SignInAsync("google"), _ => !_busy && _service.Config.HasGoogle);
        GitHubCommand = new RelayCommand(_ => _ = SignInAsync("github"), _ => !_busy && _service.Config.HasGitHub);
        CancelCommand = new RelayCommand(_ => _signInCts?.Cancel());
        SignOutCommand = new RelayCommand(_ => _ = SignOutAsync(), _ => !_busy);
        BackupCommand = new RelayCommand(_ => _ = BackupAsync(manual: true), _ => !_busy);
        RestoreCommand = new RelayCommand(_ => _ = RestoreAsync(), _ => !_busy);
        CopyCodeCommand = new RelayCommand(_ => CopyCode());
        OpenSetupCommand = new RelayCommand(_ => Shell.OpenUrl("https://github.com/snmustafa/PCUS/blob/main/docs/LOGIN_SETUP.md"));
        OpenDeviceUrlCommand = new RelayCommand(_ => { if (_deviceCode is not null) Shell.OpenUrl(_deviceCode.VerificationUri); });

        _service.Changed += () => _ui.Post(_ => RaiseAll(), null);
        AppSettings.Saved += ScheduleAutoBackup;
        Loc.Changed += RaiseAll;
    }

    public RelayCommand GoogleCommand { get; }
    public RelayCommand GitHubCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand SignOutCommand { get; }
    public RelayCommand BackupCommand { get; }
    public RelayCommand RestoreCommand { get; }
    public RelayCommand CopyCodeCommand { get; }
    public RelayCommand OpenSetupCommand { get; }
    public RelayCommand OpenDeviceUrlCommand { get; }

    private AccountData? A => _service.Account;

    public bool IsSignedIn => A is not null;
    public bool IsSignedOut => A is null && _waitingProvider is null;
    public bool IsWaiting => _waitingProvider is not null;
    public bool IsWaitingGitHub => _waitingProvider == "github" && _deviceCode is not null;
    public bool IsWaitingGoogle => _waitingProvider == "google";
    public bool NotConfigured => !_service.Config.HasGoogle && !_service.Config.HasGitHub;
    public bool GoogleAvailable => _service.Config.HasGoogle;
    public bool GitHubAvailable => _service.Config.HasGitHub;

    public string DisplayName => A?.Name ?? A?.Login ?? "";
    public string Subtitle => A is null ? "" : A.Email ?? (A.Login is null ? "" : "@" + A.Login);
    public string? AvatarUrl => A?.AvatarUrl;
    public string Initial => DisplayName.Length > 0 ? DisplayName[..1].ToUpper(Loc.Culture) : "?";
    public string ProviderText => A is null ? "" : Loc.F("acc_via", A.Provider == "google" ? "Google" : "GitHub");
    public string BackupPlaceText => A is null ? "" : Loc.T(A.Provider == "google" ? "acc_place_google" : "acc_place_github");

    public string LastBackupText => A?.LastBackupUtc is DateTime t
        ? Loc.F("acc_last_backup", t.ToLocalTime().ToString("g", Loc.Culture))
        : Loc.T("acc_no_backup_yet");

    public string UserCode => _deviceCode?.UserCode ?? "";
    public bool CodeCopied { get => _codeCopied; private set => Set(ref _codeCopied, value); }

    public bool AutoBackup
    {
        get => AppSettings.Current.CloudAutoBackup;
        set { AppSettings.Current.CloudAutoBackup = value; AppSettings.Current.Save(); OnPropertyChanged(); }
    }

    public bool IsBusy => _busy;
    public string Message => _messageKey is null ? "" : _messageDetail is null ? Loc.T(_messageKey) : Loc.T(_messageKey) + " (" + _messageDetail + ")";
    public bool HasMessage => _messageKey is not null;
    public bool MessageIsError => _messageIsError;

    // ── Actions ─────────────────────────────────────────────────────────────

    private async Task SignInAsync(string provider)
    {
        _signInCts?.Cancel();
        _signInCts = new CancellationTokenSource();
        var ct = _signInCts.Token;
        SetBusy(true);
        _waitingProvider = provider;
        _deviceCode = null;
        SetMessage(null);
        RaiseAll();
        try
        {
            if (provider == "github")
                await Task.Run(() => _service.SignInGitHubAsync(code => _ui.Post(_ =>
                {
                    _deviceCode = code;
                    CopyCode();
                    RaiseAll();
                }, null), ct), ct);
            else
                await Task.Run(() => _service.SignInGoogleAsync(ct), ct);

            SetMessage("acc_signed_in");
            // If a backup already exists in the account, offer it; otherwise create the first one
            await OfferRestoreOrBackupAsync();
        }
        catch (OperationCanceledException) { SetMessage(null); }
        catch (AccountException ex) { Log.Warn($"Sign-in failed ({provider}): {ex.MessageKey} {ex.Message}"); SetMessage(ex.MessageKey, ex.Message == ex.MessageKey ? null : ex.Message, error: true); }
        catch (Exception ex) { Log.Error($"Sign-in failed ({provider})", ex); SetMessage("acc_err_generic", ex.Message, error: true); }
        finally
        {
            _waitingProvider = null;
            _deviceCode = null;
            SetBusy(false);
            RaiseAll();
        }
    }

    private async Task OfferRestoreOrBackupAsync()
    {
        try
        {
            var existing = await Task.Run(() => _service.DownloadBackupAsync());
            if (existing is null)
            {
                await Task.Run(() => _service.BackupAsync());
                SetMessage("acc_first_backup");
            }
            else
            {
                SetMessage("acc_backup_found");
            }
        }
        catch (AccountException ex) { SetMessage(ex.MessageKey, ex.Message == ex.MessageKey ? null : ex.Message, error: true); }
        catch (Exception ex) { Log.Warn("Backup check after sign-in failed: " + ex.Message); }
    }

    private async Task SignOutAsync()
    {
        SetBusy(true);
        try { await _service.SignOutAsync(); SetMessage("acc_signed_out"); }
        finally { SetBusy(false); RaiseAll(); }
    }

    private async Task BackupAsync(bool manual)
    {
        if (A is null) return;
        if (manual) SetBusy(true);
        try
        {
            await Task.Run(() => _service.BackupAsync());
            if (manual) SetMessage("acc_backup_done");
        }
        catch (AccountException ex)
        {
            Log.Warn($"Backup failed: {ex.MessageKey} {ex.Message}");
            if (manual || ex.MessageKey == "acc_err_session") SetMessage(ex.MessageKey, ex.Message == ex.MessageKey ? null : ex.Message, error: true);
        }
        catch (Exception ex)
        {
            Log.Error("Backup failed", ex);
            if (manual) SetMessage("acc_err_generic", ex.Message, error: true);
        }
        finally { if (manual) SetBusy(false); RaiseAll(); }
    }

    private async Task RestoreAsync()
    {
        SetBusy(true);
        try
        {
            var restored = await Task.Run(() => _service.DownloadBackupAsync());
            if (restored is null) { SetMessage("acc_no_backup"); return; }
            _suppressAutoBackup = true;
            AppSettings.Replace(restored);
            _suppressAutoBackup = false;
            _settingsRestored();
            SetMessage("acc_restored");
        }
        catch (AccountException ex) { SetMessage(ex.MessageKey, ex.Message == ex.MessageKey ? null : ex.Message, error: true); }
        catch (Exception ex) { Log.Error("Restore failed", ex); SetMessage("acc_err_generic", ex.Message, error: true); }
        finally { _suppressAutoBackup = false; SetBusy(false); RaiseAll(); }
    }

    private bool _suppressAutoBackup;

    /// <summary>Settings changed: back up automatically 20 seconds after the last change (one upload for many clicks).</summary>
    private void ScheduleAutoBackup()
    {
        if (_suppressAutoBackup || A is null || !AppSettings.Current.CloudAutoBackup) return;
        _autoBackupCts?.Cancel();
        var cts = _autoBackupCts = new CancellationTokenSource();
        _ = Task.Delay(TimeSpan.FromSeconds(20), cts.Token).ContinueWith(t =>
        {
            if (!t.IsCanceled) _ui.Post(_ => _ = BackupAsync(manual: false), null);
        }, TaskScheduler.Default);
    }

    private async void CopyCode()
    {
        if (_deviceCode is null) return;
        try
        {
            System.Windows.Clipboard.SetText(_deviceCode.UserCode);
            CodeCopied = true;
            await Task.Delay(2500);
            CodeCopied = false;
        }
        catch (Exception ex) { Log.Warn("Could not copy code: " + ex.Message); }
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        foreach (var c in new[] { GoogleCommand, GitHubCommand, SignOutCommand, BackupCommand, RestoreCommand }) c.RaiseCanExecuteChanged();
        OnPropertyChanged(nameof(IsBusy));
    }

    private void SetMessage(string? key, string? detail = null, bool error = false)
    {
        _messageKey = key;
        _messageDetail = detail;
        _messageIsError = error;
        OnPropertyChanged(nameof(Message));
        OnPropertyChanged(nameof(HasMessage));
        OnPropertyChanged(nameof(MessageIsError));
    }

    private void RaiseAll()
    {
        OnPropertyChanged(string.Empty);
        foreach (var c in new[] { GoogleCommand, GitHubCommand, SignOutCommand, BackupCommand, RestoreCommand }) c.RaiseCanExecuteChanged();
    }
}
