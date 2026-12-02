using System.Reflection;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Unfold.Core;
using Unfold.Desktop;

namespace Unfold.Tests;

[Collection("Timer settings")]
public class OsShutdownTests
{
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OsShutdownClosesVisibleOrHiddenSettingsWithAnUnsavedDraft(bool hidden)
    {
        using var scope = new Scope();
        await scope.Runtime.Start(false, true);
        var settings = Assert.IsType<SettingsWindow>(scope.Lifetime.MainWindow);
        settings.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "SettingsNavPacks")
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs(); PetLibraryTestNavigation.OpenBuilder(settings);
        settings.GetVisualDescendants().OfType<TextBox>().Single(input => input.Name == "CustomPetName").Text = "저장하지 않은 펫";
        if (hidden) settings.HideToTray();
        var closed = false;
        settings.Closed += (_, _) => closed = true;

        var request = await scope.RequestShutdown(true);

        Assert.False(request.Cancel);
        Assert.True(closed);
        Assert.Null(scope.Runtime.ActivePet);
        Assert.Empty(scope.Lifetime.Windows);
        Assert.Equal(1, scope.Exits);
    }

    private sealed class Scope : IDisposable
    {
        private readonly string? previous = Environment.GetEnvironmentVariable("UNFOLD_DATA_DIR");
        private readonly TempDirectory temp = new();
        public ClassicDesktopStyleApplicationLifetime Lifetime { get; } = new() { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        public AppRuntime Runtime { get; }
        public int Exits;
        public Scope()
        {
            Environment.SetEnvironmentVariable("UNFOLD_DATA_DIR", temp.Path);
            typeof(ClassicDesktopStyleApplicationLifetime).GetMethod("BeforeInit", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(Lifetime, null);
            Runtime = new(Lifetime);
            Lifetime.Exit += (_, _) => Exits++;
        }
        public async Task<ShutdownRequestedEventArgs> RequestShutdown(bool windowsSessionEnding)
        {
            var request = new ShutdownRequestedEventArgs();
            var handling = Runtime.HandleShutdownRequest(request, windowsSessionEnding);
            Assert.True(handling.IsCompletedSuccessfully);
            await handling;
            if (request.Cancel) return request;
            // Avalonia keeps the platform flag internal. Reproduce Win32's request, then
            // exercise the real lifetime/window-closing pipeline without ending the host OS.
            typeof(ShutdownRequestedEventArgs).GetProperty("IsOSShutdown", BindingFlags.NonPublic | BindingFlags.Instance)!
                .SetValue(request, windowsSessionEnding);
            typeof(ClassicDesktopStyleApplicationLifetime).GetMethod("OnShutdownRequested", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(Lifetime, [null, request]);
            return request;
        }
        public void Dispose()
        {
            Runtime.Dispose();
            if (Lifetime.Windows.Count > 0) Lifetime.Shutdown();
            Lifetime.Dispose();
            Environment.SetEnvironmentVariable("UNFOLD_DATA_DIR", previous);
            temp.Dispose();
        }
    }
}
