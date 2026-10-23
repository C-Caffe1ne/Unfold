using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using System.Globalization;
using Unfold.Core;

namespace Unfold.Desktop;

public sealed partial class SettingsWindow : Window, IDisposable
{
    private readonly AppRuntime runtime;
    private readonly AnimatedCountdown countdown = new();
    private readonly TextBlock state = Ui.Text(L.T("진행 준비"), 13);
    private readonly Avalonia.Controls.Shapes.Ellipse timerStateDot = new() { Name = "TimerStateIndicator", Width = 8, Height = 8, Fill = DesignSystem.Muted };
    private readonly Border timerStateBadge = new() { Name = "TimerStateBadge", Background = DesignSystem.Raised, CornerRadius = new(12), Padding = new(10, 6) };
    private readonly ComboBox characters = new() { Name = "CharacterPicker", MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock today = new() { FontSize = 16, IsVisible = false };
    private readonly TextBlock historyStatus = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap,
        Foreground = DesignSystem.Error, IsVisible = false };
    private readonly AnimationView preview = new() { Name = "CompanionPreview", Width = DesignSystem.PetBaseSize,
        Height = DesignSystem.PetBaseSize, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly Slider petScale = new() { Name = "PetScale", Minimum = 50, Maximum = 150,
        TickFrequency = 10, IsSnapToTickEnabled = true, Value = 100, Classes = { "thumb-hover-slider" } };
    private readonly TextBlock petScaleValue = new() { Name = "PetScaleValue", FontSize = DesignSystem.Body,
        Foreground = DesignSystem.Cream, Text = "100%" };
    private Grid? companionPreviewStage;
    private readonly TimerControls timerControls;
    private readonly CheckBox showPet, launchAtLogin;
    private readonly NumericUpDown interval, breakDuration, idle, snooze;
    private readonly TextBlock homeTimingStatus = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap,
        Foreground = DesignSystem.Muted, IsVisible = false };
    private int displayedInterval, displayedBreakDuration;
    private bool disposed;
    private bool updating;
    private bool savingHomeTiming, homeTimingSaveQueued, homeTimingDirty;
    private bool CanEditHomeTiming => runtime.AccessAllowed && runtime.Clock.Stopped && runtime.ActiveReminder is null;
    public SettingsWindow(AppRuntime runtime)
    {
        this.runtime = runtime; Title = L.F("Unfold · 휴식 알림 · {0}", AppRelease.DisplayVersion); Width = 1120; Height = 800; MinWidth = 860; MinHeight = 800;
        NativeWindowChrome.Configure(this);
        Background = DesignSystem.Canvas;
        interval = new NumericUpDown { Name = "ReminderInterval", Minimum = 1, Maximum = 240, Value = runtime.Settings.IntervalMinutes, Increment = 1, MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Stretch, FormatString = "0" };
        breakDuration = new NumericUpDown { Name = "BreakDurationMinutes", Minimum = 1, Maximum = 10, Value = runtime.Settings.BreakDurationMinutes, Increment = 1, MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Stretch, FormatString = "0" };
        idle = new NumericUpDown { Name = "ReminderIdle", Minimum = 1, Maximum = 60, Value = runtime.Settings.IdleMinutes, Increment = 1, MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Stretch, FormatString = "0" };
        snooze = new NumericUpDown { Name = "SnoozeMinutes", Minimum = 1, Maximum = 60, Value = runtime.Settings.SnoozeMinutes, Increment = 1, MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Stretch, FormatString = "0" };
        displayedInterval = runtime.Settings.IntervalMinutes;
        displayedBreakDuration = runtime.Settings.BreakDurationMinutes;
        timerControls = new(runtime.TogglePause, () => _ = runtime.RequestStop());
        AutomationProperties.SetName(interval, L.T("스트레칭 알림 간격, 분 단위"));
        AutomationProperties.SetName(breakDuration, L.T("휴식 시간, 분 단위"));
        AutomationProperties.SetName(idle, L.T("자리 비움 시간, 분 단위"));
        AutomationProperties.SetName(snooze, L.T("다시 알림 시간, 분 단위"));
        AutomationProperties.SetName(characters, L.T("함께할 펫"));
        AutomationProperties.SetName(petScale, L.T("펫 크기, 퍼센트"));
        countdown.Name = "TimerCountdown";
        state.Name = "TimerStateText";
        state.TextWrapping = TextWrapping.Wrap;
        showPet = new CheckBox { Name = "ShowPetOnDesktop", Content = L.T("화면에 펫 표시"), IsChecked = runtime.Settings.ShowPet };
        showPet.IsCheckedChanged += async (_, _) =>
        {
            if (updating) return;
            try { await runtime.UpdateSettings(runtime.Settings with { ShowPet = showPet.IsChecked == true }); }
            catch (Exception error) { updating = true; showPet.IsChecked = runtime.Settings.ShowPet; updating = false; await Ui.Error(this, error); }
        };
        launchAtLogin = new CheckBox { Name = "LaunchAtLogin", Content = L.T("로그인 시 자동 실행") };
        try { launchAtLogin.IsChecked = PlatformServices.StartsAtLogin(); } catch (Exception error) { AppPaths.Log(error); }
        launchAtLogin.IsCheckedChanged += async (_, _) =>
        {
            if (updating) return;
            var attempted = launchAtLogin.IsChecked == true;
            try { PlatformServices.SetStartAtLogin(attempted); }
            catch (Exception error)
            {
                // A failed toggle may have failed before touching the OS state (e.g. an
                // unpublished dev build) or partway through it; re-query reality instead of
                // assuming the attempted direction took effect either way. If even that
                // query fails, fall back to the state before this attempt rather than
                // leaving the checkbox showing the unconfirmed, possibly-wrong new value.
                updating = true;
                try { launchAtLogin.IsChecked = PlatformServices.StartsAtLogin(); }
                catch (Exception queryError) { AppPaths.Log(queryError); launchAtLogin.IsChecked = !attempted; }
                updating = false;
                await Ui.Error(this, error);
            }
        };
        characters.SelectionChanged += async (_, _) =>
        {
            if (updating || characters.SelectedItem is not CharacterPackage selected) return;
            try { await runtime.UpdateSettings(runtime.Settings with { SelectedCharacterId = selected.Manifest.Id }); }
            catch (Exception error) { updating = true; characters.SelectedItem = runtime.Selected; updating = false; await Ui.Error(this, error); }
        };
        petScale.PropertyChanged += async (_, e) =>
        {
            if (e.Property != RangeBase.ValueProperty || updating) return;
            var percent = Math.Clamp((int)Math.Round(petScale.Value / 10) * 10, 50, 150);
            SetPetScalePreview(percent);
            if (percent == runtime.Settings.PetScalePercent) return;
            try { await runtime.UpdateSettings(runtime.Settings with { PetScalePercent = percent }); }
            catch (Exception error)
            {
                updating = true; petScale.Value = runtime.Settings.PetScalePercent;
                SetPetScalePreview(runtime.Settings.PetScalePercent); updating = false;
                await Ui.Error(this, error);
            }
        };
        homeTimingStatus.Name = "HomeTimingStatus";
        Content = BuildDashboard();
        foreach (var input in new[] { interval, breakDuration })
            input.PropertyChanged += (_, e) =>
            {
                if (e.Property == NumericUpDown.ValueProperty || e.Property == NumericUpDown.TextProperty) TimingEdited();
            };
        foreach (var input in new[] { idle, snooze })
            input.PropertyChanged += (_, e) =>
            {
                if (e.Property == NumericUpDown.ValueProperty || e.Property == NumericUpDown.TextProperty) PreferencesEdited();
            };
        Closing += (_, e) => { if (handedOff || e.CloseReason == WindowCloseReason.OSShutdown) return; e.Cancel = true; HideToTray(); };
        previewRetry.Tick += (_, _) => { previewRetry.Stop(); _ = RefreshPreview(); };
        Opened += (_, _) => { ResumePreview(); MacDock.Follow(this); };
        PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty) MacDock.Follow(this); };
        runtime.Changed += Refresh; Closed += (_, _) => Dispose();
        Refresh();
        CleanupImportedSounds();
    }
    public void Dispose() { if (disposed) return; disposed = true; countdown.Dispose(); soundImportCancellation.Cancel(); soundImportCancellation.Dispose(); SuspendPreview(); runtime.Changed -= Refresh; runtime.CloseReminderPreview(); stopSoundPreview?.Invoke(); settingsSoundPlayer.Dispose(); CleanupImportedSounds(); preview.Dispose(); petPage?.Dispose(); }
    public void HideToTray() { countdown.StopAnimation(); runtime.CloseReminderPreview(); stopSoundPreview?.Invoke(); SuspendPreview(); Hide(); }
    private void TimingEdited()
    {
        if (updating || disposed) return;
        if (!CanEditHomeTiming) { RestoreHomeTimingValues(); return; }
        homeTimingStatus.Text = ""; homeTimingStatus.IsVisible = false;
        homeTimingDirty = true;
        if (savingHomeTiming || homeTimingSaveQueued) return;
        homeTimingSaveQueued = true;
        // Text and Value may change in separate notifications. Read them after both settle.
        Dispatcher.UIThread.Post(async () =>
        {
            homeTimingSaveQueued = false;
            await SaveHomeTimingSettings();
        });
    }
    private void RestoreHomeTimingValues()
    {
        var wasUpdating = updating; updating = true;
        try
        {
            homeTimingDirty = false;
            interval.Value = displayedInterval = runtime.Settings.IntervalMinutes;
            breakDuration.Value = displayedBreakDuration = runtime.Settings.BreakDurationMinutes;
            interval.Text = displayedInterval.ToString(CultureInfo.CurrentCulture);
            breakDuration.Text = displayedBreakDuration.ToString(CultureInfo.CurrentCulture);
        }
        finally { updating = wasUpdating; }
    }
    private static bool TryReadHomeMinutes(NumericUpDown input, int minimum, int maximum, out int minutes)
    {
        minutes = 0;
        if (input.Value is not decimal value || value < minimum || value > maximum || decimal.Truncate(value) != value ||
            !decimal.TryParse(input.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out var text) || text != value) return false;
        minutes = (int)value; return true;
    }
    private void SetPetScalePreview(int percent)
    {
        var actualSize = DesignSystem.PetBaseSize * percent / 100d;
        petScaleValue.Text = $"{percent}%";
        preview.Width = preview.Height = actualSize;
        if (companionPreviewStage is not null)
            companionPreviewStage.Width = companionPreviewStage.Height = actualSize;
    }
    internal async Task<bool> CanCloseDraft(Window? lockedOwner = null)
    {
        if (petPage is null) return true;
        if (petPage.IsBusy)
        {
            if (lockedOwner is null) { Show(); Activate(); }
            await Ui.Confirm(lockedOwner ?? this, L.T("파일 작업 중이에요"), L.T("파일을 확인하거나 저장하고 있어요. 작업이 끝난 뒤 종료해 주세요."), L.T("확인"));
            return false;
        }
        if (!petPage.HasUnsavedDraft) return true;
        if (lockedOwner is not null)
            return await Ui.Confirm(lockedOwner, L.T("저장하지 않은 펫이 있어요"), L.T("변경사항을 저장하지 않고 종료할까요?"), L.T("저장 안 함"), L.T("취소")) == 0;
        Show(); Activate(); await OpenPetPacks();
        if (selectedPage != "pets") return false;
        return await petPage.CanCloseDraft();
    }
    private async Task SaveHomeTimingSettings()
    {
        if (disposed || savingHomeTiming) return;
        savingHomeTiming = true;
        try
        {
            while (homeTimingDirty && !disposed)
            {
                if (!CanEditHomeTiming) { RestoreHomeTimingValues(); break; }
                homeTimingDirty = false;
                if (!TryReadHomeMinutes(interval, 1, 240, out var minutes) ||
                    !TryReadHomeMinutes(breakDuration, 1, 10, out var rest)) continue;
                if (minutes == runtime.Settings.IntervalMinutes && rest == runtime.Settings.BreakDurationMinutes) continue;
                try
                {
                    var save = runtime.UpdateSettings(runtime.Settings with { IntervalMinutes = minutes, BreakDurationMinutes = rest });
                    Refresh();
                    await save;
                }
                catch (Exception error)
                {
                    AppPaths.Log(error);
                    if (disposed) return;
                    homeTimingStatus.Foreground = DesignSystem.Error;
                    homeTimingStatus.Text = L.T("시간 설정을 저장하지 못했어요.");
                    homeTimingStatus.IsVisible = true;
                    Refresh();
                }
            }
        }
        finally { savingHomeTiming = false; }
    }
    private void Refresh()
    {
        if (disposed || updating) return; updating = true;
        try
        {
            var timerActive = runtime.ActivityError is null && !runtime.Clock.Stopped && !runtime.Clock.Paused &&
                !runtime.Clock.IdlePaused && runtime.ActiveReminder is null;
            countdown.UpdateTime(runtime.Clock.Remaining, timerActive);
            var stateBrush = DesignSystem.Success;
            state.Text = runtime.ActivityError is not null ? L.T("상태 확인 필요") :
                runtime.Reminder.Notice == PetNotice.Invitation ? L.T("휴식 대기 중") :
                runtime.Reminder.Notice == PetNotice.Resting ? L.T("휴식 중") :
                runtime.Clock.Stopped ? L.T("중지됨") : runtime.Clock.Paused ? L.T("일시정지") :
                runtime.Clock.IdlePaused ? L.T("자리 비움") : L.T("진행 중");
            ToolTip.SetTip(timerStateBadge, runtime.ActivityError);
            if (runtime.ActivityError is not null) stateBrush = DesignSystem.Error;
            else if (runtime.Clock.Stopped) stateBrush = DesignSystem.Stopped;
            else if (runtime.ActiveReminder is not null || runtime.Clock.Paused || runtime.Clock.IdlePaused) stateBrush = DesignSystem.Warning;
            state.Foreground = stateBrush; timerStateDot.Fill = stateBrush;
            var summary = runtime.BreakHistory.ForDay(DateTimeOffset.Now);
            today.Text = summary.Count == 0 ? "" : L.F("{0}분 {1}초", summary.Seconds / 60, summary.Seconds % 60);
            today.IsVisible = summary.Count > 0;
            today.TextWrapping = TextWrapping.Wrap;
            companionName.Text = runtime.Selected?.DisplayName ?? L.T("함께할 펫을 선택해 주세요");
            todayCount.Text = summary.Count.ToString();
            intervalHint.Text = L.F("{0}분 간격", runtime.Settings.IntervalMinutes);
            historyStatus.Text = runtime.BreakHistoryError ?? "";
            historyStatus.IsVisible = runtime.BreakHistoryError is not null;
            timerControls.Refresh(runtime.Clock, runtime.ActiveReminder is not null);
            var canEditHomeTiming = CanEditHomeTiming;
            interval.IsEnabled = breakDuration.IsEnabled = canEditHomeTiming;
            var timingTip = canEditHomeTiming ? L.T("변경한 시간은 자동으로 저장돼요.") : L.T("타이머를 중지하면 시간을 조절할 수 있어요.");
            ToolTip.SetTip(interval, timingTip); ToolTip.SetTip(breakDuration, timingTip);
            if (!canEditHomeTiming) RestoreHomeTimingValues();
            showPet.IsChecked = runtime.Settings.ShowPet;
            if ((int)petScale.Value != runtime.Settings.PetScalePercent) petScale.Value = runtime.Settings.PetScalePercent;
            SetPetScalePreview(runtime.Settings.PetScalePercent);
            if (displayedInterval != runtime.Settings.IntervalMinutes) interval.Value = displayedInterval = runtime.Settings.IntervalMinutes;
            if (displayedBreakDuration != runtime.Settings.BreakDurationMinutes) breakDuration.Value = displayedBreakDuration = runtime.Settings.BreakDurationMinutes;
            SyncPreferencesFromRuntime(); RefreshDebugPreviewStatus(); RefreshAccount();
            if (!ReferenceEquals(characters.ItemsSource, runtime.Characters))
            {
                characters.ItemsSource = runtime.Characters;
                petPage?.RefreshLibrary();
            }
            else petPage?.RefreshSelection();
            characters.SelectedItem = runtime.Selected;
        }
        catch (Exception error)
        {
            AppPaths.Log(error); state.Text = L.T("상태 확인 필요");
            state.Foreground = timerStateDot.Fill = DesignSystem.Error;
            ToolTip.SetTip(timerStateBadge, Ui.ErrorText(error));
        }
        finally { updating = false; }
        _ = RefreshPreview();
    }
}
