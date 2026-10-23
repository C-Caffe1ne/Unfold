using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Unfold.Core;
using Unfold.Desktop;

namespace Unfold.Tests;

[Collection("Timer settings")]
public class UiAuditRegressionTests
{
    private static T Find<T>(Control root, string name) where T : Control => root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
    private static void Layout(Window window) { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); }
    private static void Press(Control root, string name) => Find<Button>(root, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static void Choice(Window dialog, string label) => dialog.GetVisualDescendants().OfType<Button>()
        .Single(button => Equals(button.Content, label) || AutomationProperties.GetName(button) == label).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static async Task Until(Func<bool> predicate)
    {
        for (var i = 0; i < 300 && !predicate(); i++) { await Task.Delay(10, TestContext.Current.CancellationToken); Dispatcher.UIThread.RunJobs(); }
        Assert.True(predicate());
    }

    [AvaloniaFact]
    public async Task ReviewFollowsNewDayButPreservesPastBrowsingAndExportsVisiblePeriod()
    {
        var today = new DateOnly(2026, 9, 17); BreakReview? exported = null;
        var window = new BreakReviewWindow(new BreakHistory().Review, getToday: () => today,
            exportReview: review => { exported = review; return Task.FromResult<string?>("audit.csv"); });
        try
        {
            window.Show(); Layout(window); today = today.AddDays(1);
            Choice(window, "새로고침"); Assert.Equal(today, window.Review.EndDay);
            Choice(window, "이전 7일"); var past = window.Review.EndDay;
            today = today.AddDays(1); Choice(window, "새로고침"); Assert.Equal(past, window.Review.EndDay);
            Choice(window, "CSV 내보내기"); await Until(() => exported is not null); Assert.Equal(past, exported!.EndDay);
            Choice(window, "다음 7일"); Choice(window, "다음 7일"); Assert.Equal(today, window.Review.EndDay);
            Assert.False(Find<Button>(window, "ReviewNext").IsEnabled);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task PetDraftProtectsCancelFailedSaveAndSuccessfulSaveThenTracksEdits()
    {
        using var data = new DataScope();
        using var temp = new TempDirectory(); string? output = null;
        var owner = new Window { Width = 860, Height = 680 };
        using var view = new CustomPetView(owner, _ => Task.CompletedTask,
            chooseMedia: () => Task.FromResult<string?>(CustomPetDraftTests.Fixture()), chooseOutput: () => Task.FromResult(output), showHeader: false);
        owner.Content = view; owner.Show(); Layout(owner);
        try
        {
            Assert.False(view.HasUnsavedChanges);
            Find<TextBox>(owner, "CustomPetName").Text = "새 친구";
            var incomplete = view.CanCloseDraft(); Layout(owner); Choice(Assert.Single(owner.OwnedWindows), "계속 작성");
            Assert.False(await incomplete); Assert.True(view.HasUnsavedChanges);
            Press(owner, "CustomPetFile_idle"); await Until(() => !view.IsBusy); Assert.True(view.HasUnsavedChanges);
            var cancel = view.CanCloseDraft(); Layout(owner);
            var dialog = Assert.Single(owner.OwnedWindows);
            Assert.True(dialog.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, "취소")).IsFocused);
            dialog.Close(); Assert.False(await cancel); Assert.True(view.HasUnsavedChanges);
            var saveCancelled = view.CanCloseDraft(); Layout(owner); Choice(Assert.Single(owner.OwnedWindows), "저장하고 종료");
            Assert.False(await saveCancelled); Assert.True(view.HasUnsavedChanges);
            output = temp.Path; // A directory cannot be replaced by the output archive.
            var failed = view.CanCloseDraft(); Layout(owner); Choice(Assert.Single(owner.OwnedWindows), "저장하고 종료");
            Assert.False(await failed); Assert.True(view.HasUnsavedChanges);
            output = Path.Combine(temp.Path, "friend.unfoldpet");
            var saved = view.CanCloseDraft(); Layout(owner); Choice(Assert.Single(owner.OwnedWindows), "저장하고 종료");
            Assert.True(await saved); Assert.False(view.HasUnsavedChanges); Assert.True(File.Exists(output));
            Assert.Equal("", Find<TextBox>(owner, "CustomPetName").Text);
            Assert.True(await view.CanCloseDraft()); Assert.Empty(owner.OwnedWindows);
            Find<TextBox>(owner, "CustomPetName").Text = "다른 이름"; Assert.True(view.HasUnsavedChanges);
            Find<TextBox>(owner, "CustomPetName").Text = ""; Assert.False(view.HasUnsavedChanges);
            Press(owner, "CustomPetFile_idle"); await Until(() => !view.IsBusy); Assert.True(view.HasUnsavedChanges);
            var discard = view.CanCloseDraft(); Layout(owner); Choice(Assert.Single(owner.OwnedWindows), "버리기"); Assert.True(await discard);
        }
        finally { foreach (var dialog in owner.OwnedWindows.ToArray()) dialog.Close(); owner.Close(); }
    }

    [AvaloniaFact]
    public async Task RemovingAnotherActionKeepsTheCurrentPreview()
    {
        using var data = new DataScope();
        var owner = new Window { Width = 860, Height = 680 };
        using var view = new CustomPetView(owner, _ => Task.CompletedTask,
            chooseMedia: () => Task.FromResult<string?>(CustomPetDraftTests.Fixture()), showHeader: false);
        owner.Content = view; owner.Show(); Layout(owner);
        try
        {
            Press(owner, "CustomPetFile_idle"); await Until(() => !view.IsBusy);
            Press(owner, "CustomPetFile_stretch"); await Until(() => !view.IsBusy);
            Assert.DoesNotContain(owner.GetVisualDescendants().OfType<TextBlock>(), text => text.Name == "CustomPetPreviewHint");
            Assert.Equal("stretch", Find<ComboBox>(owner, "CustomPetSelectedAction").SelectedItem);
            Press(owner, "CustomPetRemove_idle");
            Assert.Equal("stretch", Find<ComboBox>(owner, "CustomPetSelectedAction").SelectedItem);
            Press(owner, "CustomPetRemove_stretch");
        }
        finally { owner.Close(); }
    }

    [AvaloniaFact]
    public void MinimumBuilderShowsFirstFileButtonWithoutHorizontalScroll()
    {
        using var scope = new SettingsScope(); var window = scope.Window;
        window.Width = 860; window.Height = 680;
        Press(window, "SettingsNavPacks"); PetLibraryTestNavigation.OpenBuilder(window); Layout(window); Layout(window);
        var scroll = Find<ScrollViewer>(window, "PageBodyScroll");
        var add = Find<Button>(window, "CustomPetFile_idle");
        var point = add.TranslatePoint(default, scroll)!.Value;
        Assert.InRange(point.Y, 0, scroll.Viewport.Height - add.Bounds.Height);
        Assert.True(scroll.Extent.Width <= scroll.Viewport.Width + 1);
        var disabled = Find<Button>(window, "CustomPetRemove_idle");
        Assert.False(disabled.IsEnabled);
        Assert.Equal(DesignSystem.DisabledText, Assert.IsType<PathIcon>(disabled.Content).Foreground);
    }

    [AvaloniaFact]
    public void HomeDistinguishesInvitationAndRestingAndAutoSavesWithoutFeedbackNoise()
    {
        using var scope = new SettingsScope(); var window = scope.Window;
        scope.Runtime.Reminder.Invite(new(BreakRoutines.All[0], "default-cat"));
        scope.Runtime.TogglePause();
        Assert.StartsWith("휴식 대기 중", Find<TextBlock>(window, "TimerStateText").Text);
        scope.Runtime.StartBreak(); Assert.StartsWith("휴식 중", Find<TextBlock>(window, "TimerStateText").Text);
        scope.Runtime.Stop();
        var interval = Find<NumericUpDown>(window, "ReminderInterval"); interval.Value = 61;
        Assert.False(Find<TextBlock>(window, "HomeTimingStatus").IsVisible);
        Dispatcher.UIThread.RunJobs(); Assert.Equal(61, scope.Runtime.Settings.IntervalMinutes);
        interval.Value = 62; Dispatcher.UIThread.RunJobs();
        Assert.False(Find<TextBlock>(window, "HomeTimingStatus").IsVisible);
        Press(window, "TimerToggle"); Assert.Equal(62, interval.Value);
        Assert.Equal(62, scope.Runtime.Settings.IntervalMinutes);
        Assert.False(Find<TextBlock>(window, "HomeTimingStatus").IsVisible);
    }

    [AvaloniaFact]
    public void PrimaryTabsDoNotShowFeatureExplanationCopy()
    {
        using var scope = new SettingsScope(); var window = scope.Window;
        var removed = new HashSet<string>
        {
            "첫 휴식은 언제든 괜찮아요.", "완료한 휴식은 이 기기에만 저장돼요.",
            "입력이 없을 때 작업 타이머를 멈춰요.", "알림을 미룬 뒤 다시 기다릴 시간이에요.",
            "변경한 항목은 바로 적용돼요.", "기다리지 않고 펫 알림 상태를 확인해요.",
            "미리보기 전용 · 실제 타이머, 기록, 다시 알림은 바뀌지 않아요.",
            "직접 완료한 휴식이에요. 실제 시간이 없는 구형 기록은 당시 목표 시간을 합산해요.",
            "완료 당시 기기의 날짜를 기준으로 표시해요. 내보내기에는 이 7일만 포함돼요.",
            "펫 팩을 열어 모습을 확인해 보세요.\n.unfoldpet",
            "아래 행동 카드에 파일을 넣으면 이곳에서 확인할 수 있어요.",
            "카드를 눌러 미리보기"
        };
        void AssertRemoved() => Assert.DoesNotContain(window.GetVisualDescendants().OfType<TextBlock>(),
            text => removed.Contains(text.Text ?? ""));

        Layout(window); AssertRemoved();
        Press(window, "SettingsNavSettings"); Layout(window); AssertRemoved();
        Press(window, "SettingsNavReview"); Layout(window); AssertRemoved();
        Press(window, "SettingsNavPacks"); PetLibraryTestNavigation.OpenBuilder(window); Layout(window); AssertRemoved();
        Layout(window); AssertRemoved();
    }

    [AvaloniaFact]
    public async Task SoundsApplyAfterImportAndPreviewCancelsPreviousPlayback()
    {
        using var scope = new SettingsScope(); var window = scope.Window;
        var path = Path.Combine(scope.Root, "내 알림.wav"); File.WriteAllBytes(path, ReminderSounds.Default(ReminderSound.Due));
        window.ChooseSoundFile = _ => Task.FromResult<string?>(path);
        var tokens = new List<CancellationToken>();
        window.PlaySoundPreview = (_, _, token) => { tokens.Add(token); return Task.Delay(Timeout.Infinite, token); };
        Press(window, "SettingsNavSettings"); Layout(window);
        Press(window, "ImportDueSound"); await Until(() => Find<Button>(window, "ImportDueSound").IsEnabled);
        Assert.NotNull(scope.Runtime.Settings.ReminderSoundId);
        Assert.Equal("내 알림.wav", Find<TextBlock>(window, "DueSoundName").Text);
        Assert.False(Find<TextBlock>(window, "PreferencesStatus").IsVisible);
        Press(window, "PreviewDueSound"); Assert.True(Assert.IsType<SoundPreviewIcon>(Find<Button>(window, "PreviewDueSound").Content).IsPlaying);
        Press(window, "PreviewCompletionSound"); Assert.True(tokens[0].IsCancellationRequested); Assert.False(tokens[1].IsCancellationRequested);
        Assert.False(Assert.IsType<SoundPreviewIcon>(Find<Button>(window, "PreviewDueSound").Content).IsPlaying);
        Assert.True(Assert.IsType<SoundPreviewIcon>(Find<Button>(window, "PreviewCompletionSound").Content).IsPlaying);
        Assert.NotNull(scope.Runtime.Settings.ReminderSoundId);
        Assert.Equal("내 알림.wav", AppSettings.Load(Path.Combine(scope.Root, "settings.json")).ReminderSoundName);
        Press(window, "ResetDueSound"); Assert.Null(scope.Runtime.Settings.ReminderSoundId); Assert.True(tokens[1].IsCancellationRequested);
        Assert.Null(scope.Runtime.Settings.ReminderSoundId);
        window.PlaySoundPreview = (_, _, _) => throw new IOException("device unavailable");
        Press(window, "PreviewDueSound"); Assert.Equal(DesignSystem.Error, Find<TextBlock>(window, "PreferencesStatus").Foreground);
        window.PlaySoundPreview = (_, _, token) => { tokens.Add(token); return Task.Delay(Timeout.Infinite, token); };
        Press(window, "PreviewDueSound"); Press(window, "SettingsNavTimer"); Assert.True(tokens[^1].IsCancellationRequested);
    }

    [AvaloniaFact]
    public void KeyboardFocusUsesFieldLabelAndLeavesInputBorderUnchanged()
    {
        var number = new NumericUpDown { Value = 5 }; var combo = new ComboBox { ItemsSource = new[] { "하나" }, SelectedIndex = 0 };
        var numericField = Ui.Field("분", number); var choiceField = Ui.Field("동작", combo);
        var window = new Window { Width = 360, Height = 300, Content = Ui.Column(numericField, choiceField) };
        try
        {
            window.Show(); Layout(window);
            var border = number.BorderBrush;
            number.GetVisualDescendants().OfType<TextBox>().Single().Focus(NavigationMethod.Tab);
            Assert.Equal("분 · 선택", ((TextBlock)numericField.Children[0]).Text); Assert.Equal(border, number.BorderBrush);
            combo.Focus(NavigationMethod.Tab); Assert.Equal("분", ((TextBlock)numericField.Children[0]).Text);
            Assert.Equal("동작 · 선택", ((TextBlock)choiceField.Children[0]).Text);
            number.Focus(NavigationMethod.Pointer); Assert.Equal("동작", ((TextBlock)choiceField.Children[0]).Text);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task LeavingPetManagementWithChangesAsksAndLeavesOnlyOnceTheDraftIsResolved()
    {
        using var scope = new SettingsScope(); var window = scope.Window;
        Press(window, "SettingsNavPacks"); PetLibraryTestNavigation.OpenBuilder(window); Layout(window);
        Find<TextBox>(window, "CustomPetName").Text = "작성 중인 친구";
        Press(window, "SettingsNavTimer"); Layout(window);
        var prompt = Assert.Single(window.OwnedWindows);
        Assert.Equal(["계속 작성", "버리기", "취소"], prompt.GetVisualDescendants().OfType<Button>().Select(b => b.Content as string).OfType<string>());
        Choice(prompt, "취소"); await Until(() => window.OwnedWindows.Count == 0);
        Assert.Equal("작성 중인 친구", Find<TextBox>(window, "CustomPetName").Text);
        Assert.Contains("선택됨", AutomationProperties.GetName(Find<Button>(window, "SettingsNavPacks")));
        Press(window, "SettingsNavReview"); Layout(window);
        Choice(Assert.Single(window.OwnedWindows), "버리기");
        await Until(() => AutomationProperties.GetName(Find<Button>(window, "SettingsNavReview"))?.Contains("선택됨") == true);
        Press(window, "SettingsNavPacks"); Layout(window);
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<TextBox>(), text => text.Name == "CustomPetName");
        Assert.True(Find<TextBox>(window, "PetLibrarySearch").IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void LeavingAnUnchangedEditorResetsPetManagementToTheLibrary()
    {
        using var scope = new SettingsScope(); var window = scope.Window;
        Press(window, "SettingsNavPacks"); PetLibraryTestNavigation.OpenBuilder(window); Layout(window);
        Assert.True(Find<TextBox>(window, "CustomPetName").IsEffectivelyVisible);
        Press(window, "SettingsNavTimer"); Layout(window);
        Assert.Empty(window.OwnedWindows);
        Assert.Contains("선택됨", AutomationProperties.GetName(Find<Button>(window, "SettingsNavTimer")));
        Press(window, "SettingsNavPacks"); Layout(window);
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<TextBox>(), text => text.Name == "CustomPetName");
        Assert.True(Find<TextBox>(window, "PetLibrarySearch").IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public async Task LeavingWithASaveableDraftOffersToSaveIt()
    {
        using var temp = new TempDirectory(); var output = Path.Combine(temp.Path, "friend.unfoldpet");
        var owner = new Window { Width = 860, Height = 680 };
        using var view = new CustomPetView(owner, _ => Task.CompletedTask,
            chooseMedia: () => Task.FromResult<string?>(CustomPetDraftTests.Fixture()), chooseOutput: () => Task.FromResult<string?>(output), showHeader: false);
        owner.Content = view; owner.Show(); Layout(owner);
        try
        {
            Find<TextBox>(owner, "CustomPetName").Text = "새 친구";
            Press(owner, "CustomPetFile_idle"); await Until(() => !view.IsBusy);
            var leaving = view.CanCloseDraft(leaving: true); Layout(owner);
            var prompt = Assert.Single(owner.OwnedWindows);
            Assert.Equal(["저장", "버리기", "취소"], prompt.GetVisualDescendants().OfType<Button>().Select(b => b.Content as string).OfType<string>());
            Assert.Contains(prompt.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == L.T("저장하지 않고 나가면 작성 중인 이름과 행동 배정이 사라져요."));
            Choice(prompt, "저장");
            Assert.True(await leaving); Assert.False(view.HasUnsavedChanges); Assert.True(File.Exists(output));
        }
        finally { foreach (var dialog in owner.OwnedWindows.ToArray()) dialog.Close(); owner.Close(); }
    }

    [AvaloniaFact]
    public void TabNavigationExposesSelectionAndMovesFocusToPageContent()
    {
        using var scope = new SettingsScope(); var window = scope.Window;
        var settingsNav = Find<Button>(window, "SettingsNavSettings"); settingsNav.Focus(NavigationMethod.Tab);
        Press(window, "SettingsNavSettings"); Layout(window);
        Assert.Contains("선택됨", AutomationProperties.GetName(settingsNav));
        Assert.True(Find<Slider>(window, "BubbleOpacityPercent").IsFocused);
        Press(window, "SettingsNavTimer"); Layout(window);
        Assert.DoesNotContain("선택됨", AutomationProperties.GetName(settingsNav));
        Assert.True(Find<Button>(window, "TimerToggle").IsFocused);
    }

    [AvaloniaTheory]
    [InlineData(640, 560, false)]
    [InlineData(1120, 800, false)]
    [InlineData(640, 560, true)]
    [InlineData(1120, 800, true)]
    public async Task KeyboardPetNavigationFocusesTheVisibleEditorAndReturnsToTheSidebar(double width, double height, bool glb)
    {
        using var scope = new SettingsScope(); var window = scope.Window;
        window.Width = width; window.Height = height; Layout(window);
        var nav = Find<Button>(window, "SettingsNavPacks");
        void EnterPetPage()
        {
            nav.Focus(NavigationMethod.Tab);
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            Layout(window); Layout(window);
        }
        EnterPetPage(); PetLibraryTestNavigation.OpenBuilder(window);
        if (glb)
        {
            var path = Path.Combine(scope.Root, "focus.glb"); File.WriteAllBytes(path, GlbTests.Fixture(morph: true));
            await window.GetVisualDescendants().OfType<PetBuilderView>().Single().OpenPath(path);
            Layout(window);
        }
        var scroll = Find<ScrollViewer>(window, "PageBodyScroll"); scroll.ScrollToEnd(); Layout(window);
        // Leaving closes the editor, so re-enter the open editor through its sidebar entry.
        EnterPetPage();
        var name = Find<TextBox>(window, glb ? "GlbPetName" : "CustomPetName");
        Assert.True(name.IsFocused); Assert.True(name.IsEnabled); Assert.True(name.IsEffectivelyVisible);
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<TextBox>(), text => text.Name == (glb ? "CustomPetName" : "GlbPetName"));
        Assert.Contains("선택됨", AutomationProperties.GetName(nav));
        var origin = name.TranslatePoint(default, scroll)!.Value;
        Assert.InRange(origin.Y, 0, scroll.Viewport.Height - name.Bounds.Height);
        Assert.True(scroll.Extent.Width <= scroll.Viewport.Width + 1);
        // Move backward through the real tab order rather than synthesizing a sidebar click.
        for (var i = 0; i < 6 && window.FocusManager!.GetFocusedElement() is Control focused &&
            !focused.GetVisualAncestors().Any(control => control.Name == "SettingsNavigationRail"); i++)
        {
            window.KeyPress(Key.Tab, RawInputModifiers.Shift, PhysicalKey.Tab, null);
            window.KeyRelease(Key.Tab, RawInputModifiers.Shift, PhysicalKey.Tab, null);
            Layout(window);
        }
        var returned = Assert.IsAssignableFrom<Control>(window.FocusManager!.GetFocusedElement());
        Assert.Contains(returned.GetVisualAncestors(), control => control.Name == "SettingsNavigationRail");
    }

    [Fact]
    public void CompactBubblesKeepPetAndBubbleInsideEveryDirection()
    {
        foreach (var direction in Enum.GetValues<BubbleDirection>())
        foreach (var height in new[] { DesignSystem.SpeechAdvanceHeight, DesignSystem.SpeechInvitationHeight,
            DesignSystem.SpeechRestingHeight, DesignSystem.SpeechCompletedHeight })
        foreach (var percent in new[] { 50, 100, 150 })
        {
            var petSize = DesignSystem.PetBaseSize * percent / 100d;
            var layout = PetBubbleLayout.Create(direction, true, height, petSize);
            Assert.True(layout.Pet.X >= 0 && layout.Pet.Y >= 0 && layout.Pet.X + petSize <= layout.Size.Width && layout.Pet.Y + petSize <= layout.Size.Height);
            Assert.True(layout.Bubble.X >= 0 && layout.Bubble.Y >= 0 && layout.Bubble.X + DesignSystem.SpeechBubbleWidth <= layout.Size.Width && layout.Bubble.Y + height <= layout.Size.Height);
        }
    }

    [Fact]
    public void BundledStretchUsesTransparentFramesAtTheSameCanvasSizeAsIdle()
    {
        var pet = CharacterLibrary.LoadPackage(Path.Combine(AppContext.BaseDirectory, "Assets", "Characters", "default-cat"));
        var idle = pet.LoadAnimation("idle"); var stretch = pet.LoadAnimation("stretch");
        Assert.All(stretch, frame =>
        {
            Assert.Equal(idle[0].Image.Width, frame.Image.Width); Assert.Equal(idle[0].Image.Height, frame.Image.Height);
            Assert.Equal(0u, frame.Image.Pixels[0] >> 24);
            Assert.InRange(frame.Image.Pixels.Count(p => p >> 24 != 0) / (double)frame.Image.Pixels.Length, .1, .85);
        });
    }

    [Fact]
    public void SoundPreviewRequiresAnExistingValidImportAndHasBoundedDuration()
    {
        using var temp = new TempDirectory(); var sounds = new ReminderSounds(temp.Path);
        Assert.Throws<FileNotFoundException>(() => sounds.Resolve(ReminderSound.Due, new string('a', 64), strict: true));
        Assert.InRange(ReminderSounds.Duration(ReminderSounds.Default(ReminderSound.Due)).TotalSeconds, .3, .4);
    }

    private sealed class DataScope : IDisposable
    {
        private readonly TempDirectory temp = new();
        private readonly string? previous = Environment.GetEnvironmentVariable("UNFOLD_DATA_DIR");
        public DataScope() => Environment.SetEnvironmentVariable("UNFOLD_DATA_DIR", temp.Path);
        public void Dispose() { Environment.SetEnvironmentVariable("UNFOLD_DATA_DIR", previous); temp.Dispose(); }
    }

    private sealed class SettingsScope : IDisposable
    {
        private readonly TempDirectory temp = new();
        private readonly string? previous = Environment.GetEnvironmentVariable("UNFOLD_DATA_DIR");
        private readonly ClassicDesktopStyleApplicationLifetime lifetime = new();
        public string Root => temp.Path;
        public AppRuntime Runtime { get; }
        public SettingsWindow Window { get; }
        public SettingsScope()
        {
            Environment.SetEnvironmentVariable("UNFOLD_DATA_DIR", Root);
            Runtime = new(lifetime); Window = new(Runtime); Window.Show(); Layout(Window);
        }
        public void Dispose()
        {
            foreach (var dialog in Window.OwnedWindows.ToArray()) dialog.Close();
            Window.HideToTray(); Window.Dispose(); Runtime.Dispose(); lifetime.Dispose();
            Environment.SetEnvironmentVariable("UNFOLD_DATA_DIR", previous); temp.Dispose();
        }
    }
}
