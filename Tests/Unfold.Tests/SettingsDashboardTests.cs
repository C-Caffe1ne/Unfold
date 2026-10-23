using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Unfold.Core;
using Unfold.Desktop;

namespace Unfold.Tests;

[Collection("Timer settings")]
public class SettingsDashboardTests
{
    private static T Find<T>(Window window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(control => control.Name == name);
    private static void Choice(Window dialog, string text) => dialog.GetVisualDescendants().OfType<Button>()
        .Single(button => Equals(button.Content, text)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static void Click(Window window, string name) => Find<Button>(window, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static void AssertNoTabPageHeader(Window window)
    {
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<Control>(), control => control.Name == "PageHeader");
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<TextBlock>(), text =>
            (text.Text ?? "").StartsWith("UNFOLD /", StringComparison.Ordinal) || text.Text is
                "잠깐의 여유를 만들어 보세요." or "알림과 타이머를 설정하세요." or
                "나를 위해 만든 여유." or "새로운 친구를 만나 보세요." or
                "나만의 펫을 만들어 보세요." or "나의 페이스대로");
    }

    [AvaloniaFact]
    public void DashboardKeepsThePetAndTimerVisibleWhileOnlyDetailsScroll()
    {
        using var scope = new Scope(); var window = scope.Window;
        AssertNoTabPageHeader(window);
        foreach (var size in new[] { new Size(1120, 800), new Size(860, 680), new Size(1440, 960) })
        {
            window.Width = size.Width; window.Height = size.Height;
            Find<ScrollViewer>(window, "SettingsDetailsScroll").ScrollToHome();
            Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
            foreach (var name in new[] { "SettingsCompanionCard", "SettingsTimerCard", "SettingsHomeTimingCard", "ReminderInterval", "BreakDurationMinutes", "TimerToggle", "TimerStop", "SettingsQuit" })
            {
                var control = Find<Control>(window, name);
                var origin = control.TranslatePoint(default, window)!.Value;
                Assert.True(control.Bounds.Width > 0 && control.Bounds.Height > 0);
                Assert.True(origin.X >= 0 && origin.X + control.Bounds.Width <= window.ClientSize.Width + 1, name);
                Assert.True(origin.Y >= 0 && origin.Y + control.Bounds.Height <= window.ClientSize.Height + 1, name);
            }
            var hero = Find<Border>(window, "SettingsCompanionCard"); var timer = Find<Border>(window, "SettingsTimerCard");
            Assert.Equal(DesignSystem.HomeTimerHeight, timer.Bounds.Height);
            Assert.Equal(20, hero.Bounds.Top - timer.Bounds.Bottom);
            Assert.Equal(timer.TranslatePoint(default, window)!.Value.Y,
                Find<Border>(window, "SettingsHomeTimingCard").TranslatePoint(default, window)!.Value.Y);
            var main = Find<Grid>(window, "SettingsMain");
            Assert.Same(timer, main.Children[0]); Assert.Same(hero, main.Children[1]);
            Assert.DoesNotContain(window.GetVisualDescendants().OfType<TextBlock>(), text => text.Name == "TimerStateDetail");
            foreach (var name in new[] { "ReminderInterval", "BreakDurationMinutes" })
                Assert.Equal(new Size(160, 40), Find<NumericUpDown>(window, name).Bounds.Size);
            var scroll = Find<ScrollViewer>(window, "SettingsDetailsScroll");
            Assert.True(scroll.Extent.Width <= scroll.Viewport.Width + 1);
            // Scroll to the final card without moving the timer out of reach.
            scroll.ScrollToEnd(); Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
            var review = Find<Button>(window, "SettingsOpenReview");
            var reviewPosition = review.TranslatePoint(default, window)!.Value;
            Assert.True(reviewPosition.Y + review.Bounds.Height <= window.ClientSize.Height + 1);
        }
    }

    [AvaloniaTheory]
    [InlineData(AppLanguage.Korean, 0)]
    [InlineData(AppLanguage.Korean, 32)]
    [InlineData(AppLanguage.English, 0)]
    [InlineData(AppLanguage.English, 32)]
    [InlineData(AppLanguage.Japanese, 0)]
    [InlineData(AppLanguage.Japanese, 32)]
    [InlineData(AppLanguage.ChineseSimplified, 0)]
    [InlineData(AppLanguage.ChineseSimplified, 32)]
    public void MinimumWindowKeepsEveryPetScaleVisibleWithoutPreviewScroll(AppLanguage language, int titleBarInset)
    {
        using var scope = new Scope(language); var window = scope.Window;
        var scroll = Find<ScrollViewer>(window, "CompanionPreviewScroll");
        var stage = Find<Grid>(window, "CompanionPreviewStage");
        var slider = Find<Slider>(window, "PetScale");
        // Headless has no native title bar. Reserve its space explicitly as well.
        Find<Border>(window, "SettingsFrame").Margin = new Thickness(0, titleBarInset, 0, 0);
        foreach (var theme in Enum.GetValues<AppTheme>())
        {
            scope.Runtime.SetTheme(theme);
            foreach (var size in new[] { new Size(window.MinWidth, window.MinHeight),
                new Size(window.MinWidth - 100, window.MinHeight - 100), new Size(1120, window.MinHeight), new Size(1440, 960) })
            {
                window.Width = size.Width; window.Height = size.Height;
                foreach (var scale in new[] { 50, 100, 150 })
                {
                    slider.Value = scale; Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
                    var context = $"{language}/{theme}, title={titleBarInset}, requested={size}, actual={window.ClientSize}, scale={scale}, extent={scroll.Extent}, viewport={scroll.Viewport}";
                    Assert.True(window.ClientSize.Width >= window.MinWidth && window.ClientSize.Height >= window.MinHeight, context);
                    Assert.True(scroll.Extent.Width <= scroll.Viewport.Width + 1 && scroll.Extent.Height <= scroll.Viewport.Height + 1, context);
                    var at = stage.TranslatePoint(default, scroll)!.Value;
                    Assert.True(at.X >= 0 && at.Y >= 0 && at.X + stage.Bounds.Width <= scroll.Bounds.Width + 1 &&
                        at.Y + stage.Bounds.Height <= scroll.Bounds.Height + 1, context);
                    var dashboard = Find<ScrollViewer>(window, "SettingsDashboardScroll");
                    Assert.True(dashboard.Extent.Height <= dashboard.Viewport.Height + 1, context);
                }
            }
        }
    }

    [AvaloniaFact]
    public void PetScaleSitsAboveThePickerAndPersistsWithoutLegendLabels()
    {
        using var scope = new Scope(); var window = scope.Window;
        var card = Find<Border>(window, "SettingsCompanionCard");
        var slider = Find<Slider>(window, "PetScale");
        var picker = Find<ComboBox>(window, "CharacterPicker");
        var value = Find<TextBlock>(window, "PetScaleValue");
        var label = Find<TextBlock>(window, "PetScaleLabel");
        window.UpdateLayout();
        var labelOrigin = label.TranslatePoint(default, card)!.Value;
        var sliderOrigin = slider.TranslatePoint(default, card)!.Value;
        var valueOrigin = value.TranslatePoint(default, card)!.Value;
        var pickerOrigin = picker.TranslatePoint(default, card)!.Value;
        Assert.True(labelOrigin.Y + label.Bounds.Height <= sliderOrigin.Y);
        Assert.True(sliderOrigin.Y + slider.Bounds.Height <= valueOrigin.Y);
        Assert.True(sliderOrigin.Y + slider.Bounds.Height < pickerOrigin.Y);
        Assert.Equal(50, slider.Minimum); Assert.Equal(150, slider.Maximum);
        Assert.Equal(10, slider.TickFrequency); Assert.True(slider.IsSnapToTickEnabled);
        Assert.DoesNotContain(card.GetVisualDescendants().OfType<TextBlock>(), text => text.Text is "축소" or "기본" or "확대");

        var host = Find<Control>(window, "CompanionPreview");
        var stage = Find<Grid>(window, "CompanionPreviewStage");
        var previewScroll = Find<ScrollViewer>(window, "CompanionPreviewScroll");
        Assert.Single(stage.Children); Assert.Same(host, stage.Children[0]);
        Assert.DoesNotContain(stage.Children, child => child is Avalonia.Controls.Shapes.Ellipse);
        foreach (var size in new[] { new Size(1120, 800), new Size(window.MinWidth, window.MinHeight) })
        {
            window.Width = size.Width; window.Height = size.Height;
            foreach (var scale in new[] { 50, 100, 150 })
            {
                slider.Value = scale; Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
                var actualSize = DesignSystem.PetBaseSize * scale / 100d;
                Assert.Equal(actualSize, host.Width); Assert.Equal(actualSize, host.Height);
                Assert.Equal(actualSize, stage.Width); Assert.Equal(actualSize, stage.Height);
                Assert.Equal($"{scale}%", value.Text);
                Assert.True(previewScroll.Extent.Width <= previewScroll.Viewport.Width + 1);
                Assert.True(previewScroll.Extent.Height <= previewScroll.Viewport.Height + 1,
                    $"Window={size}, scale={scale}, extent={previewScroll.Extent}, viewport={previewScroll.Viewport}");
            }
        }
        Assert.Equal("150%", value.Text); Assert.Equal(150, scope.Runtime.Settings.PetScalePercent);
        Assert.Equal(150, AppSettings.Load(Path.Combine(scope.Root, "settings.json")).PetScalePercent);
        Assert.True(card.TranslatePoint(default, window)!.Value.X + card.Bounds.Width <= window.ClientSize.Width + 1);
    }

    [AvaloniaFact]
    public void LongPetNameAndSaveFailureKeepHomeActionsInsideTheirCards()
    {
        using var scope = new Scope(); var window = scope.Window; scope.Runtime.Stop();
        window.Width = 860; window.Height = 680;
        var name = Find<TextBlock>(window, "CompanionName");
        name.Text = "오래 함께할 아주 긴 이름을 가진 나만의 새로운 고양이 친구";
        var interval = Find<NumericUpDown>(window, "ReminderInterval");
        var previousInterval = scope.Runtime.Clock.Interval;
        interval.Value = 75;
        var rest = Find<NumericUpDown>(window, "BreakDurationMinutes"); rest.Value = 4;
        // An actual failed save must keep the draft and the next action visible.
        var settingsFile = Path.Combine(scope.Root, "settings.json");
        if (File.Exists(settingsFile)) File.Delete(settingsFile);
        Directory.CreateDirectory(settingsFile);
        Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
        Assert.Contains("저장하지 못했어요", Find<TextBlock>(window, "HomeTimingStatus").Text);
        Assert.Equal(4, rest.Value); Assert.NotEqual(4, scope.Runtime.Settings.BreakDurationMinutes);
        Assert.Equal(75, interval.Value); Assert.Equal(previousInterval, scope.Runtime.Clock.Interval);
        Assert.NotEqual(75, scope.Runtime.Settings.IntervalMinutes);
        Assert.True(rest.IsEnabled);
        foreach (var pair in new[] { ("CharacterPicker", "SettingsCompanionCard"), ("PetScale", "SettingsCompanionCard"),
            ("HomeTimingStatus", "SettingsHomeTimingCard"), ("TimerStop", "SettingsTimerCard") })
        {
            var control = Find<Control>(window, pair.Item1); var card = Find<Border>(window, pair.Item2);
            var point = control.TranslatePoint(default, card)!.Value;
            Assert.True(point.X >= 0 && point.X + control.Bounds.Width <= card.Bounds.Width, pair.Item1);
            Assert.True(point.Y >= 0 && point.Y + control.Bounds.Height <= card.Bounds.Height, pair.Item1);
        }
        Assert.Equal(2, name.MaxLines);
        Assert.Equal(DesignSystem.HomeTimerHeight, Find<Border>(window, "SettingsTimerCard").Bounds.Height);
        Directory.Delete(settingsFile);
        rest.Value = 5; Dispatcher.UIThread.RunJobs();
        Assert.Equal(5, scope.Runtime.Settings.BreakDurationMinutes);
        Assert.Equal(5, AppSettings.Load(settingsFile).BreakDurationMinutes);
        Assert.Equal(75, AppSettings.Load(settingsFile).IntervalMinutes);
        Assert.Equal(TimeSpan.FromMinutes(75), scope.Runtime.Clock.Interval);
        Assert.False(Find<TextBlock>(window, "HomeTimingStatus").IsVisible);
    }

    [AvaloniaFact]
    public async Task HomeSeparatesAllSixTimerStateTitlesWithoutHelperCopy()
    {
        using var scope = new Scope(); var window = scope.Window;
        window.Width = 860; window.Height = 680;
        void AssertState(string title)
        {
            Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
            Assert.Equal(title, Find<TextBlock>(window, "TimerStateText").Text);
            var badge = Find<Border>(window, "TimerStateBadge"); var toggle = Find<Button>(window, "TimerToggle");
            var badgePoint = badge.TranslatePoint(default, window)!.Value;
            var togglePoint = toggle.TranslatePoint(default, window)!.Value;
            Assert.True(badgePoint.Y + badge.Bounds.Height < togglePoint.Y);
            var countdown = Find<AnimatedCountdown>(window, "TimerCountdown");
            Assert.True(badgePoint.Y + badge.Bounds.Height <= countdown.TranslatePoint(default, window)!.Value.Y);
            Assert.True(countdown.TranslatePoint(default, window)!.Value.Y + countdown.Bounds.Height <= togglePoint.Y);
            Assert.DoesNotContain(window.GetVisualDescendants().OfType<TextBlock>(), text => text.Name == "TimerStateDetail");
        }
        AssertState("진행 중");
        Click(window, "TimerToggle"); AssertState("일시정지");
        Click(window, "TimerStop"); AssertState("중지됨");
        Click(window, "TimerToggle");
        scope.Runtime.Clock.Start(TimeSpan.Zero);
        scope.Runtime.Clock.Tick(TimeSpan.FromSeconds(1), TimeSpan.FromMinutes(6), TimeSpan.FromMinutes(5));
        await scope.Runtime.UpdateSettings(scope.Runtime.Settings);
        AssertState("자리 비움");
        scope.Runtime.Reminder.Invite(new(BreakRoutines.All[0], "default-cat"));
        await scope.Runtime.UpdateSettings(scope.Runtime.Settings);
        AssertState("휴식 대기 중");
        scope.Runtime.StartBreak(); AssertState("휴식 중");
    }

    [AvaloniaFact]
    public async Task ResizingPreservesAutoSavedTimingAndCurrentSettings()
    {
        using var scope = new Scope(); var window = scope.Window;
        await scope.Runtime.UpdateSettings(scope.Runtime.Settings with { IdleMinutes = 3 });
        scope.Runtime.Stop(); Dispatcher.UIThread.RunJobs();
        var breakDuration = Find<NumericUpDown>(window, "BreakDurationMinutes"); breakDuration.Value = 3;
        window.Width = window.MinWidth; window.Height = window.MinHeight; Dispatcher.UIThread.RunJobs();
        Assert.Equal(3, breakDuration.Value);
        Assert.Equal(3, scope.Runtime.Settings.BreakDurationMinutes);
        Click(window, "SettingsNavSettings"); Dispatcher.UIThread.RunJobs();
        var idle = Find<NumericUpDown>(window, "ReminderIdle"); idle.Value = 12;
        var snooze = Find<NumericUpDown>(window, "SnoozeMinutes"); snooze.Value = 9;
        window.Width = window.MinWidth; window.Height = window.MinHeight; Dispatcher.UIThread.RunJobs();
        Assert.Equal(12, idle.Value); Assert.Equal(9, snooze.Value);
        window.Width = 1120; window.Height = 800; Dispatcher.UIThread.RunJobs();
        Assert.Equal(12, idle.Value); Assert.Equal(9, snooze.Value);
        Assert.Equal(12, scope.Runtime.Settings.IdleMinutes);
        Dispatcher.UIThread.RunJobs();
        var loaded = AppSettings.Load(Path.Combine(scope.Root, "settings.json"));
        Assert.Equal(12, loaded.IdleMinutes); Assert.Equal(9, loaded.SnoozeMinutes); Assert.Equal(3, loaded.BreakDurationMinutes);
    }

    [AvaloniaFact]
    public void PreferencesBodyUsesTheAvailableHeightWithoutSaveOrCancelActions()
    {
        using var scope = new Scope(); var window = scope.Window;
        Click(window, "SettingsNavSettings"); Dispatcher.UIThread.RunJobs();
        foreach (var size in new[] { new Size(1120, 800), new Size(860, 680), new Size(640, 560) })
        {
            window.Width = size.Width; window.Height = size.Height; Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
            var page = Find<Grid>(window, "SettingsPreferencesPage");
            var scroll = Find<ScrollViewer>(window, "SettingsPreferencesScroll");
            Assert.Equal(page.Bounds.Height, scroll.Bounds.Height);
            Assert.DoesNotContain(page.GetVisualDescendants().OfType<Button>(), button => button.Name is "SavePreferences" or "CancelPreferences");
            scroll.ScrollToEnd(); Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
            Assert.True(scroll.Extent.Width <= scroll.Viewport.Width + 1);
        }
    }

    [AvaloniaFact]
    public void HomeTimingCardKeepsBothInputsWithoutASaveAction()
    {
        using var scope = new Scope(); var window = scope.Window;
        window.UpdateLayout();
        var card = Find<Border>(window, "SettingsHomeTimingCard");
        Assert.DoesNotContain(card.GetVisualDescendants().OfType<Button>(), button => button.Name == "ApplyHomeTimingSettings");
        Assert.Contains(card.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "스트레칭 알림 간격 (분)");
        Assert.Contains(card.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "휴식 시간 (분)");
    }

    [AvaloniaFact]
    public void SidebarUsesInWindowTabsAndReturnsFocusToTheTimer()
    {
        using var scope = new Scope(); var window = scope.Window;
        var navigation = window.GetVisualDescendants().OfType<Button>()
            .Where(button => button.Name?.StartsWith("SettingsNav", StringComparison.Ordinal) == true).ToArray();
        Assert.Equal(4, navigation.Length);
        var railButtons = Find<Grid>(window, "SettingsNavigationRail").GetVisualDescendants().OfType<Button>().ToArray();
        Assert.Equal(new[] { "홈", "펫 관리", "기록", "테마", "설정", "종료" }, railButtons.Select(ToolTip.GetTip));
        var rail = Find<Grid>(window, "SettingsNavigationRail");
        var upper = Assert.IsType<StackPanel>(rail.Children.Single(child => Grid.GetRow(child) == 0));
        var lower = Assert.IsType<StackPanel>(rail.Children.Single(child => Grid.GetRow(child) == 1));
        Assert.Equal(new[] { "홈", "펫 관리", "기록", "테마" }, upper.Children.OfType<Button>().Select(ToolTip.GetTip));
        Assert.Equal(new[] { "설정", "종료" }, lower.Children.OfType<Button>().Select(ToolTip.GetTip));
        var theme = DesignSystem.CurrentTheme;
        try
        {
            foreach (var size in new[] { new Size(1120, 800), new Size(640, 560) })
            foreach (var palette in DesignSystem.Themes)
            {
                window.Width = size.Width; window.Height = size.Height; DesignSystem.ApplyTheme(palette.Id);
                Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
                Assert.True(upper.Bounds.Bottom <= lower.Bounds.Top + .5, "Navigation groups must not overlap.");
                foreach (var button in railButtons)
                {
                    var caption = button.GetVisualDescendants().OfType<TextBlock>().Single(c => c.Name == button.Name + "Label");
                    var icon = button.GetVisualDescendants().OfType<NavigationIcon>().Single();
                    Assert.Equal(ToolTip.GetTip(button), caption.Text);
                    Assert.True(caption.IsEffectivelyVisible);
                    Assert.True(caption.TextLayout.Width <= caption.Bounds.Width + .5, caption.Text);
                    Assert.True(caption.TranslatePoint(default, button)!.Value.Y >= icon.TranslatePoint(default, button)!.Value.Y + icon.Bounds.Height);
                    Assert.Equal(Assert.IsAssignableFrom<ISolidColorBrush>(icon.Foreground).Color,
                        Assert.IsAssignableFrom<ISolidColorBrush>(caption.Foreground).Color);
                    var origin = button.TranslatePoint(default, window)!.Value;
                    Assert.True(origin.X >= 0 && origin.X + button.Bounds.Width <= window.ClientSize.Width + .5);
                    Assert.True(origin.Y >= 0 && origin.Y + button.Bounds.Height <= window.ClientSize.Height + .5);
                }
            }
        }
        finally
        {
            DesignSystem.ApplyTheme(theme); window.Width = 1120; window.Height = 800;
            Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
        }
        foreach (var removed in new[] { "SettingsNavRoutines", "SettingsEditRoutine", "ApplyRoutineSettings", "SettingsOpenLibrary" })
            Assert.DoesNotContain(window.GetVisualDescendants().OfType<Control>(), control => control.Name == removed);
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<TabControl>(), control => control.Name == "PersonalizationTabs");
        Assert.Equal("화면에 펫 표시", Find<CheckBox>(window, "ShowPetOnDesktop").Content);
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<Control>(), control => control.Name == "LaunchAtLogin");

        Click(window, "SettingsNavReview"); Dispatcher.UIThread.RunJobs();
        Assert.Empty(window.OwnedWindows);
        Assert.Equal("ReviewStatus", Find<TextBlock>(window, "ReviewStatus").Name);
        AssertNoTabPageHeader(window);

        var settings = Find<Button>(window, "SettingsNavSettings");
        Assert.Equal("설정", AutomationProperties.GetName(settings));
        Click(window, "SettingsNavSettings"); Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
        Assert.Empty(window.OwnedWindows); Assert.Contains("primary", settings.Classes);
        Assert.Equal("SettingsPreferencesPage", Find<Grid>(window, "SettingsPreferencesPage").Name);
        AssertNoTabPageHeader(window);
        var notification = Find<Border>(window, "SettingsNotificationCard");
        Assert.Contains(notification.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "스트레칭 알림");
        Assert.Contains(notification.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "완료 알림");
        var timerSettings = Find<Border>(window, "SettingsTimerSettingsCard");
        foreach (var label in new[] { "자리 비움 시간 (분)", "다시 알림 시간 (분)" })
            Assert.Contains(timerSettings.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == label);
        Assert.DoesNotContain(timerSettings.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "스트레칭 알림 간격 (분)");
        var appBehavior = Find<Border>(window, "SettingsAppBehaviorCard");
        Assert.DoesNotContain(appBehavior.GetVisualDescendants().OfType<CheckBox>(), checkbox => checkbox.Name == "ShowPetOnDesktop");
        Assert.Contains(appBehavior.GetVisualDescendants().OfType<CheckBox>(), checkbox => checkbox.Name == "LaunchAtLogin");
        Assert.NotNull(Find<Border>(window, "SettingsDebugToolsCard"));

        Click(window, "SettingsNavTimer"); Dispatcher.UIThread.RunJobs();
        AssertNoTabPageHeader(window);
        Assert.True(Find<Button>(window, "TimerToggle").IsFocused);
    }

    [AvaloniaFact]
    public void SingleColumnTabContentIsCenteredAndStillFitsAtMinimumWidth()
    {
        using var scope = new Scope(); var window = scope.Window;
        void AssertCentered(string scrollName, string bodyName, double maxWidth)
        {
            Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
            var scroll = Find<ScrollViewer>(window, scrollName);
            var wrapper = Find<Decorator>(window, bodyName);
            var body = Assert.IsAssignableFrom<Control>(wrapper.Child);
            var origin = body.TranslatePoint(default, scroll)!.Value;
            Assert.True(body.Bounds.Width <= maxWidth + .5);
            Assert.InRange(Math.Abs(origin.X + body.Bounds.Width / 2 - scroll.Viewport.Width / 2), 0, 1);
            Assert.True(scroll.Extent.Width <= scroll.Viewport.Width + 1);
        }

        foreach (var width in new[] { 1120d, 860d })
        {
            window.Width = width; window.Height = 800; Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
            Click(window, "SettingsNavSettings"); AssertCentered("SettingsPreferencesScroll", "SettingsPreferencesBody", DesignSystem.SettingsContentWidth);
            Click(window, "SettingsNavReview"); AssertCentered("PageBodyScroll", "ReviewBody", DesignSystem.ReviewContentWidth);
            Click(window, "SettingsNavPacks"); AssertCentered("PageBodyScroll", "PetPageBody", DesignSystem.PetContentWidth);
        }
    }

    [AvaloniaFact]
    public void HomePetControlsKeepTheCheckboxBesideThePickerAndManagementAtTopRight()
    {
        using var scope = new Scope(); var window = scope.Window;
        foreach (var size in new[] { new Size(1120, 800), new Size(860, 680), new Size(640, 560) })
        {
            window.Width = size.Width; window.Height = size.Height;
            Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
            var card = Find<Border>(window, "SettingsCompanionCard");
            var row = Find<Grid>(window, "HomePetSelectionRow");
            var picker = Find<ComboBox>(window, "CharacterPicker");
            var showPet = Find<CheckBox>(window, "ShowPetOnDesktop");
            var manage = Find<Button>(window, "HomeOpenPetManagement");
            var pickerOrigin = picker.TranslatePoint(default, row)!.Value;
            var showPetOrigin = showPet.TranslatePoint(default, row)!.Value;
            Assert.Contains(picker, row.GetVisualDescendants());
            Assert.Contains(showPet, row.GetVisualDescendants());
            Assert.Equal("화면에 펫 표시", showPet.Content);
            Assert.True(showPetOrigin.X >= pickerOrigin.X + picker.Bounds.Width, $"Controls overlap at {size}.");
            Assert.InRange(Math.Abs(pickerOrigin.Y + picker.Bounds.Height / 2 - showPetOrigin.Y - showPet.Bounds.Height / 2), 0, 1);
            foreach (var control in new Control[] { row, picker, showPet, manage })
            {
                var origin = control.TranslatePoint(default, card)!.Value;
                Assert.True(control.Bounds.Width > 0 && control.Bounds.Height > 0, control.Name);
                Assert.True(origin.X >= 0 && origin.X + control.Bounds.Width <= card.Bounds.Width + .5, $"{control.Name}: {size}");
                Assert.True(origin.Y >= 0 && origin.Y + control.Bounds.Height <= card.Bounds.Height + .5, $"{control.Name}: {size}");
            }
            var manageOrigin = manage.TranslatePoint(default, card)!.Value;
            Assert.True(manageOrigin.X > card.Bounds.Width / 2);
            Assert.True(manageOrigin.Y + manage.Bounds.Height < picker.TranslatePoint(default, card)!.Value.Y);
            Assert.Equal("펫 관리", ToolTip.GetTip(manage));
            Assert.Equal("펫 관리", AutomationProperties.GetName(manage));
            Assert.Single(manage.GetVisualDescendants().OfType<NavigationIcon>());
            Assert.DoesNotContain(manage.GetVisualDescendants().OfType<TextBlock>(), text => !string.IsNullOrEmpty(text.Text));
        }
    }

    [AvaloniaFact]
    public void HomePetManagementShortcutKeepsTheShowPetControlAndSavedValueAcrossNavigation()
    {
        using var scope = new Scope(); var window = scope.Window;
        var showPet = Find<CheckBox>(window, "ShowPetOnDesktop");
        var settingsFile = Path.Combine(scope.Root, "settings.json");
        foreach (var displayed in new[] { false, true })
        {
            showPet.IsChecked = displayed;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(displayed, scope.Runtime.Settings.ShowPet);
            Assert.Equal(displayed, AppSettings.Load(settingsFile).ShowPet);
            Click(window, "HomeOpenPetManagement");
            Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
            Assert.NotNull(Find<Button>(window, "PetLibraryCreate"));
            Assert.Contains("primary", Find<Button>(window, "SettingsNavPacks").Classes);
            Assert.DoesNotContain("primary", Find<Button>(window, "SettingsNavTimer").Classes);
            Assert.Empty(window.OwnedWindows);
            Click(window, "SettingsNavSettings"); Dispatcher.UIThread.RunJobs();
            Assert.DoesNotContain(Find<Border>(window, "SettingsAppBehaviorCard").GetVisualDescendants().OfType<CheckBox>(),
                checkbox => checkbox.Name == "ShowPetOnDesktop");
            Click(window, "SettingsNavTimer"); Dispatcher.UIThread.RunJobs();
            Assert.Same(showPet, Find<CheckBox>(window, "ShowPetOnDesktop"));
            Assert.Equal(displayed, showPet.IsChecked);
            Assert.Equal(displayed, scope.Runtime.Settings.ShowPet);
            Assert.Contains("primary", Find<Button>(window, "SettingsNavTimer").Classes);
        }
    }

    [AvaloniaFact]
    public async Task HomePetManagementShortcutEditsTheAppliedPetAndKeepsBuiltInsOnTheLibrary()
    {
        using var scope = new Scope(); var window = scope.Window;
        async Task Until(Func<bool> condition)
        {
            for (var i = 0; i < 300 && !condition(); i++)
            { await Task.Delay(10, TestContext.Current.CancellationToken); Dispatcher.UIThread.RunJobs(); }
            Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); Assert.True(condition());
        }
        PetManagementView Page() => window.GetVisualDescendants().OfType<PetManagementView>().Single();
        TextBox? Name() => window.GetVisualDescendants().OfType<TextBox>().SingleOrDefault(input => input.Name == "CustomPetName");
        var media = PetEditingCoreTests.InstallMedia(scope.Runtime.Library, scope.Root);
        await scope.Runtime.Start(true, true); scope.Runtime.Stop();
        var builtIn = scope.Runtime.Characters.First(pet => pet.IsBuiltIn);

        // A built-in pet has no editor, so the shortcut keeps opening the library.
        await scope.Runtime.SelectInstalledCharacter(builtIn);
        Click(window, "HomeOpenPetManagement"); await Until(() => !Page().IsBusy);
        Assert.NotNull(Find<Button>(window, "PetLibraryCreate"));
        Assert.DoesNotContain(window.GetVisualDescendants(), control => control is PetBuilderView);
        Assert.Contains("primary", Find<Button>(window, "SettingsNavPacks").Classes);

        await scope.Runtime.SelectInstalledCharacter(media);
        Click(window, "SettingsNavTimer"); Dispatcher.UIThread.RunJobs();
        Click(window, "HomeOpenPetManagement");
        await Until(() => Name()?.Text == media.Manifest.Name && !Page().IsBusy);
        Assert.True(Name()!.IsFocused); Assert.Empty(window.OwnedWindows);
        Assert.Contains("primary", Find<Button>(window, "SettingsNavPacks").Classes);
        Assert.False(Page().HasUnsavedDraft);

        // Leaving an edited pet asks first; after discarding, the shortcut opens the saved pet again.
        Name()!.Text = "작성 중";
        Click(window, "SettingsNavTimer"); Dispatcher.UIThread.RunJobs();
        Choice(Assert.Single(window.OwnedWindows), "버리기");
        await Until(() => window.OwnedWindows.Count == 0 && Find<Button>(window, "SettingsNavTimer").Classes.Contains("primary"));
        Click(window, "HomeOpenPetManagement");
        await Until(() => Name()?.Text == media.Manifest.Name && !Page().IsBusy);
        Assert.Empty(window.OwnedWindows); Assert.False(Page().HasUnsavedDraft);
    }

    [AvaloniaFact]
    public void PetManagementOpensLibraryAndKeepsAnUnsavedDraftUntilTheUserDecides()
    {
        using var scope = new Scope(); var window = scope.Window;
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<Button>(), button => button.Name == "SettingsInstallPack");
        Assert.Equal(200, Find<ComboBox>(window, "CharacterPicker").Bounds.Width);
        var nav = Find<Button>(window, "SettingsNavPacks");
        Assert.Equal("펫 관리", AutomationProperties.GetName(nav));
        Click(window, "SettingsNavPacks"); Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
        Assert.Empty(window.OwnedWindows); Assert.Contains("primary", nav.Classes);
        AssertNoTabPageHeader(window);
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<TabControl>(), c => c.Name == "PetManagementTabs");
        Assert.NotNull(Find<Button>(window, "PetLibraryCreate"));
        PetLibraryTestNavigation.OpenBuilder(window);
        AssertNoTabPageHeader(window);
        Find<TextBox>(window, "CustomPetName").Text = "새 친구";
        // Leaving with changes asks first; cancelling keeps the draft on screen.
        Click(window, "SettingsNavTimer"); Dispatcher.UIThread.RunJobs();
        Choice(Assert.Single(window.OwnedWindows), "취소"); Dispatcher.UIThread.RunJobs();
        Assert.Empty(window.OwnedWindows); Assert.Contains("primary", nav.Classes);
        Assert.Equal("새 친구", Find<TextBox>(window, "CustomPetName").Text);
        window.HideToTray(); window.Show(); Dispatcher.UIThread.RunJobs();
        Assert.Equal("새 친구", Find<TextBox>(window, "CustomPetName").Text);
        window.Width = 860; window.Height = 680; Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
        var create = Find<Button>(window, "CreateCustomPetPack");
        var origin = create.TranslatePoint(default, window)!.Value;
        Assert.True(origin.Y >= 0 && origin.Y + create.Bounds.Height <= window.ClientSize.Height);
        Assert.Empty(window.OwnedWindows);
    }

    [AvaloniaFact]
    public void SpeechPreferencesApplyWhileWorkingWithoutResettingTheTimer()
    {
        using var scope = new Scope(); var window = scope.Window;
        scope.Runtime.Clock.Start(TimeSpan.Zero);
        scope.Runtime.Clock.Tick(TimeSpan.FromSeconds(8), TimeSpan.Zero, TimeSpan.FromMinutes(5));
        var remaining = scope.Runtime.Clock.Remaining;
        Click(window, "SettingsNavSettings"); Dispatcher.UIThread.RunJobs();
        Find<Slider>(window, "BubbleOpacityPercent").Value = 70;
        Find<CheckBox>(window, "ReminderSoundsEnabled").IsChecked = false;
        Assert.Equal(70, scope.Runtime.Settings.BubbleOpacityPercent);
        Find<NumericUpDown>(window, "SnoozeMinutes").Value = 12;
        Dispatcher.UIThread.RunJobs();
        var settings = AppSettings.Load(Path.Combine(scope.Root, "settings.json"));
        Assert.Equal(70, settings.BubbleOpacityPercent); Assert.Equal(12, settings.SnoozeMinutes);
        Assert.False(settings.ReminderSoundsEnabled); Assert.Equal(remaining, scope.Runtime.Clock.Remaining);
        Assert.False(scope.Runtime.Clock.Paused);
        Find<NumericUpDown>(window, "SnoozeMinutes").Value = 2.5m;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(12, scope.Runtime.Settings.SnoozeMinutes);
    }

    [AvaloniaFact]
    public void DebugPreviewButtonsAreOptInAndDoNotChangeLiveState()
    {
        using var scope = new Scope(); var window = scope.Window;
        Click(window, "SettingsNavSettings"); Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
        var toggle = Find<CheckBox>(window, "DebugToolsEnabled");
        var firstPreview = Find<Button>(window, "DebugPreviewAdvance");
        Assert.False(toggle.IsChecked); Assert.False(firstPreview.IsEffectivelyVisible);

        toggle.IsChecked = true; Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
        Assert.True(firstPreview.IsEffectivelyVisible);
        Dispatcher.UIThread.RunJobs();
        Assert.True(scope.Runtime.Settings.DebugToolsEnabled);
        Assert.True(AppSettings.Load(Path.Combine(scope.Root, "settings.json")).DebugToolsEnabled);

        var remaining = scope.Runtime.Clock.Remaining;
        var history = scope.Runtime.BreakHistory.Completions.Count;
        var dueSounds = scope.Runtime.DueSoundRequests;
        var completionSounds = scope.Runtime.CompletionSoundRequests;
        foreach (var item in new[]
        {
            ("DebugPreviewAdvance", PetNotice.Advance),
            ("DebugPreviewInvitation", PetNotice.Invitation),
            ("DebugPreviewResting", PetNotice.Resting),
            ("DebugPreviewCompleted", PetNotice.Completed)
        })
        {
            Click(window, item.Item1); Dispatcher.UIThread.RunJobs();
            Assert.Equal(item.Item2, scope.Runtime.PreviewNotice);
            Assert.False(scope.Runtime.Reminder.HasNotice);
            Assert.Equal(remaining, scope.Runtime.Clock.Remaining);
            Assert.Equal(history, scope.Runtime.BreakHistory.Completions.Count);
            Assert.Equal(dueSounds, scope.Runtime.DueSoundRequests);
            Assert.Equal(completionSounds, scope.Runtime.CompletionSoundRequests);
        }
        Click(window, "DebugPreviewClose"); Dispatcher.UIThread.RunJobs();
        Assert.Null(scope.Runtime.PreviewNotice);
        Assert.Equal("미리보기 대기 중", Find<TextBlock>(window, "DebugPreviewStatus").Text);
    }

    [AvaloniaTheory]
    [InlineData(AppLanguage.Korean)]
    [InlineData(AppLanguage.English)]
    [InlineData(AppLanguage.Japanese)]
    [InlineData(AppLanguage.ChineseSimplified)]
    public void TranslatedPetControlsFitTheCompanionCardAtSupportedWidths(AppLanguage language)
    {
        using var scope = new Scope(language); var window = scope.Window;
        foreach (var width in new[] { 640d, 860d, 1120d })
        {
            window.Width = width; window.Height = 800;
            Dispatcher.UIThread.RunJobs(); window.UpdateLayout();
            var row = Find<Grid>(window, "HomePetSelectionRow");
            var picker = Find<ComboBox>(window, "CharacterPicker");
            Assert.InRange(picker.Bounds.Width, 80, DesignSystem.HomeChoiceWidth);
            foreach (var control in new Control[] { picker, Find<CheckBox>(window, "ShowPetOnDesktop") })
            {
                var origin = control.TranslatePoint(default, row)!.Value;
                Assert.True(origin.X >= 0 && origin.X + control.Bounds.Width <= row.Bounds.Width + .5,
                    $"{language}, {width}: {control.Name} clips its row.");
            }
        }
    }

    private sealed class Scope : IDisposable
    {
        private readonly TempDirectory temp = new();
        private readonly string? previous = Environment.GetEnvironmentVariable("UNFOLD_DATA_DIR");
        private readonly ClassicDesktopStyleApplicationLifetime lifetime = new();
        public string Root => temp.Path;
        public AppRuntime Runtime { get; }
        public SettingsWindow Window { get; }
        private readonly AppLanguage previousLanguage = L.Current;
        private readonly AppTheme previousTheme = DesignSystem.CurrentTheme;
        public Scope(AppLanguage? language = null)
        {
            Environment.SetEnvironmentVariable("UNFOLD_DATA_DIR", Root);
            if (language is { } selected) new AppSettings { Language = selected, ShowPet = false }.Save(Path.Combine(Root, "settings.json"));
            Runtime = new(lifetime);
            Window = new(Runtime); Window.Show(); Dispatcher.UIThread.RunJobs();
        }
        public void Dispose()
        {
            foreach (var dialog in Window.OwnedWindows.ToArray()) dialog.Close();
            Window.HideToTray(); Window.Dispose(); Runtime.Dispose(); lifetime.Dispose();
            Environment.SetEnvironmentVariable("UNFOLD_DATA_DIR", previous); temp.Dispose();
            L.Use(previousLanguage); DesignSystem.ApplyLanguage(previousLanguage);
            DesignSystem.ApplyTheme(previousTheme);
        }
    }
}
