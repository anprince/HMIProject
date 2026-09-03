namespace Hmi.Core;

public readonly record struct RectD(double X, double Y, double Width, double Height)
{
    public static readonly RectD Empty = new(0, 0, 0, 0);
    public PointD Location => new(X, Y);
    public SizeD Size => new(Width, Height);
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public bool Contains(PointD pt) => pt.X >= X && pt.X <= Right && pt.Y >= Y && pt.Y <= Bottom;
    public override string ToString() => $"({X:F1},{Y:F1},{Width:F1},{Height:F1})";
}
