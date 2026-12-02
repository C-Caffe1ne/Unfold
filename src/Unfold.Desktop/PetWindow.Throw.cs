using System.Diagnostics;
using Avalonia;

namespace Unfold.Desktop;

public sealed partial class PetWindow
{
    private readonly PetThrowMotion throwMotion = new();
    private readonly Stopwatch motionStopwatch = Stopwatch.StartNew();
    private bool springDrag;
    internal Func<TimeSpan>? MotionClock { get; set; }
    internal Func<bool> ReduceMotion { get; set; } = MotionPreference.IsReduced;
    internal bool IsThrown => throwMotion.IsFlying;
    private TimeSpan MotionNow => MotionClock?.Invoke() ?? motionStopwatch.Elapsed;
    // Diagnostics compare exact window positions; reduce-motion keeps the original direct drag.
    private bool MotionAllowed => !runtime.DiagnosticMode && !ReduceMotion();

    /// <summary>Placement bounds over every screen together: the pet stops at the desktop's outer edges while
    /// dragged, crosses between monitors freely, and settles on one screen when released.</summary>
    private PixelRect DragBounds()
    {
        var areas = Screens.All.Select(screen => PlacementArea(screen.Bounds, screen.WorkingArea, OperatingSystem.IsMacOS())).ToArray();
        if (areas.Length == 0) return PlacementBounds();
        var left = areas.Min(area => area.X); var top = areas.Min(area => area.Y);
        return PlacementBounds(new PixelRect(left, top, areas.Max(area => area.Right) - left, areas.Max(area => area.Bottom) - top));
    }

    private void BeginThrowTracking(PixelPoint pointer)
    {
        throwMotion.Cancel();
        springDrag = MotionAllowed;
        throwMotion.Begin(PetAnchor, new(pointer.X, pointer.Y), MotionNow);
    }

    private void TrackDrag(PixelPoint pointer, PixelPoint? target)
    {
        // Pushing past an edge leaves the pet at the edge, so releasing there has nothing to correct.
        if (target is { } wanted) target = Clamp(wanted, DragBounds());
        throwMotion.Track(target ?? throwMotion.Target, new(pointer.X, pointer.Y), MotionNow);
        if (target is { } direct && !springDrag) Position = direct;
    }

    /// <summary>Returns true when the release became a throw; the rest of the release runs after landing.</summary>
    private bool ReleaseDrag(bool dragged)
    {
        if (dragged && springDrag && MotionAllowed && throwMotion.Release(MotionNow, DesktopScaling, DragBounds())) return true;
        throwMotion.Settle();
        if (dragged) Position = throwMotion.Target;
        return false;
    }

    internal void AdvanceThrow(double seconds)
    {
        if (down is not null)
        {
            if (springDrag && dragging) Position = throwMotion.Follow(seconds);
            return;
        }
        if (!throwMotion.IsFlying) return;
        var (position, landed) = throwMotion.Fly(PlacementBounds(), seconds, DesktopScaling);
        Position = position;
        if (landed) _ = CompleteRelease(clicked: false);
    }

    private async Task CompleteRelease(bool clicked)
    {
        ClampPosition(); runtime.SavePosition(PetAnchor);
        var handled = ReleaseCompanionPress(clicked);
        RefreshSpeech();
        if (!HasOriginalBehavior && runtime.Selected?.Manifest.Animations.ContainsKey("pointerUp") == true) await React("pointerUp");
        else
        {
            if (!HasOriginalBehavior && ActiveAnimation == "pointerDown") await ResumeMediaPointerReaction(InvalidatePlayback());
            if (clicked && !handled) await React();
        }
    }
}
