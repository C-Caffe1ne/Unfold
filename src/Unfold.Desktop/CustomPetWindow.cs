using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Unfold.Core;

namespace Unfold.Desktop;

public sealed class CustomPetWindow : Window
{
    public string? CreatedPackPath { get; private set; }
    public CustomPetWindow(string initialPath, Func<Task<string?>>? chooseMedia = null, Func<Task<string?>>? chooseOutput = null)
    {
        Title = L.T("Unfold · 커스텀 펫 만들기"); Width = 660; Height = 880; MinWidth = 520; MinHeight = 620;
        Background = Ui.Background; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        NativeWindowChrome.Configure(this);
        var page = new CustomPetView(this, path => { CreatedPackPath = path; Close(); return Task.CompletedTask; },
            initialPath, chooseMedia, chooseOutput);
        Content = NativeWindowChrome.Host(this, Ui.PageFrame(this, page, inset: 16));
        Closing += (_, e) => { if (page.IsExporting) e.Cancel = true; };
        Closed += (_, _) => page.Dispose();
    }
    public static Task<string?> PickMediaFile(Window owner) => CustomPetView.PickMediaFile(owner);
}

internal sealed class CustomPetView : UserControl, IDisposable
{
    private CustomPetDraft draft = new();
    private readonly Window owner;
    private readonly CharacterLibrary? library;
    private readonly Func<CharacterPackage, Task>? installed;
    private readonly Func<string, Task>? removed;
    private readonly Func<string, Task> created;
    private readonly Func<Task<string?>> chooseMedia;
    private readonly Func<Task<string?>> chooseOutput;
    private readonly CancellationTokenSource cancellation = new();
    private readonly TextBox name = new() { Name = "CustomPetName", PlaceholderText = L.T("펫 이름"), MaxLength = 80,
        Height = DesignSystem.PetControlHeight, VerticalContentAlignment = VerticalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox action = new() { Name = "CustomPetAction", ItemsSource = CustomPetDraft.Actions, SelectedIndex = 0,
        HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBlock pending = Ui.Caption(""), status = Ui.Caption("");
    private readonly AnimationView preview = new() { Name = "CustomPetPreview", Width = 220, Height = 220 };
    private readonly ComboBox selectedAction = new() { Name = "CustomPetSelectedAction", ItemsSource = CustomPetDraft.Actions, SelectedIndex = 0,
        HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly Dictionary<string, Button> replayButtons = [];
    private readonly Button pause;
    private bool paused, completed, selecting;
    private readonly Dictionary<string, TextBlock> labels = [];
    private readonly Dictionary<string, Border> actionCards = [];
    private readonly List<Button> actions = [];
    private readonly Dictionary<string, Image> thumbnails = [];
    private readonly Dictionary<string, Avalonia.Media.Imaging.Bitmap> thumbnailBitmaps = [];
    private readonly Dictionary<string, ComboBox> playbackMenus = [];
    private readonly Dictionary<string, CleanupControls> cleanups = [];
    private readonly Dictionary<string, FileListControls> fileLists = [];
    private sealed record FileListControls(StackPanel Rows, Button Add, Control Order, RadioButton Random, RadioButton Sequence,
        List<Avalonia.Media.Imaging.Bitmap> Bitmaps, List<ImportedPetClip> Shown);
    private bool syncingOrder;
    private bool syncingCleanup;
    private sealed record CleanupControls(CheckBox Remove, CheckBox Align, Slider Tolerance, TextBlock ToleranceValue,
        Border Swatch, TextBlock KeyText, Button Pick, Control Options, Avalonia.Threading.DispatcherTimer Debounce);
    // While set, the preview shows that action's unprocessed first file and a click picks its backdrop color.
    private string? pickingKey;
    private readonly Button assign, create, open, save, editPet, removePet;
    private readonly StackPanel slots = new() { Name = "CustomPetActionSlots", Spacing = 8 };
    private readonly StackPanel previewButtons = new() { Spacing = 8, Orientation = Orientation.Horizontal };
    private readonly Border pendingCard;
    private string? pendingPath;
    private string? savedName;
    private bool busy, closed, exporting, populating, changed;
    private int previewGeneration;
    private string? previewAction;
    private readonly Border previewSurface;
    public bool IsExporting => exporting;
    internal bool IsBusy => busy;
    internal CustomPetDraft Draft => draft;
    internal bool HasUnsavedChanges => draft.IsEditing ? changed || name.Text != savedName : pendingPath is not null || !string.IsNullOrWhiteSpace(name.Text) || draft.Clips.Count > 0;
    internal string? EditingId => draft.IsEditing ? draft.Id : null;
    public event Action? BusyChanged;
    public event Action? LibraryChanged;

    public CustomPetView(Window owner, Func<string, Task> created, string? initialPath = null,
        Func<Task<string?>>? chooseMedia = null, Func<Task<string?>>? chooseOutput = null, bool showHeader = true, Func<Task>? openFile = null, Control? petSelection = null,
        CharacterLibrary? library = null, Func<CharacterPackage, Task>? installed = null, Func<string, Task>? removed = null)
    {
        this.owner = owner; this.created = created; this.library = library; this.installed = installed; this.removed = removed;
        this.chooseMedia = chooseMedia ?? PickMedia; this.chooseOutput = chooseOutput ?? PickOutput;
        pendingPath = initialPath; pending.Text = initialPath is null ? "" : L.F("가져온 파일: {0}", Path.GetFileName(initialPath));
        action.ItemTemplate = new FuncDataTemplate<string>((key, _) => Ui.Text(CustomPetDraft.ActionName(key ?? "")));
        AutomationProperties.SetName(action, L.T("가져온 파일에 적용할 동작")); AutomationProperties.SetName(name, L.T("커스텀 펫 이름"));
        status.Name = "CustomPetStatus"; pending.Name = "CustomPetPending";
        status.IsVisible = false;
        status.PropertyChanged += (_, e) => { if (e.Property == TextBlock.TextProperty) status.IsVisible = !string.IsNullOrWhiteSpace(status.Text); };
        assign = AsyncButton(L.T("동작에 넣기"), AssignPending); assign.Name = "AssignPetMedia";
        selectedAction.ItemTemplate = new FuncDataTemplate<string>((key, _) => Ui.Text(CustomPetDraft.ActionName(key ?? "")));
        PetManagementView.StyleChoice(selectedAction); AutomationProperties.SetName(selectedAction, L.T("상황"));
        selectedAction.SelectionChanged += async (_, _) =>
        {
            if (selecting || populating || selectedAction.SelectedItem is not string key) return;
            ShowSelectedAction();
            if (draft.Clips.ContainsKey(key)) await Preview(key);
            else ClearPreview();
        };
        pause = Ui.Button(L.T("일시정지"), () =>
        {
            if (completed && selectedAction.SelectedItem is string key) { _ = Replay(key); return; }
            paused = !paused; Refresh();
        }); pause.Name = "PauseCustomPet";
        preview.Completed += () => { if (!closed) { completed = true; Refresh(); } };
        preview.PointerPressed += async (_, e) =>
        {
            if (pickingKey is not { } key || busy || !e.GetCurrentPoint(preview).Properties.IsLeftButtonPressed) return;
            // A transparent pixel is already clear; keep picking until an opaque color is chosen.
            if (preview.PixelAt(e.GetPosition(preview)) is not { } pixel || pixel >> 24 < 128) return;
            e.Handled = true; CancelKeyPick();
            if (!await ApplyCleanup(key, 0xFF000000 | pixel)) await Preview(key);
        };
        KeyDown += async (_, e) =>
        {
            if (e.Key != Avalonia.Input.Key.Escape || pickingKey is null) return;
            e.Handled = true; await EndKeyPick();
        };
        previewButtons.Children.Add(pause);
        BuildActionSlots();
        create = AsyncButton(L.T("펫 팩 만들기…"), () => Export()); create.Name = "CreateCustomPetPack"; Ui.Primary(create);
        create.Height = DesignSystem.PetControlHeight;
        name.TextChanged += (_, _) => Refresh();
        pendingCard = BuildPendingCard();
        open = AsyncButton(L.T("파일 열기…"), openFile ?? (() => SelectFile(selectedAction.SelectedItem as string ?? "idle")));
        open.Name = openFile is null ? "OpenCustomPetFile" : "OpenPetBuilderFile";
        open.Height = DesignSystem.PetControlHeight; open.VerticalAlignment = VerticalAlignment.Bottom;

        previewSurface = new Border
        {
            Name = "CustomPetPreviewSurface", Background = DesignSystem.Surface, CornerRadius = DesignSystem.CardRadius,
            Padding = new Thickness(8), Child = new Viewbox { Child = preview, Stretch = Stretch.Uniform }
        };
        var settingsPane = Ui.Column(PetEditorWorkspace.Heading(L.T("행동 연결")), PetManagementView.Field(L.T("상황"), selectedAction), slots);
        settingsPane.Name = "CustomPetActionPane"; settingsPane.Spacing = 10;
        save = AsyncButton(L.T("저장하고 적용"), Save); save.Name = "SaveCustomPet"; Ui.Primary(save);
        editPet = AsyncButton(L.T("편집"), async () =>
        {
            if (library is null || EditingId is not { } id) return;
            var package = library.List(loadModels: false).FirstOrDefault(item => item.Manifest.Id == id);
            if (package is not null) await OpenPackage(package);
        }); editPet.Name = "EditCustomPet";
        removePet = AsyncButton(L.T("펫 삭제"), RemovePet); removePet.Name = "RemoveCustomPet"; Ui.Danger(removePet);
        var workspace = new PetEditorWorkspace(owner, "CustomPet", previewSurface,
            petSelection is null ? previewButtons : Ui.Column(previewButtons, petSelection, Ui.Actions(editPet, removePet)), settingsPane);
        var identity = workspace.Identity("CustomPetIdentity", name, open);
        var body = Ui.Column(pendingCard, identity, workspace);
        body.Spacing = DesignSystem.Inset;
        var footer = new Grid { ColumnDefinitions = new("*,20,Auto") };
        status.VerticalAlignment = VerticalAlignment.Center;
        footer.Children.Add(status);
        var buttons = Ui.Row(save, create); Grid.SetColumn(buttons, 2); footer.Children.Add(buttons);
        Content = PetManagementView.Page(L.T("나만의 펫을 만들어 보세요."), "",
            body, footer, showHeader);
        owner.PropertyChanged += OwnerPropertyChanged;
        AttachedToVisualTree += (_, _) => UpdatePlayback();
        DetachedFromVisualTree += (_, _) => UpdatePlayback();
        Refresh();
    }
    private void BuildActionSlots()
    {
        foreach (var bitmap in thumbnailBitmaps.Values) bitmap.Dispose();
        foreach (var cleanup in cleanups.Values) cleanup.Debounce.Stop();
        foreach (var list in fileLists.Values) foreach (var bitmap in list.Bitmaps) bitmap.Dispose();
        thumbnailBitmaps.Clear(); thumbnails.Clear(); labels.Clear(); playbackMenus.Clear(); cleanups.Clear(); fileLists.Clear();
        actionCards.Clear(); actions.Clear(); replayButtons.Clear(); slots.Children.Clear();
        previewButtons.Children.Clear(); previewButtons.Children.Add(pause);
        foreach (var key in draft.AvailableActions)
        {
            var thumbnail = new Image { Name = "CustomPetThumbnail_" + key, Width = 32, Height = 40, Stretch = Stretch.Uniform };
            thumbnails[key] = thumbnail;
            var label = Ui.Caption(L.T("파일 없음")); label.Name = "CustomPetLabel_" + key;
            label.MaxLines = 1; label.TextTrimming = TextTrimming.CharacterEllipsis;
            label.VerticalAlignment = VerticalAlignment.Center; labels[key] = label;
            var menu = new ComboBox { Name = "CustomPetPlayback_" + key, ItemsSource = new[] { L.T("한 번"), L.T("반복"), L.T("핑퐁") },
                SelectedIndex = draft.Playback(key), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetName(menu, L.F("{0} 반복 설정", CustomPetDraft.ActionName(key)));
            PetManagementView.StyleChoice(menu); playbackMenus[key] = menu;
            menu.SelectionChanged += async (_, _) =>
            {
                if (populating || busy || menu.SelectedIndex < 0 || draft.Playback(key) == menu.SelectedIndex) return;
                draft.SetPlayback(key, menu.SelectedIndex);
                changed = true;
                if (previewAction == key) await Preview(key);
            };
            var play = AsyncButton(L.T("처음부터 재생"), () => Replay(key)); play.Name = "CustomPetPreview_" + key;
            replayButtons[key] = play; previewButtons.Children.Add(play);
            var select = AsyncButton("", () => SelectFile(key)); select.Name = "CustomPetFile_" + key;
            var remove = Ui.Button("", () =>
            {
                if (busy || closed) return;
                draft.RemoveFile(key, 0); // The next file of the action, if any, becomes the first.
                changed = true;
                menu.SelectedIndex = draft.Playback(key);
                if (draft.Clips.TryGetValue(key, out var next)) SetThumbnail(key, next);
                if (previewAction == key)
                {
                    ClearPreview();
                }
                Refresh();
            }); remove.Name = "CustomPetRemove_" + key;
            AutomationProperties.SetName(play, L.F("{0} 처음부터 재생", CustomPetDraft.ActionName(key)));
            ConfigureSlotButton(select, "M11,4 H13 V11 H20 V13 H13 V20 H11 V13 H4 V11 H11 Z", L.F("{0} 파일추가", CustomPetDraft.ActionName(key)));
            ConfigureSlotButton(remove, "M8,5 V3 H16 V5 H21 V7 H19 L18,21 H6 L5,7 H3 V5 Z M8,9 H10 V18 H8 Z M14,9 H16 V18 H14 Z", L.F("{0} 삭제", CustomPetDraft.ActionName(key)));
            Ui.Danger(remove); actions.AddRange([play, select, remove]);
            var controls = Ui.Row(select, remove); controls.Spacing = 2; controls.Name = "CustomPetActions_" + key;
            var fileRow = new Grid { ColumnDefinitions = new("32,8,*,8,Auto") };
            fileRow.Children.Add(thumbnail); Grid.SetColumn(label, 2); fileRow.Children.Add(label);
            Grid.SetColumn(controls, 4); fileRow.Children.Add(controls);
            var row = Ui.Column(PetManagementView.Field(L.T("파일"), Ui.Column(fileRow, BuildFileList(key))),
                PetManagementView.Field(L.T("재생 방식"), menu), fileLists[key].Order, BuildCleanup(key));
            var slot = new Border { Name = "CustomPetSlot_" + key, BorderBrush = DesignSystem.Outline,
                BorderThickness = new Thickness(1), Padding = new Thickness(12), CornerRadius = new CornerRadius(12), Child = row };
            actionCards[key] = slot; slots.Children.Add(slot);
        }
    }
    private Control BuildFileList(string key)
    {
        var rows = new StackPanel { Name = "CustomPetExtraFiles_" + key, Spacing = 6 };
        var add = AsyncButton(L.T("다른 파일 추가"), () => AddFile(key)); add.Name = "CustomPetAddFile_" + key;
        add.HorizontalAlignment = HorizontalAlignment.Left;
        var group = "CustomPetOrder_" + key + "_" + Guid.NewGuid().ToString("N");
        var random = new RadioButton { Name = "CustomPetOrderRandom_" + key, Content = L.T("무작위"), GroupName = group };
        var sequence = new RadioButton { Name = "CustomPetOrderSequence_" + key, Content = L.T("차례대로"), GroupName = group };
        void Pick(string order)
        {
            if (populating || syncingOrder || busy || draft.Order(key) == order || !draft.Clips.ContainsKey(key)) return;
            draft.SetOrder(key, order); changed = true;
        }
        random.IsCheckedChanged += (_, _) => { if (random.IsChecked == true) Pick("random"); };
        sequence.IsCheckedChanged += (_, _) => { if (sequence.IsChecked == true) Pick("sequence"); };
        var choices = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 16 };
        choices.Children.Add(random); choices.Children.Add(sequence);
        var order = PetManagementView.Field(L.T("재생 순서"), choices); order.Name = "CustomPetOrder_" + key;
        fileLists[key] = new(rows, add, order, random, sequence, [], []);
        var list = Ui.Column(rows, add); list.Spacing = 6;
        return list;
    }
    private void RefreshFileList(string key)
    {
        if (!fileLists.TryGetValue(key, out var list)) return;
        var files = draft.Files(key);
        // Rebuild rows only when the files change; Refresh runs on every edit.
        if (!list.Shown.SequenceEqual(files, ReferenceEqualityComparer.Instance)) BuildFileRows(key, list, files);
        foreach (var button in Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(list.Rows).OfType<Button>()) button.IsEnabled = !busy;
        list.Rows.IsVisible = files.Count > 1;
        list.Add.IsEnabled = !busy && files.Count is > 0 and < AnimationDefinition.MaxFiles;
        list.Order.IsVisible = files.Count > 1;
        syncingOrder = true;
        try { list.Random.IsChecked = draft.Order(key) != "sequence"; list.Sequence.IsChecked = draft.Order(key) == "sequence"; }
        finally { syncingOrder = false; }
        list.Random.IsEnabled = list.Sequence.IsEnabled = !busy;
    }
    private void BuildFileRows(string key, FileListControls list, IReadOnlyList<ImportedPetClip> files)
    {
        list.Shown.Clear(); list.Shown.AddRange(files);
        foreach (var bitmap in list.Bitmaps) bitmap.Dispose();
        list.Bitmaps.Clear(); list.Rows.Children.Clear();
        for (var index = 1; index < files.Count; index++)
        {
            var slot = index; var file = files[index];
            var bitmap = Ui.Bitmap(file.Thumbnail); list.Bitmaps.Add(bitmap);
            var thumbnail = new Image { Width = 32, Height = 40, Stretch = Stretch.Uniform, Source = bitmap };
            var label = Ui.Caption(file.FileName); label.MaxLines = 1; label.TextTrimming = TextTrimming.CharacterEllipsis;
            label.VerticalAlignment = VerticalAlignment.Center; ToolTip.SetTip(label, file.FileName);
            var play = Ui.Button("", () => { if (!busy) _ = Preview(key, slot); });
            play.Name = $"CustomPetPreviewFile_{key}_{slot}";
            var remove = Ui.Button("", () =>
            {
                if (busy || closed) return;
                draft.RemoveFile(key, slot); changed = true;
                if (previewAction == key) ClearPreview();
                Refresh();
            });
            remove.Name = $"CustomPetRemoveFile_{key}_{slot}"; Ui.Danger(remove);
            ConfigureSlotButton(play, "M8,5 V19 L19,12 Z", L.F("{0} 재생", file.FileName));
            ConfigureSlotButton(remove, "M8,5 V3 H16 V5 H21 V7 H19 L18,21 H6 L5,7 H3 V5 Z M8,9 H10 V18 H8 Z M14,9 H16 V18 H14 Z", L.F("{0} 삭제", file.FileName));
            var controls = Ui.Row(play, remove); controls.Spacing = 2;
            var row = new Grid { ColumnDefinitions = new("32,8,*,8,Auto") };
            row.Children.Add(thumbnail); Grid.SetColumn(label, 2); row.Children.Add(label);
            Grid.SetColumn(controls, 4); row.Children.Add(controls);
            list.Rows.Children.Add(row);
        }
    }
    private void SetThumbnail(string key, ImportedPetClip clip)
    {
        var bitmap = Ui.Bitmap(clip.Thumbnail);
        if (thumbnailBitmaps.Remove(key, out var previous)) previous.Dispose();
        thumbnailBitmaps[key] = bitmap; thumbnails[key].Source = bitmap;
    }
    private async Task AddFile(string key)
    {
        if (busy || closed || !draft.Clips.ContainsKey(key)) return;
        try
        {
            var path = await chooseMedia(); if (path is null || closed) return;
            busy = true; preview.SetRunning(false); Refresh(); status.Foreground = DesignSystem.Muted; status.Text = L.T("파일을 확인하고 있어요…");
            var clip = await PetMediaImporter.Import(path, cancellation.Token);
            // A new file joins the action's existing cleanup.
            var settings = draft.Processing(key);
            var result = await PetMediaProcessor.Apply(clip, settings, cancellation.Token);
            if (closed) return;
            draft.AddFile(key, result, clip);
            changed = true;
            status.Text = L.F("{0}에 파일을 넣었어요.", CustomPetDraft.ActionName(key));
            busy = false;
            await Preview(key, draft.Files(key).Count - 1);
        }
        catch (OperationCanceledException) when (closed) { }
        catch (Exception error) { ShowError(error); }
        finally { busy = false; if (!closed) Refresh(); }
    }
    private Control BuildCleanup(string key)
    {
        var remove = new CheckBox { Name = "CustomPetRemoveBackground_" + key, Content = L.T("배경 지우기") };
        var align = new CheckBox { Name = "CustomPetAlignFeet_" + key, Content = L.T("발 위치 맞춤") };
        var swatch = new Border { Name = "CustomPetKeyColor_" + key, Width = 20, Height = 20, CornerRadius = new CornerRadius(10),
            BorderBrush = DesignSystem.Outline, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
        var keyText = Ui.Caption(""); keyText.VerticalAlignment = VerticalAlignment.Center;
        var keyLabel = Ui.Caption(L.T("배경색")); keyLabel.VerticalAlignment = VerticalAlignment.Center;
        var pick = Ui.Button("", () => _ = PickKeyColor(key)); pick.Name = "CustomPetPickKeyColor_" + key;
        ConfigureSlotButton(pick, "M3,21 V18 L12,9 L15,12 L6,21 Z M10,7 L11.5,5.5 L18.5,12.5 L17,14 Z " +
            "M12.75,6.75 L16.25,3.25 L20.75,7.75 L17.25,11.25 Z", L.T("배경색 고르기"));
        var keyRow = Ui.Row(keyLabel, swatch, keyText, pick); keyRow.Spacing = 8;
        var tolerance = new Slider { Name = "CustomPetTolerance_" + key, Minimum = 0, Maximum = 100, Value = ClipProcessing.DefaultTolerance,
            TickFrequency = 1, IsSnapToTickEnabled = true, HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(tolerance, L.T("허용 범위"));
        var value = Ui.Caption(ClipProcessing.DefaultTolerance.ToString(System.Globalization.CultureInfo.InvariantCulture));
        value.VerticalAlignment = VerticalAlignment.Center; value.TextAlignment = TextAlignment.Right;
        var toleranceRow = new Grid { ColumnDefinitions = new("*,8,32") };
        toleranceRow.Children.Add(tolerance); Grid.SetColumn(value, 2); toleranceRow.Children.Add(value);
        var options = Ui.Column(keyRow, PetManagementView.Field(L.T("허용 범위"), toleranceRow)); options.Spacing = 8;
        var debounce = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        debounce.Tick += (_, _) => { if (busy) return; debounce.Stop(); _ = ApplyCleanup(key); };
        remove.IsCheckedChanged += (_, _) => { options.IsVisible = remove.IsChecked == true; if (!populating && !syncingCleanup) _ = ApplyCleanup(key); };
        align.IsCheckedChanged += (_, _) => { if (!populating && !syncingCleanup) _ = ApplyCleanup(key); };
        tolerance.PropertyChanged += (_, e) =>
        {
            if (e.Property != Avalonia.Controls.Primitives.RangeBase.ValueProperty) return;
            value.Text = ((int)tolerance.Value).ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (populating || syncingCleanup) return;
            debounce.Stop(); debounce.Start();
        };
        cleanups[key] = new(remove, align, tolerance, value, swatch, keyText, pick, options, debounce);
        options.IsVisible = false;
        var toggles = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 16 };
        toggles.Children.Add(remove); toggles.Children.Add(align);
        var cleanup = Ui.Column(toggles, options); cleanup.Spacing = 8; cleanup.Name = "CustomPetCleanup_" + key;
        return cleanup;
    }
    /// <summary>Cleans every file of the action with the card's settings; <paramref name="keyColor"/> is a color the user
    /// picked. Returns whether the files changed and the preview shows the result.</summary>
    internal async Task<bool> ApplyCleanup(string key, uint? keyColor = null)
    {
        if (busy || closed || populating || !cleanups.TryGetValue(key, out var controls) || draft.ProcessingSource(key) is not { } source) return false;
        var current = draft.Processing(key);
        var remove = controls.Remove.IsChecked == true;
        // Keep the detected or picked screen color while the background stays removed; a new first file detects again.
        var settings = remove
            ? new ClipProcessing(true, keyColor ?? (current.RemoveBackground ? current.KeyColor : PetMediaProcessing.DetectKeyColor(source.Thumbnail)),
                (int)Math.Round(controls.Tolerance.Value), controls.Align.IsChecked == true)
            : new ClipProcessing(AlignFeet: controls.Align.IsChecked == true);
        if (settings == current) return false;
        busy = true; preview.SetRunning(false); Refresh();
        status.Foreground = DesignSystem.Muted; status.Text = L.T("배경을 정리하고 있어요…");
        try
        {
            // Every file of the action is cleaned before any of them changes, so a failure leaves the draft as it was.
            var sources = Enumerable.Range(0, draft.Files(key).Count).Select(index => draft.ProcessingSource(key, index)!).ToArray();
            var results = new ImportedPetClip[sources.Length];
            for (var index = 0; index < sources.Length; index++)
                results[index] = await PetMediaProcessor.Apply(sources[index], settings, cancellation.Token);
            if (closed) return false;
            for (var index = 0; index < sources.Length; index++) draft.SetProcessedClip(key, sources[index], settings, results[index], index);
            changed = true;
            SetThumbnail(key, results[0]);
            status.Text = "";
            busy = false;
            await Preview(key);
            return true;
        }
        catch (OperationCanceledException) when (closed) { }
        catch (Exception error) { ShowError(error); }
        finally { busy = false; if (!closed) Refresh(); }
        return false;
    }
    private async Task PickKeyColor(string key)
    {
        if (busy || closed) return;
        if (pickingKey == key) { await EndKeyPick(); return; }
        if (draft.ProcessingSource(key) is not { } source) return;
        var request = ++previewGeneration;
        try
        {
            var frames = await Task.Run(source.LoadFrames, cancellation.Token);
            if (closed || request != previewGeneration) return;
            preview.SetFrames(frames, false, pixel: draft.PixelPreview);
            pickingKey = previewAction = key; completed = false;
            preview.Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Cross);
            status.Foreground = DesignSystem.Muted; status.Text = L.T("미리보기에서 지울 배경색을 눌러 주세요.");
            Refresh();
        }
        catch (OperationCanceledException) when (closed) { }
        catch (Exception error) { ShowError(error); }
    }
    private async Task EndKeyPick()
    {
        if (pickingKey is not { } key) return;
        CancelKeyPick(); Refresh();
        await Preview(key);
    }
    private void CancelKeyPick()
    {
        if (pickingKey is null) return;
        pickingKey = null; preview.Cursor = null;
        if (status.Text == L.T("미리보기에서 지울 배경색을 눌러 주세요.")) status.Text = "";
    }
    private void SyncCleanup()
    {
        foreach (var (key, controls) in cleanups)
        {
            var settings = draft.Processing(key);
            // A failed or superseded change returns the controls to what the draft holds.
            if (!busy)
            {
                syncingCleanup = true;
                try
                {
                    if (controls.Remove.IsChecked != settings.RemoveBackground) controls.Remove.IsChecked = settings.RemoveBackground;
                    if (controls.Align.IsChecked != settings.AlignFeet) controls.Align.IsChecked = settings.AlignFeet;
                    if (!controls.Debounce.IsEnabled && (int)controls.Tolerance.Value != settings.Tolerance) controls.Tolerance.Value = settings.Tolerance;
                }
                finally { syncingCleanup = false; }
            }
            var enabled = !busy && draft.Clips.ContainsKey(key);
            controls.Remove.IsEnabled = controls.Align.IsEnabled = controls.Tolerance.IsEnabled = controls.Pick.IsEnabled = enabled;
            controls.Pick.Classes.Set("primary", pickingKey == key);
            controls.Options.IsVisible = controls.Remove.IsChecked == true;
            var color = settings.RemoveBackground ? settings.KeyColor : 0u;
            controls.Swatch.Background = new SolidColorBrush(Color.FromUInt32(color));
            controls.KeyText.Text = settings.RemoveBackground ? $"#{color & 0xFFFFFF:X6}" : "";
        }
    }
    public static async Task<string?> PickMediaFile(Window owner)
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new() { Title = L.T("파일 가져오기"), AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(PetMediaImporter.SupportedFileTypes) { Patterns = PetMediaImporter.FilePatterns }] });
        return files.FirstOrDefault()?.TryGetLocalPath();
    }
    private Task<string?> PickMedia() => PickMediaFile(owner);
    private Task<string?> PickOutput() => PickOutputFile(owner, name.Text);
    internal static string PackFileName(string? petName)
    {
        var fileName = string.Concat((petName ?? "").Trim().Select(character =>
            char.IsControl(character) || "<>:\"/\\|?*".Contains(character) ? '_' : character)).TrimEnd(' ', '.');
        if (fileName.Length == 0) fileName = "custom-pet";
        var stem = fileName.Split('.')[0].TrimEnd(' ');
        if (new[] { "CON", "PRN", "AUX", "NUL" }.Contains(stem, StringComparer.OrdinalIgnoreCase) ||
            stem.Length == 4 && (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase) || stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) && stem[3] is >= '1' and <= '9')
            fileName = "_" + fileName;
        return fileName.EndsWith(".unfoldpet", StringComparison.OrdinalIgnoreCase) ? fileName : fileName + ".unfoldpet";
    }
    internal static async Task<string?> PickOutputFile(Window owner, string? petName)
    {
        var file = await owner.StorageProvider.SaveFilePickerAsync(new() { Title = L.T("커스텀 펫 팩 저장"), DefaultExtension = "unfoldpet",
            SuggestedFileName = PackFileName(petName), ShowOverwritePrompt = true,
            FileTypeChoices = [new FilePickerFileType(L.T("Unfold 펫 팩")) { Patterns = ["*.unfoldpet"] }] });
        return file?.TryGetLocalPath();
    }
    private void OwnerPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == IsVisibleProperty) UpdatePlayback();
    }
    private void UpdatePlayback() => preview.SetRunning(TopLevel.GetTopLevel(this) is not null && owner.IsVisible && !closed && !busy && !paused && !completed && pickingKey is null);
    public void Dispose()
    {
        if (closed) return;
        closed = true; previewGeneration++; owner.PropertyChanged -= OwnerPropertyChanged;
        cancellation.Cancel(); preview.Dispose();
        foreach (var cleanup in cleanups.Values) cleanup.Debounce.Stop();
        foreach (var bitmap in thumbnailBitmaps.Values) bitmap.Dispose(); thumbnailBitmaps.Clear();
    }
    internal async Task OpenPath(string path)
    {
        if (busy || closed || selectedAction.SelectedItem is not string key) return;
        if (await ConfirmReplace(key, path)) await Assign(key, path);
    }
    internal async Task<bool> OpenPackage(CharacterPackage package)
    {
        if (busy || closed || package.IsBuiltIn || package.IsGlb) return false;
        if (HasUnsavedChanges && await Ui.Confirm(owner, L.T("저장하지 않은 변경을 버릴까요?"),
            L.T("저장하지 않은 이름과 행동 설정은 사라져요."), L.T("변경 버리기"), L.T("계속 편집")) != 0) return false;
        busy = true; Refresh(); preview.SetRunning(false);
        try
        {
            var candidate = await Task.Run(() => new CustomPetDraft(package), cancellation.Token);
            if (closed) return false;
            ClearPreview(); draft = candidate;
            populating = true;
            try
            {
                BuildActionSlots(); savedName = name.Text = draft.OriginalName;
                action.ItemsSource = selectedAction.ItemsSource = draft.AvailableActions;
                action.SelectedIndex = selectedAction.SelectedIndex = 0;
                pendingPath = null; pending.Text = ""; changed = completed = paused = false;
                foreach (var (key, clip) in draft.Clips)
                    thumbnails[key].Source = thumbnailBitmaps[key] = Ui.Bitmap(clip.Thumbnail);
            }
            finally { populating = false; }
            status.Text = ""; await Preview("idle"); return true;
        }
        catch (OperationCanceledException) when (closed) { return false; }
        catch (Exception error) { ShowError(error); return false; }
        finally { busy = false; if (!closed) Refresh(); }
    }
    private async Task Save()
    {
        if (busy || closed || library is null || installed is null || !HasUnsavedChanges ||
            string.IsNullOrWhiteSpace(name.Text) || !draft.Clips.ContainsKey("idle") || pendingPath is not null) return;
        busy = true; preview.SetRunning(false); Refresh();
        try
        {
            var petName = name.Text ?? ""; status.Text = L.T("저장하고 적용하는 중…");
            var package = await Task.Run(() => draft.Save(library, petName));
            if (closed) return;
            if (!draft.IsEditing) draft = await Task.Run(() => new CustomPetDraft(package));
            if (closed) return;
            LibraryChanged?.Invoke();
            await installed(package);
            changed = false; savedName = petName;
            status.Foreground = DesignSystem.Muted; status.Text = L.T("저장 완료");
        }
        catch (Exception error) { ShowError(error); }
        finally { busy = false; if (!closed) Refresh(); }
    }
    private async Task RemovePet()
    {
        if (busy || closed || library is null || !draft.IsEditing) return;
        busy = true; preview.SetRunning(false); Refresh();
        try
        {
            if (await Ui.Confirm(owner, L.T("저장한 펫을 삭제할까요?"),
                L.F("‘{0}’을 앱에서 삭제해요. 가져온 원본 파일은 유지돼요.", savedName), L.T("펫 삭제"), L.T("취소")) != 0 || closed) return;
            var id = draft.Id; var revision = draft.Revision;
            await Task.Run(() => library.Delete(id, revision));
            if (closed) return;
            ResetDraft(); LibraryChanged?.Invoke();
            if (removed is not null)
            {
                try { await removed(id); }
                catch (Exception error) { status.Text = L.F("펫은 삭제됐지만 화면을 갱신하지 못했어요. {0}", Ui.ErrorText(error)); AppPaths.Log(error); }
            }
        }
        catch (Exception error) { ShowError(error); }
        finally { busy = false; if (!closed) Refresh(); }
    }
    private void ClearPreview()
    {
        CancelKeyPick(); previewGeneration++; previewAction = null; completed = false; preview.SetFrames([], true); Refresh();
    }
    private void ShowSelectedAction()
    {
        foreach (var (key, card) in actionCards) card.IsVisible = Equals(selectedAction.SelectedItem, key);
        foreach (var (key, button) in replayButtons) button.IsVisible = Equals(selectedAction.SelectedItem, key);
    }
    private Task Replay(string key) { paused = false; return Preview(key); }
    private async Task AssignPending()
    {
        if (pendingPath is not { } path || action.SelectedItem is not string key) return;
        // Keep the imported file when the replacement is declined so it can go to another action.
        if (!await ConfirmReplace(key, path)) return;
        if (await Assign(key, path))
        {
            pendingPath = null; pending.Text = L.T("동작에 추가했어요.");
            SelectNextEmptyAction(); Refresh();
        }
    }
    private async Task SelectFile(string key)
    {
        if (busy || closed) return;
        try
        {
            var path = await chooseMedia(); if (path is null || closed) return;
            if (await ConfirmReplace(key, path)) await Assign(key, path);
        }
        catch (Exception error) { ShowError(error); }
    }
    // Replacing an action drops the clip it already holds, so name both files and
    // let the safe choice keep the draft, the preview and the create gate untouched.
    private async Task<bool> ConfirmReplace(string key, string path)
    {
        if (busy || closed || !draft.Clips.TryGetValue(key, out var clip)) return true;
        var name = CustomPetDraft.ActionName(key);
        var choice = await Ui.Confirm(owner, L.F("{0} 파일을 바꿀까요?", name),
            L.F("지금은 ‘{0}’ 파일이 들어 있어요. 새로 가져온 ‘{1}’ 파일로 바꾸면 기존 파일은 펫 팩에 담기지 않아요. 다른 동작은 그대로예요.", clip.FileName, Path.GetFileName(path)),
            L.T("바꾸기"), L.T("취소"));
        if (closed) return false;
        if (choice == 0) return true;
        status.Foreground = DesignSystem.Muted; status.Text = L.F("{0}의 기존 파일을 그대로 두었어요.", name);
        return false;
    }
    // Point the picker at an action that still needs a file so the next import
    // does not land on the slot that was just filled.
    private void SelectNextEmptyAction()
    {
        var keys = draft.AvailableActions; var start = Math.Max(action.SelectedIndex, 0);
        for (var offset = 1; offset < keys.Count; offset++)
        {
            var index = (start + offset) % keys.Count;
            if (!draft.Clips.ContainsKey(keys[index])) { action.SelectedIndex = index; return; }
        }
    }
    private async Task<bool> Assign(string key, string path)
    {
        if (busy || closed) return false;
        busy = true; preview.SetRunning(false); Refresh(); status.Text = L.T("파일을 확인하고 있어요…");
        try
        {
            var clip = await PetMediaImporter.Import(path, cancellation.Token);
            if (closed) return false;
            draft.SetClip(key, clip);
            changed = true;
            var bitmap = Ui.Bitmap(clip.Thumbnail);
            if (thumbnailBitmaps.Remove(key, out var previous)) previous.Dispose();
            thumbnailBitmaps[key] = bitmap; thumbnails[key].Source = bitmap;
            status.Foreground = DesignSystem.Muted; status.Text = L.F("{0}에 파일을 넣었어요.", CustomPetDraft.ActionName(key));
            await Preview(key); return true;
        }
        catch (OperationCanceledException) when (closed) { return false; }
        catch (Exception error) { ShowError(error); return false; }
        finally { busy = false; if (!closed) Refresh(); }
    }
    private async Task Preview(string key, int index = 0)
    {
        if (closed || draft.Files(key).ElementAtOrDefault(index) is not { } clip) return;
        CancelKeyPick();
        var request = ++previewGeneration;
        try
        {
            var frames = await Task.Run(clip.LoadFrames, cancellation.Token);
            if (!closed && request == previewGeneration && draft.Files(key).ElementAtOrDefault(index) == clip)
            {
                preview.SetFrames(frames, draft.Playback(key) != 0, pixel: draft.PixelPreview, pingPong: draft.Playback(key) == 2);
                previewAction = key;
                completed = false;
                selecting = true; selectedAction.SelectedItem = key; selecting = false; ShowSelectedAction();
                Refresh();
            }
        }
        catch (OperationCanceledException) when (closed) { }
        catch (Exception error) { ShowError(error); }
    }
    private async Task<bool> Export(bool showCreated = true)
    {
        if (busy || closed) return false;
        busy = true; exporting = true; Refresh(); BusyChanged?.Invoke();
        try
        {
            var path = await chooseOutput(); if (path is null || closed) return false;
            var petName = name.Text ?? "";
            status.Text = L.T("펫 팩을 만들고 검증하고 있어요…");
            // Keep the draft intact until the archive has been written and validated.
            var snapshot = draft.Snapshot();
            await Task.Run(() => snapshot.Export(petName, path));
            if (closed) return false;
            ResetDraft();
            exporting = false;
            status.Foreground = DesignSystem.Muted; status.Text = L.T("펫 팩을 저장했어요.");
            if (showCreated) await created(path);
            return true;
        }
        catch (Exception error) { ShowError(error); return false; }
        finally { busy = exporting = false; if (!closed) { Refresh(); BusyChanged?.Invoke(); } }
    }
    private void ResetDraft()
    {
        CancelKeyPick(); previewGeneration++; previewAction = null; preview.SetFrames([], true);
        populating = true;
        try
        {
            draft = new(); BuildActionSlots();
            action.ItemsSource = selectedAction.ItemsSource = draft.AvailableActions;
            completed = paused = changed = false; selectedAction.SelectedIndex = 0;
            pendingPath = null; pending.Text = ""; action.SelectedIndex = 0; savedName = null; name.Text = "";
        }
        finally { populating = false; }
        Refresh();
    }
    /// <summary>Asks before quitting, or before leaving pet management when <paramref name="leaving"/> is set.</summary>
    internal async Task<bool> CanCloseDraft(bool leaving = false)
    {
        if (busy)
        {
            status.Text = leaving ? L.T("파일 작업이 끝난 뒤 이동해 주세요.") : L.T("파일 작업이 끝난 뒤 종료해 주세요.");
            return false;
        }
        if (!HasUnsavedChanges) return true;
        var canSave = !string.IsNullOrWhiteSpace(name.Text) && draft.Clips.ContainsKey("idle") && pendingPath is null;
        var choice = await Ui.Confirm(owner, L.T("작성 중인 펫을 저장할까요?"),
            canSave ? leaving ? L.T("저장하지 않고 나가면 작성 중인 이름과 행동 배정이 사라져요.") : L.T("저장하지 않고 종료하면 작성 중인 이름과 행동 배정이 사라져요.") :
                L.T("펫 이름과 필수 ‘기본’을 넣고 가져온 파일을 배정하면 저장할 수 있어요. 계속 작성하거나 초안을 버릴 수 있어요."),
            canSave ? leaving ? L.T("저장") : L.T("저장하고 종료") : L.T("계속 작성"), L.T("버리기"), L.T("취소"));
        if (choice == 1) return true;
        if (choice != 0 || !canSave) return false;
        if (!draft.IsEditing) return await Export(showCreated: false);
        await Save(); return !HasUnsavedChanges;
    }
    internal void SetImportEnabled(bool value) => open.IsEnabled = value;
    private void Refresh()
    {
        open.IsEnabled = name.IsEnabled = action.IsEnabled = selectedAction.IsEnabled = !busy;
        pause.IsEnabled = !busy && previewAction is not null && pickingKey is null;
        pause.Content = completed ? L.T("다시 재생") : paused ? L.T("계속 재생") : L.T("일시정지");
        UpdatePlayback();
        pendingCard.IsVisible = pendingPath is not null;
        assign.IsEnabled = !busy && pendingPath is not null;
        create.IsEnabled = !busy && !string.IsNullOrWhiteSpace(name.Text) && draft.Clips.ContainsKey("idle");
        save.IsVisible = library is not null && installed is not null;
        editPet.IsVisible = removePet.IsVisible = draft.IsEditing && library is not null;
        save.IsEnabled = create.IsEnabled && HasUnsavedChanges && pendingPath is null; editPet.IsEnabled = removePet.IsEnabled = !busy;
        foreach (var (key, label) in labels)
        {
            var clip = draft.Clips.GetValueOrDefault(key);
            label.Text = clip?.FileName ?? L.T("파일 없음");
            ToolTip.SetTip(label, clip?.FileName);
            playbackMenus[key].IsEnabled = !busy && clip is not null;
            if (clip is null && thumbnailBitmaps.Remove(key, out var old)) { thumbnails[key].Source = null; old.Dispose(); }
            RefreshFileList(key);
        }
        foreach (var button in actions)
            button.IsEnabled = !busy && (button.Name!.StartsWith("CustomPetFile_") || draft.Clips.ContainsKey(button.Name[(button.Name.IndexOf('_') + 1)..]));
        SyncCleanup(); ShowSelectedAction(); RefreshCardSelection(); BusyChanged?.Invoke();
    }
    private void RefreshCardSelection()
    {
        foreach (var (key, card) in actionCards)
            card.BorderBrush = previewAction == key ? DesignSystem.Cream : DesignSystem.Outline;
    }
    private void ShowError(Exception error)
    {
        AppPaths.Log(error);
        if (closed) return;
        status.Foreground = DesignSystem.Error;
        status.Text = error is InvalidDataException or ArgumentException or InvalidOperationException ? error.Message : Ui.ErrorText(error);
    }
    private Button AsyncButton(string label, Func<Task> action)
    {
        var button = Ui.Action(label);
        button.Click += async (_, _) =>
        {
            button.IsEnabled = false;
            try { await action(); }
            catch (Exception error) { ShowError(error); }
            finally { if (!closed) Refresh(); }
        };
        return button;
    }

    private Border BuildPendingCard()
    {
        var fields = new Grid { ColumnDefinitions = new("*,12,Auto") };
        fields.Children.Add(Ui.Field(L.T("적용할 동작"), action));
        assign.VerticalAlignment = VerticalAlignment.Bottom;
        Grid.SetColumn(assign, 2); fields.Children.Add(assign);
        return Ui.Card(Ui.Column(pending, fields), 12);
    }

    internal static void ConfigureSlotButton(Button button, string path, string label)
    {
        button.Content = new PathIcon
        {
            Data = Geometry.Parse(path), Width = 16, Height = 16
        };
        button.Width = 32; button.Height = 32; button.MinHeight = 32; button.Padding = new Thickness(6);
        button.Classes.Add("compact");
        AutomationProperties.SetName(button, label);
        ToolTip.SetTip(button, label);
        ToolTip.SetShowDelay(button, 500);
    }
}
