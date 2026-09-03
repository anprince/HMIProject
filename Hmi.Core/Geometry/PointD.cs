namespace Hmi.Core;

/// <summary>设备无关点（double 精度）</summary>
public readonly record struct PointD(double X, double Y)
{
    public static readonly PointD Zero = new(0, 0);

    public static PointD operator +(PointD a, PointD b) => new(a.X + b.X, a.Y + b.Y);
    public static PointD operator -(PointD a, PointD b) => new(a.X - b.X, a.Y - b.Y);
    public override string ToString() => $"({X:F1}, {Y:F1})";

    /// <summary>解析坐标字符串，支持 "(x, y)" 或 "x, y" 两种格式。</summary>
    public static bool TryParse(string? s, out PointD point)
    {
        point = Zero;
        if (string.IsNullOrWhiteSpace(s)) return false;
        var text = s.Trim().Trim('(', ')');
        var parts = text.Split(new[] { ',', '，', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2) return false;
        if (!double.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double x)) return false;
        if (!double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double y)) return false;
        point = new PointD(x, y);
        return true;
    }
}
