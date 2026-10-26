using Avalonia;

namespace Unfold.Desktop;

internal readonly record struct PetPose(double ScaleX, double ScaleY, double Lift)
{
    public const double LiftDelay = .22;
    public static PetPose Neutral => new(1, 1, 0);
}

/// <summary>Physical-pixel movement bounded by the whole pet-and-bubble window.</summary>
internal sealed class PetWanderMotion(Random random)
{
    private Point? exact, target;
    private PixelPoint? previous;
    public bool FacingLeft { get; private set; }
    public void Reset() { exact = target = null; previous = null; FacingLeft = false; }
    public PixelPoint Step(PixelPoint position, Size windowSize, PixelRect work, double scale, double seconds) =>
        Step(position, new PixelRect(work.X, work.Y, Math.Max(0, work.Width - (int)Math.Ceiling(windowSize.Width * scale)),
            Math.Max(0, work.Height - (int)Math.Ceiling(windowSize.Height * scale))), scale, seconds);

    /// <summary>Walks inside a window top-left range whose Right/Bottom are the largest X/Y.</summary>
    public PixelPoint Step(PixelPoint position, PixelRect bounds, double scale, double seconds)
    {
        var work = bounds; var maxX = bounds.Right; var maxY = bounds.Bottom;
        var clamped = new PixelPoint(Math.Clamp(position.X, work.X, maxX), Math.Clamp(position.Y, work.Y, maxY));
        if (!double.IsFinite(seconds) || seconds <= 0 || seconds > .25) return clamped;
        if (previous != position || exact is null) exact = new Point(clamped.X, clamped.Y);
        if (target is { } oldTarget) target = new Point(Math.Clamp(oldTarget.X, work.X, maxX), Math.Clamp(oldTarget.Y, work.Y, maxY));
        if (target is null || ((Vector)(target.Value - exact.Value)).Length < 2)
            target = new Point(work.X + random.NextDouble() * (maxX - work.X), work.Y + random.NextDouble() * (maxY - work.Y));
        var delta = (Vector)(target.Value - exact.Value);
        if (Math.Abs(delta.X) > 1) FacingLeft = delta.X < 0;
        if (delta.Length > 0) exact += delta / delta.Length * Math.Min(delta.Length, seconds * 28 * scale);
        var next = new PixelPoint(Math.Clamp((int)Math.Round(exact.Value.X), work.X, maxX),
            Math.Clamp((int)Math.Round(exact.Value.Y), work.Y, maxY));
        previous = next; return next;
    }
}
