namespace SnipRec.Native;

internal readonly record struct PhysicalRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
    public bool IsEmpty => Width <= 0 || Height <= 0;

    public bool Contains(int px, int py) => px >= X && px < Right && py >= Y && py < Bottom;

    public PhysicalRect ClampTo(PhysicalRect bounds)
    {
        int x = Math.Max(X, bounds.X), y = Math.Max(Y, bounds.Y);
        return new(x, y, Math.Max(0, Math.Min(Right, bounds.Right) - x),
            Math.Max(0, Math.Min(Bottom, bounds.Bottom) - y));
    }

    public PhysicalRect AlignEvenForVideo(int minSize = 16)
    {
        if (IsEmpty) return this;
        int minimum = (Math.Max(1, minSize) + 1) & ~1;
        return this with { Width = Math.Max(minimum, Width & ~1), Height = Math.Max(minimum, Height & ~1) };
    }
}
