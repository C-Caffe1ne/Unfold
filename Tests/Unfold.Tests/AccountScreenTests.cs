using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Svg;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Unfold.Core;
using Unfold.Desktop;

namespace Unfold.Tests;

public class AccountPresentationTests
{
    [Fact]
    public void UpdatedWelcomeAppearsOnceEvenWhenLegacyDismissalExists()
    {
        using var dir = new TempDirectory();
        var marker = Path.Combine(dir.Path, "account-welcome-seen");
        Assert.False(AppRuntime.HasSeenCurrentAccountWelcome(marker));
        File.WriteAllText(marker, "1");
        Assert.False(AppRuntime.HasSeenCurrentAccountWelcome(marker));
        File.WriteAllText(marker, AppRuntime.AccountWelcomeRevision);
        Assert.True(AppRuntime.HasSeenCurrentAccountWelcome(marker));
    }

    [Fact]
    public void EditedCopyLoadsWithoutCodeChangesAndInvalidJsonFallsBack()
    {
        using var dir = new TempDirectory();
        var content = AccountScreenContent.Load();
        content = content with { Brand = "Changed", Copy = content.Copy with { WelcomeTitle = "Changed title" } };
        var path = Path.Combine(dir.Path, "entry-screen.json");
        File.WriteAllText(path, JsonSerializer.Serialize(content, AccountScreenContent.JsonOptions));
        var edited = AccountScreenContent.Load(path);
        Assert.Equal("Changed", edited.Brand); Assert.Equal("Changed title", edited.Copy.WelcomeTitle);
        File.WriteAllText(path, "{invalid json");
        Assert.Equal("unfold", AccountScreenContent.Load(path).Brand);
    }

    [Fact]
    public void OlderPresentationFilesWithPricesAndPurchaseCopyStillLoad()
    {
        var json = JsonNode.Parse(File.ReadAllText(Path.Combine(AccountScreenContent.AssetRoot, "entry-screen.json")))!.AsObject();
        json["defaultMarket"] = "GLOBAL";
        json["markets"] = JsonNode.Parse("""[{ "id": "GLOBAL", "label": "USD", "currency": "USD", "amountMinor": 299, "minorUnitDigits": 2, "prefix": "US$", "suffix": "" }]""");
        json["copy"]!["purchaseButton"] = "구매하기";
        var content = AccountScreenContent.Parse(json.ToJsonString());
        Assert.Equal(AccountScreenContent.Load().Copy, content.Copy);
    }

    [Fact]
    public void InvalidPresentationFallsBackAndImageCannotEscapeAssetDirectory()
    {
        var content = AccountScreenContent.Load();
        foreach (var invalid in new[] { content with { CompanionImage = "../../other.png" },
            content with { Copy = content.Copy with { WelcomeTitle = null! } } })
            Assert.Throws<InvalidDataException>(() => AccountScreenContent.Parse(JsonSerializer.Serialize(invalid, AccountScreenContent.JsonOptions)));
    }

    [Fact]
    public async Task GoogleSignInIsTheOnlyStepAndSignsInWithoutAPurchaseCheck()
    {
        var service = new FakeAccountService();
        using var model = new AccountScreenModel(AccountScreenContent.Load(), service);
        AccountSession? published = null; model.SessionChanged += value => published = value;
        Assert.Equal(model.Copy.GoogleButton, model.PrimaryText); Assert.True(model.CanPrimary);
        await model.PrimaryAsync();
        Assert.True(model.SignedIn); Assert.False(model.CanPrimary); Assert.Equal("", model.Status);
        Assert.Equal(1, service.SignInCalls); Assert.Equal("person@example.test", published!.Email);
    }

    [Fact]
    public async Task SignInErrorsStayOnLoginAndAllowRetry()
    {
        var service = new FakeAccountService { SignInError = new(AccountFailure.Unavailable) };
        using var model = new AccountScreenModel(AccountScreenContent.Load(), service);
        await model.PrimaryAsync();
        Assert.False(model.SignedIn); Assert.True(model.CanPrimary); Assert.Equal(model.Copy.SignInFailed, model.Status);
        service.SignInError = new(AccountFailure.SessionStorageUnavailable);
        await model.PrimaryAsync(); Assert.Equal(model.Copy.SessionStorageUnavailable, model.Status);
        service.SignInError = null;
        await model.PrimaryAsync();
        Assert.True(model.SignedIn); Assert.Equal(3, service.SignInCalls);
    }

    [Fact]
    public async Task CancelAndRepeatedClicksCannotStartExtraLoginsOrApplyLateResults()
    {
        var pending = new TaskCompletionSource<AccountSession>(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new FakeAccountService { SignIn = _ => pending.Task };
        using var model = new AccountScreenModel(AccountScreenContent.Load(), service);
        var task = model.PrimaryAsync();
        await model.PrimaryAsync();
        Assert.Equal(1, service.SignInCalls); Assert.True(model.IsBusy);
        Assert.Equal(model.Copy.SigningInButton, model.PrimaryText);
        model.Secondary(); pending.SetResult(FakeAccountService.Session);
        await task;
        Assert.False(model.SignedIn); Assert.False(model.IsBusy);
        Assert.Equal(model.Copy.SignInCancelled, model.Status);
    }

    [Fact]
    public async Task DisposingScreenCancelsWorkAndForgetsSession()
    {
        var service = new FakeAccountService { SignIn = async token => { await Task.Delay(Timeout.Infinite, token); return FakeAccountService.Session; } };
        var model = new AccountScreenModel(AccountScreenContent.Load(), service);
        var task = model.PrimaryAsync(); model.Dispose(); await task;
        Assert.True(service.Disposed); Assert.False(model.SignedIn);
    }
}

internal sealed class FakeAccountService : IAccountScreenService
{
    public static AccountSession Session => new(Guid.NewGuid(), "private-access", "private-refresh", DateTimeOffset.UtcNow.AddHours(1), "person@example.test");
    public bool CanSignIn { get; set; } = true;
    public int SignInCalls { get; private set; }
    public int SignOutCalls { get; private set; }
    public int RestoreCalls { get; private set; }
    public int ClearCalls { get; private set; }
    public Func<CancellationToken, Task<AccountSession?>>? RestoreSession { get; set; }
    public Func<Task>? ClearSavedSession { get; set; }
    public Func<AccountSession, CancellationToken, Task>? SignOut { get; set; }
    public bool Disposed { get; private set; }
    public AccountException? SignInError { get; set; }
    public Func<CancellationToken, Task<AccountSession>>? SignIn { get; set; }
    public Task<AccountSession> SignInAsync(CancellationToken token)
    {
        SignInCalls++;
        return SignInError is not null ? Task.FromException<AccountSession>(SignInError) : SignIn?.Invoke(token) ?? Task.FromResult(Session);
    }
    public Task SignOutAsync(AccountSession session, CancellationToken token)
    {
        SignOutCalls++;
        return SignOut?.Invoke(session, token) ?? Task.CompletedTask;
    }
    public Task<AccountSession?> RestoreSessionAsync(CancellationToken token)
    {
        RestoreCalls++;
        return RestoreSession?.Invoke(token) ?? Task.FromResult<AccountSession?>(null);
    }
    public Task ClearSavedSessionAsync() { ClearCalls++; return ClearSavedSession?.Invoke() ?? Task.CompletedTask; }
    public void Dispose() => Disposed = true;
}

[Collection("Timer settings")]
public class AccountWindowTests
{
    [AvaloniaFact]
    public void InvalidConnectionOverrideDisablesSignInWithoutBreakingTheApp()
    {
        const string name = "UNFOLD_SUPABASE_URL";
        var original = Environment.GetEnvironmentVariable(name);
        try
        {
            Environment.SetEnvironmentVariable(name, "not an absolute URI");
            Assert.Null(AccountConnection.Load());
            using var service = new DesktopAccountService(AccountScreenContent.Load());
            Assert.False(service.CanSignIn);
        }
        finally { Environment.SetEnvironmentVariable(name, original); }
    }

    [AvaloniaFact]
    public void ALayoutRendersLoginWithSharedThemesAndFitsMinimumSize()
    {
        var previous = DesignSystem.CurrentTheme;
        try
        {
            foreach (var theme in DesignSystem.Themes)
            {
                DesignSystem.ApplyTheme(theme.Id);
                using var model = new AccountScreenModel(AccountScreenContent.Load(), new FakeAccountService());
                var window = new AccountWindow(model); window.Show(); Layout();
                Assert.Equal(model.Copy.WelcomeTitle, window.FindControl<TextBlock>("AccountHeading")!.Text);
                Assert.Same(DesignSystem.Shell, window.FindControl<Border>("AccountFrame")!.Background);
                var companion = Assert.IsType<Image>(window.FindControl<Border>("AccountPetPanel")!.Child);
                Assert.Same(window.FindControl<Image>("AccountCompanion"), companion);
                Assert.NotNull(companion.Source);
                var brandLogo = window.FindControl<Image>("AccountBrandLogo")!;
                Assert.Equal(new PixelSize(640, 176), Assert.IsType<Avalonia.Media.Imaging.Bitmap>(brandLogo.Source).PixelSize);
                AssertInside(window, brandLogo);
                var googleIcon = window.FindControl<Image>("AccountGoogleIcon")!;
                Assert.IsType<SvgImage>(googleIcon.Source);
                Assert.True(googleIcon.IsVisible);
                Assert.Equal(new Size(24, 24), googleIcon.Bounds.Size);
                foreach (var removed in new[] { "AccountPrice", "AccountCode", "AccountMarket" })
                    Assert.Null(window.FindControl<Control>(removed));
                Assert.False(window.FindControl<Button>("AccountSecondary")!.IsVisible);
                Capture(window, "login-" + theme.Id);
                window.Width = 640; window.Height = 560; Layout();
                AssertInside(window, window.FindControl<Button>("AccountQuit")!);
                var scroll = window.FindControl<ScrollViewer>("AccountFormScroll")!;
                Assert.True(scroll.Extent.Width <= scroll.Viewport.Width + 1);
                scroll.ScrollToEnd(); Layout();
                AssertInside(window, window.FindControl<Button>("AccountPrimary")!);
                Capture(window, "minimum-" + theme.Id);
                window.Close();
            }
        }
        finally { DesignSystem.ApplyTheme(previous); }
    }

    [AvaloniaFact]
    public async Task SignInClosesTheAccountScreenWithoutASeparateOpenButton()
    {
        var window = new AccountWindow(new(AccountScreenContent.Load(), new FakeAccountService()), requiresSignIn: true);
        window.Show(); Layout();
        Assert.Null(window.FindControl<Button>("AccountOpenApp"));
        window.FindControl<Button>("AccountPrimary")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        for (var i = 0; i < 100 && window.IsVisible; i++)
        {
            Layout();
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
        Assert.True(window.Model.SignedIn);
        Assert.False(window.IsVisible);
    }

    [AvaloniaFact]
    public void RequiredSignInCannotBeDismissedBeforeLogin()
    {
        var allowed = false;
        var window = new AccountWindow(new(AccountScreenContent.Load(), new FakeAccountService()), requiresSignIn: true, allowClose: () => allowed);
        window.Show(); Layout();
        window.Close(); Layout(); Assert.True(window.IsVisible);
        allowed = true; window.Close(); Layout(); Assert.False(window.IsVisible);
    }

    [AvaloniaFact]
    public async Task QuitButtonRequestsTheHostActionWithoutClosingWhenItIsCancelled()
    {
        var requests = 0;
        var window = new AccountWindow(new(AccountScreenContent.Load(), new FakeAccountService()), () =>
        {
            requests++;
            return Task.CompletedTask;
        });
        window.Show(); Layout();
        var quit = window.FindControl<Button>("AccountQuit")!;
        Assert.Equal(window.Model.Copy.QuitButton, quit.Content);
        Assert.Contains("danger", quit.Classes);
        quit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Task.Yield(); Layout();
        Assert.Equal(1, requests);
        Assert.True(window.IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void UnconfiguredSignInHasAnErrorAndStillAllowsQuitting()
    {
        var service = new FakeAccountService { CanSignIn = false };
        var window = new AccountWindow(new(AccountScreenContent.Load(), service)); window.Show(); Layout();
        Assert.False(window.FindControl<Button>("AccountPrimary")!.IsEnabled);
        Assert.True(window.FindControl<Button>("AccountQuit")!.IsEnabled);
        Assert.Null(window.FindControl<Button>("AccountOpenApp"));
        Assert.Equal(window.Model.Copy.SignInUnavailable, window.FindControl<TextBlock>("AccountStatus")!.Text);
        window.Close(); Assert.True(service.Disposed);
    }
    private static void Layout() { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }
    private static void AssertInside(Window window, Control control)
    {
        var origin = control.TranslatePoint(default, window)!.Value;
        Assert.True(origin.X >= 0 && origin.Y >= 0 && origin.X + control.Bounds.Width <= window.ClientSize.Width + 1
            && origin.Y + control.Bounds.Height <= window.ClientSize.Height + 1, control.Name);
    }
    private static void Capture(Window window, string name)
    {
        var path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../artifacts/verification/account-entry"));
        Directory.CreateDirectory(path);
        using var frame = window.CaptureRenderedFrame(); Assert.NotNull(frame);
        frame.Save(Path.Combine(path, name + ".png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
    }
}

public class AccountLoopbackTests
{
    [Fact]
    public async Task OnlyExactLocalCallbackIsAcceptedAndNothingSecretIsEchoed()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var callback = new AccountLoopbackCallback(0, "Return to app");
        var receiving = callback.ReceiveAsync(deadline.Token);
        using var http = new HttpClient();
        var wrong = await http.GetAsync(new Uri(callback.RedirectUri, "/favicon.ico"), deadline.Token);
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.Equal("text/plain", wrong.Content.Headers.ContentType!.MediaType);
        Assert.False(receiving.IsCompleted);
        var response = await http.GetAsync(callback.RedirectUri + "?code=private-code", deadline.Token);
        var page = await response.Content.ReadAsStringAsync(deadline.Token);
        Assert.Equal("text/html", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal("utf-8", response.Content.Headers.ContentType.CharSet);
        Assert.Contains("<h1 id=\"return-message\">Return to app</h1>", page);
        Assert.DoesNotContain("private-code", page);
        Assert.Equal(Encoding.UTF8.GetByteCount(page), response.Content.Headers.ContentLength);
        Assert.Equal(AccountBrowserReturnPage.ContentSecurityPolicy, response.Headers.GetValues("Content-Security-Policy").Single());
        Assert.True(response.Headers.CacheControl!.NoStore);
        Assert.Equal("?code=private-code", (await receiving).Query);
    }

    [Fact]
    public async Task CancelledBrowserCallbackReturnsToLoginAndDisposalReleasesPort()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var callback = new AccountLoopbackCallback(0, "Return to app");
        var port = callback.RedirectUri.Port;
        try
        {
            var receiving = callback.ReceiveAsync(deadline.Token);
            using var http = new HttpClient();
            using var response = await http.GetAsync(callback.RedirectUri, deadline.Token);
            Assert.Equal("text/html", response.Content.Headers.ContentType!.MediaType);
            Assert.Contains("Return to app", await response.Content.ReadAsStringAsync(deadline.Token));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => receiving);
        }
        finally { callback.Dispose(); }
        using var next = new AccountLoopbackCallback(port, "Return to app");
        using var cancel = new CancellationTokenSource(); var pending = next.ReceiveAsync(cancel.Token); cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
    }
}
