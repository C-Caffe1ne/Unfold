using System.ComponentModel;
using Unfold.Core;

namespace Unfold.Desktop;

internal interface IAccountScreenService : IDisposable
{
    bool CanSignIn { get; }
    Task<AccountSession> SignInAsync(CancellationToken token);
    Task<AccountSession?> RestoreSessionAsync(CancellationToken token) => Task.FromResult<AccountSession?>(null);
    Task ClearSavedSessionAsync() => Task.CompletedTask;
    Task SignOutAsync(AccountSession session, CancellationToken token);
}

/// <summary>Google sign-in presentation. AppRuntime decides when a signed-in session starts the app.</summary>
public sealed class AccountScreenModel : INotifyPropertyChanged, IDisposable
{
    private readonly IAccountScreenService service;
    private AccountSession? session;
    private CancellationTokenSource? operation;
    private bool disposed;
    private bool restorePending;
    internal bool RestoredAutomatically { get; private set; }
    public AccountScreenContent Content { get; private set; }
    public AccountScreenCopy Copy => Content.Copy;
    public bool IsBusy => operation is not null;
    /// <summary>Stays true after disposal so the closing window can still report a completed sign-in.</summary>
    public bool SignedIn { get; private set; }
    public string Status { get; private set; } = "";
    public bool HasStatus => Status.Length != 0;
    public bool CanPrimary => !IsBusy && !SignedIn && service.CanSignIn;
    public string PrimaryText => IsBusy ? Copy.SigningInButton : restorePending ? Copy.RetryButton : Copy.GoogleButton;
    public event PropertyChangedEventHandler? PropertyChanged;
    internal event Action<AccountSession?>? SessionChanged;

    internal AccountScreenModel(AccountScreenContent content, IAccountScreenService service)
    {
        Content = content; this.service = service;
        if (!service.CanSignIn) Status = Copy.SignInUnavailable;
    }
    public async Task PrimaryAsync()
    {
        if (disposed || !CanPrimary) return;
        if (restorePending) { await RestoreAsync(); return; }
        RestoredAutomatically = false;
        using var pending = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        operation = pending;
        Status = Copy.BrowserWaiting; Notify();
        try
        {
            var signedIn = await service.SignInAsync(pending.Token);
            pending.Token.ThrowIfCancellationRequested();
            if (disposed) return;
            SetSession(signedIn); Status = "";
        }
        catch (OperationCanceledException) { if (!disposed) Status = Copy.SignInCancelled; }
        catch (AccountException error)
        {
            if (!disposed) Status = error.Failure == AccountFailure.SessionStorageUnavailable ? Copy.SessionStorageUnavailable : Copy.SignInFailed;
        }
        finally { operation = null; if (!disposed) Notify(); }
    }
    internal async Task RestoreAsync()
    {
        if (disposed || IsBusy || session is not null) return;
        using var pending = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        operation = pending; Notify();
        try
        {
            var restored = await service.RestoreSessionAsync(pending.Token);
            pending.Token.ThrowIfCancellationRequested();
            if (disposed) return;
            restorePending = false;
            if (restored is null) { Status = service.CanSignIn ? "" : Copy.SignInUnavailable; return; }
            SetSession(restored); Status = "";
            RestoredAutomatically = true;
        }
        catch (OperationCanceledException) { if (!disposed) RestoreFailed(Copy.RestoreUnavailable); }
        catch (AccountException error)
        {
            if (disposed) return;
            if (error.Failure == AccountFailure.AuthenticationRequired)
            {
                var cleared = await ForgetInvalidSessionAsync();
                if (disposed) return;
                restorePending = false;
                Status = cleared ? Copy.SignInFailed : Copy.SessionStorageUnavailable;
            }
            else RestoreFailed(error.Failure == AccountFailure.SessionStorageUnavailable ? Copy.SessionStorageUnavailable : Copy.RestoreUnavailable);
        }
        finally { operation = null; if (!disposed) Notify(); }
    }
    private void RestoreFailed(string message) { restorePending = true; Status = message; }
    /// <summary>Cancels the sign-in or restore in progress.</summary>
    public void Secondary() => operation?.Cancel();
    private async Task<bool> ForgetInvalidSessionAsync()
    {
        try { await service.ClearSavedSessionAsync(); return true; }
        catch (AccountException) { return false; }
    }
    private void Notify() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    /// <summary>Shows the same screen state with other copy, such as after a language change.</summary>
    internal void UseContent(AccountScreenContent content)
    {
        if (disposed) return;
        var previous = Copy;
        Content = content;
        // Every status line comes from the copy, so it moves to the same message in the new copy.
        var status = typeof(AccountScreenCopy).GetProperties()
            .FirstOrDefault(property => Status.Length > 0 && Equals(property.GetValue(previous), Status));
        if (status is not null) Status = (string)status.GetValue(content.Copy)!;
        Notify();
    }
    private void SetSession(AccountSession? value) { session = value; SignedIn = value is not null; SessionChanged?.Invoke(value); }
    internal void ReportSignOutFailure(bool storageFailed = false)
    { Status = storageFailed ? Copy.SessionStorageUnavailable : Copy.SignOutUnavailable; Notify(); }
    public void Dispose() { if (disposed) return; disposed = true; operation?.Cancel(); service.Dispose(); session = null; }
}
