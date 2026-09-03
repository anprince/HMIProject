using System.Text.Json;
using System.Text.Json.Serialization;

namespace Hmi.Core;

public readonly record struct ColorArgb(byte A, byte R, byte G, byte B)
{
    public static readonly ColorArgb Transparent = new(0, 0, 0, 0);
    public static readonly ColorArgb Black       = new(255, 0, 0, 0);
    public static readonly ColorArgb White       = new(255, 255, 255, 255);
    public static readonly ColorArgb Red         = new(255, 255, 0, 0);
    public static readonly ColorArgb Green       = new(255, 0, 255, 0);
    public static readonly ColorArgb Blue        = new(255, 0, 0, 255);
    public static readonly ColorArgb Yellow      = new(255, 255, 255, 0);

    public static ColorArgb FromRgb(byte r, byte g, byte b) => new(255, r, g, b);

    /// <summary>解析 hex 字符串为 ColorArgb，支持 #RGB, #RRGGBB, #AARRGGBB 格式</summary>
    public static ColorArgb Parse(string hex)
    {
        if (string.IsNullOrEmpty(hex))
            throw new ArgumentNullException(nameof(hex));

        var h = hex.TrimStart('#');
        if (h.Length == 3)
        {
            // #RGB → #RRGGBB (each digit doubled)
            var r = FromHexChar(h[0]); r = (byte)(r * 16 + r);
            var g = FromHexChar(h[1]); g = (byte)(g * 16 + g);
            var b = FromHexChar(h[2]); b = (byte)(b * 16 + b);
            return new ColorArgb(255, r, g, b);
        }
        if (h.Length == 6)
        {
            var r = (byte)((FromHexChar(h[0]) << 4) | FromHexChar(h[1]));
            var g = (byte)((FromHexChar(h[2]) << 4) | FromHexChar(h[3]));
            var b = (byte)((FromHexChar(h[4]) << 4) | FromHexChar(h[5]));
            return new ColorArgb(255, r, g, b);
        }
        if (h.Length == 8)
        {
            var a = (byte)((FromHexChar(h[0]) << 4) | FromHexChar(h[1]));
            var r = (byte)((FromHexChar(h[2]) << 4) | FromHexChar(h[3]));
            var g = (byte)((FromHexChar(h[4]) << 4) | FromHexChar(h[5]));
            var b = (byte)((FromHexChar(h[6]) << 4) | FromHexChar(h[7]));
            return new ColorArgb(a, r, g, b);
        }
        throw new FormatException($"Invalid color hex format: '{hex}'. Expected #RGB, #RRGGBB, or #AARRGGBB.");
    }

    private static byte FromHexChar(char c) => c switch
    {
        >= '0' and <= '9' => (byte)(c - '0'),
        >= 'A' and <= 'F' => (byte)(c - 'A' + 10),
        >= 'a' and <= 'f' => (byte)(c - 'a' + 10),
        _ => throw new FormatException($"Invalid hex character: '{c}'")
    };

    /// <summary>输出 hex 字符串：A=255 时输出 #RRGGBB，否则输出 #AARRGGBB</summary>
    public override string ToString() =>
        A == 255 ? $"#{R:X2}{G:X2}{B:X2}" : $"#{A:X2}{R:X2}{G:X2}{B:X2}";
}

/// <summary>ColorArgb 的 JSON 序列化/反序列化转换器，输出/读取 hex 字符串</summary>
public sealed class ColorArgbJsonConverter : JsonConverter<ColorArgb>
{
    public override ColorArgb Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var hex = reader.GetString();
        if (string.IsNullOrEmpty(hex))
            return ColorArgb.Transparent;
        return ColorArgb.Parse(hex);
    }

    public override void Write(Utf8JsonWriter writer, ColorArgb value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value.ToString());
    }
}
