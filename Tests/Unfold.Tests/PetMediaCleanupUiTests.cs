using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Unfold.Core;
using Unfold.Desktop;

namespace Unfold.Tests;

[Collection("Timer settings")]
public sealed class PetMediaCleanupUiTests
{
    private const uint Green = 0xFF00B140, White = 0xFFFFFFFF;

    [AvaloniaFact]
    public async Task TheActionCardRemovesAndRestoresTheBackgroundOfItsFile()
    {
        using var temp = new TempDirectory();
        var previous = Environment.GetEnvironmentVariable("UNFOLD_DATA_DIR");
        Environment.SetEnvironmentVariable("UNFOLD_DATA_DIR", temp.Path);
        var pixels = Enumerable.Repeat(Green, 48 * 48).ToArray();
        for (var y = 12; y < 36; y++) for (var x = 12; x < 36; x++) pixels[y * 48 + x] = White;
        var file = Path.Combine(temp.Path, "screen.png"); File.WriteAllBytes(file, ImageCodec.EncodePng(new(48, 48, pixels)));
        var owner = new Window { Width = 860, Height = 800 };
        using var view = new CustomPetView(owner, _ => Task.CompletedTask, chooseMedia: () => Task.FromResult<string?>(file), showHeader: false);
        owner.Content = Ui.PageFrame(owner, view); owner.Show(); Layout(owner);
        try
        {
            var remove = Find<CheckBox>(owner, "CustomPetRemoveBackground_idle");
            Assert.False(remove.IsEnabled); // Nothing to clean before a file is added.
            Click(owner, Find<Button>(owner, "CustomPetFile_idle"));
            await Until(() => !view.IsBusy && view.Draft.Clips.ContainsKey("idle"));
            var original = view.Draft.Clips["idle"];
            Assert.True(remove.IsEnabled); Assert.False(Find<Control>(owner, "CustomPetTolerance_idle").IsEffectivelyVisible);

            remove.IsChecked = true; Layout(owner);
            await Until(() => !view.IsBusy && view.Draft.Processing("idle").RemoveBackground);
            Assert.Equal(Green, view.Draft.Processing("idle").KeyColor);
            Assert.Equal("#00B140", FindKeyText(owner));
            Assert.True(Find<Control>(owner, "CustomPetTolerance_idle").IsEffectivelyVisible);
            Assert.Equal(0u, view.Draft.Clips["idle"].LoadFrames()[0].Image.Pixels[0] >> 24);
            Assert.NotSame(original, view.Draft.Clips["idle"]);

            Find<CheckBox>(owner, "CustomPetAlignFeet_idle").IsChecked = true; Layout(owner);
            await Until(() => !view.IsBusy && view.Draft.Processing("idle").AlignFeet);
            Assert.True(view.Draft.Processing("idle").RemoveBackground);

            Find<Slider>(owner, "CustomPetTolerance_idle").Value = 10; await view.ApplyCleanup("idle");
            Assert.Equal(10, view.Draft.Processing("idle").Tolerance);

            remove.IsChecked = false; Layout(owner);
            await Until(() => !view.IsBusy && !view.Draft.Processing("idle").RemoveBackground);
            Find<CheckBox>(owner, "CustomPetAlignFeet_idle").IsChecked = false; Layout(owner);
            await Until(() => !view.IsBusy && !view.Draft.Processing("idle").IsActive);
            Assert.Same(original, view.Draft.Clips["idle"]);
        }
        finally { owner.Close(); Environment.SetEnvironmentVariable("UNFOLD_DATA_DIR", previous); }
    }

    [AvaloniaFact]
    public async Task TheEyedropperKeysTheColorClickedOnTheOriginalPreview()
    {
        using var temp = new TempDirectory();
        var previous = Environment.GetEnvironmentVariable("UNFOLD_DATA_DIR");
        Environment.SetEnvironmentVariable("UNFOLD_DATA_DIR", temp.Path);
        // A white edge around a green screen: detection keys the edge, the user picks the screen.
        const uint Red = 0xFFD02020;
        var pixels = Enumerable.Repeat(Green, 48 * 48).ToArray();
        for (var i = 0; i < 48; i++) pixels[i] = pixels[47 * 48 + i] = pixels[i * 48] = pixels[i * 48 + 47] = White;
        for (var y = 16; y < 32; y++) for (var x = 16; x < 32; x++) pixels[y * 48 + x] = Red;
        var file = Path.Combine(temp.Path, "framed.png"); File.WriteAllBytes(file, ImageCodec.EncodePng(new(48, 48, pixels)));
        var owner = new Window { Width = 860, Height = 800 };
        using var view = new CustomPetView(owner, _ => Task.CompletedTask, chooseMedia: () => Task.FromResult<string?>(file), showHeader: false);
        owner.Content = Ui.PageFrame(owner, view); owner.Show(); Layout(owner);
        try
        {
            Click(owner, Find<Button>(owner, "CustomPetFile_idle"));
            await Until(() => !view.IsBusy && view.Draft.Clips.ContainsKey("idle"));
            Find<CheckBox>(owner, "CustomPetRemoveBackground_idle").IsChecked = true; Layout(owner);
            await Until(() => !view.IsBusy && view.Draft.Processing("idle").RemoveBackground);
            Assert.Equal(White, view.Draft.Processing("idle").KeyColor);
            var pick = Find<Button>(owner, "CustomPetPickKeyColor_idle");
            Assert.Equal(L.T("배경색 고르기"), Avalonia.Automation.AutomationProperties.GetName(pick));
            var preview = Find<AnimationView>(owner, "CustomPetPreview");
            uint? At(int x, int y) => preview.PixelAt(new Point((x + .5) * preview.Bounds.Width / 48, (y + .5) * preview.Bounds.Height / 48));

            // Picking shows the original frame, so the edge the detected color removed is back under the pointer.
            Assert.Equal(0u, At(0, 0) >> 24);
            Click(owner, pick); await Until(() => pick.Classes.Contains("primary") && At(0, 0) == White);
            Assert.Equal(L.T("미리보기에서 지울 배경색을 눌러 주세요."), Find<TextBlock>(owner, "CustomPetStatus").Text);
            Assert.False(Find<Button>(owner, "PauseCustomPet").IsEnabled);
            // Escape and a second press both leave the settings and return to the cleaned preview.
            owner.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, "");
            owner.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, "");
            await Until(() => !pick.Classes.Contains("primary") && At(0, 0) >> 24 == 0);
            Assert.False(Find<TextBlock>(owner, "CustomPetStatus").IsVisible);
            Click(owner, pick); await Until(() => pick.Classes.Contains("primary"));
            Click(owner, pick); await Until(() => !pick.Classes.Contains("primary") && At(0, 0) >> 24 == 0);
            Assert.Equal(White, view.Draft.Processing("idle").KeyColor);

            // A click on the green screen keys it for the action and cleans the file again.
            Click(owner, pick); await Until(() => pick.Classes.Contains("primary") && At(8, 8) == Green);
            var point = preview.TranslatePoint(new Point(8.5 * preview.Bounds.Width / 48, 8.5 * preview.Bounds.Height / 48), owner)!.Value;
            owner.MouseMove(point); owner.MouseDown(point, MouseButton.Left); owner.MouseUp(point, MouseButton.Left);
            await Until(() => !view.IsBusy && view.Draft.Processing("idle").KeyColor == Green);
            Assert.DoesNotContain("primary", pick.Classes);
            Assert.Equal("#00B140", FindKeyText(owner));
            Assert.Equal(ClipProcessing.DefaultTolerance, view.Draft.Processing("idle").Tolerance);
            var frame = view.Draft.Clips["idle"].LoadFrames()[0].Image;
            Assert.Equal(0u, frame.Pixels[8 * 48 + 8] >> 24);
            Assert.Equal(Red, frame.Pixels[24 * 48 + 24]);
            Assert.Equal(White, frame.Pixels[0]);
            await Until(() => At(8, 8) >> 24 == 0);
        }
        finally { owner.Close(); Environment.SetEnvironmentVariable("UNFOLD_DATA_DIR", previous); }
    }

    private static string FindKeyText(Window owner) =>
        Find<Control>(owner, "CustomPetCleanup_idle").GetVisualDescendants().OfType<TextBlock>().Single(text => text.Text?.StartsWith('#') == true).Text!;

    private static T Find<T>(Control root, string name) where T : Control => root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
    private static void Layout(Window window) { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); }
    private static void Click(Window window, Control control)
    {
        Layout(window);
        var position = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseMove(position); window.MouseDown(position, MouseButton.Left); window.MouseUp(position, MouseButton.Left);
        Layout(window);
    }
    private static async Task Until(Func<bool> predicate)
    {
        for (var i = 0; i < 500 && !predicate(); i++) { await Task.Delay(10, TestContext.Current.CancellationToken); Dispatcher.UIThread.RunJobs(); }
        Assert.True(predicate());
    }
}
