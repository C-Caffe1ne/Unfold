using Unfold.Core;

namespace Unfold.Desktop;

public sealed partial class AppRuntime
{
    private bool signInRequired, accessGranted;
    private int accessGeneration;
    private bool accountStartupPending;
    private AccountScreenModel? restoringAccount;
    internal bool AccessAllowed => !signInRequired || accessGranted;

    private AccountScreenModel CreateAccountModel()
    {
        var model = new AccountScreenModel(AccountContent, CreateAccountService());
        model.SessionChanged += AccountSessionChanged;
        return model;
    }

    private void AccountSessionChanged(AccountSession? value)
    {
        if (value is null || value.UserId != accountSession?.UserId) LockAccess();
        accountSession = value; Changed?.Invoke();
    }

    private async Task RestoreAccountAtStartup()
    {
        var model = CreateAccountModel();
        restoringAccount = model;
        try
        {
            // Do not create a login window until the saved-session check finishes.
            await model.RestoreAsync();
            if (disposed || quitting || restoringAccount != model) return;
            accountStartupPending = false;
            if (model.SignedIn && accountSession is not null)
                await GrantAccess(!backgroundStart);
            else
            {
                // Keep the restore error and retry action in the fallback screen.
                ShowAccount(model);
                restoringAccount = null; // The window now owns the model.
            }
        }
        finally
        {
            if (restoringAccount == model) CancelAccountRestore();
        }
    }

    private void CancelAccountRestore()
    {
        accountStartupPending = false;
        if (restoringAccount is not { } model) return;
        restoringAccount = null;
        model.SessionChanged -= AccountSessionChanged;
        model.Dispose();
    }

    private async Task GrantAccess(bool showSettings = true)
    {
        if (disposed || quitting || AccountSignOutPending || accountSession is null) return;
        var generation = ++accessGeneration;
        accessGranted = true;
        Clock.Start(monotonic.Elapsed); timer.Start(); RefreshTray();
        try
        {
            await UpdatePet();
            if (!disposed && AccessAllowed && generation == accessGeneration && showSettings) ShowSettings();
        }
        catch (Exception error)
        {
            AppPaths.Log(error);
            if (!disposed && AccessAllowed && generation == accessGeneration)
            {
                ShowSettings();
                await Ui.Error(settingsWindow!, error);
            }
        }
    }

    private void LockAccess()
    {
        if (!signInRequired) return;
        accessGeneration++; accessGranted = false;
        timer.Stop(); noticeExpiryTimer.Stop(); scheduledNoticeExpiry = null;
        ClearReminderPreview(); CancelReminder(); Clock.Stop(monotonic.Elapsed);
        soundPlayer.Stop(); pet?.HidePet(); settingsWindow?.HideToTray();
        RefreshTray(); Changed?.Invoke();
    }
}
