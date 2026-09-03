namespace Hmi.Core;

public readonly record struct SizeD(double Width, double Height)
{
    public static readonly SizeD Empty = new(0, 0);
    public override string ToString() => $"{Width:F0}×{Height:F0}";
}
