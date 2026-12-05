using Hmi.Core;

namespace Hmi.Controls;

/// <summary>
/// 标准数字键盘画面模板：300×358 内容区，布局与系统小键盘（300×388，含 30px 标题栏）一致。
/// 生成的是一张普通 <see cref="Screen"/>，用户可继续用画面编辑器改布局。
/// </summary>
public static class StandardKeypadTemplate
{
    public const double ScreenWidth = 300;
    public const double ScreenHeight = 358;
    public const double DisplayHeight = 49;

    public static Screen CreateScreen()
    {
        var screen = new Screen
        {
            Name = "数字键盘-标准",
            Width = ScreenWidth,
            Height = ScreenHeight,
            BackgroundColor = new ColorArgb(255, 240, 240, 240),
        };

        screen.Widgets.Add(new KeypadDisplayWidget
        {
            Name = "KeypadDisplay",
            X = 0,
            Y = 0,
            Width = ScreenWidth,
            Height = DisplayHeight,
            FontSize = 26,
            FontFamily = "Consolas",
            FontColor = ColorArgb.White,
            BackgroundColor = new ColorArgb(255, 51, 51, 51),
            TextAlignment = WidgetTextAlignment.Right,
            VerticalAlignment = WidgetVerticalAlignment.Center,
            BorderRadius = 4,
        });

        AddDigitRow(screen, 0, new[] { "7", "8", "9" });
        AddKey(screen, 3, 0, "DEL", FunctionKeyAction.Backspace, "", "KeyDel", 16);
        AddDigitRow(screen, 1, new[] { "4", "5", "6" });
        AddKey(screen, 3, 1, "CLR", FunctionKeyAction.Clear, "", "KeyClr", 16);
        AddDigitRow(screen, 2, new[] { "1", "2", "3" });
        AddKey(screen, 3, 2, "±", FunctionKeyAction.Sign, "", "KeySign", 20);
        AddDigitRow(screen, 3, new[] { "0" });
        AddKey(screen, 1, 3, ".", FunctionKeyAction.Dot, "", "KeyDot", 22);
        AddKey(screen, 2, 3, "←", FunctionKeyAction.CaretLeft, "", "KeyLeft", 14);
        AddKey(screen, 3, 3, "→", FunctionKeyAction.CaretRight, "", "KeyRight", 14);

        AddKey(screen, 0, 4, "取消", FunctionKeyAction.Cancel, "", "KeyCancel", 16,
            width: 146, background: new ColorArgb(255, 224, 85, 85), foreground: ColorArgb.White);
        AddKey(screen, 2, 4, "确认", FunctionKeyAction.Commit, "", "KeyCommit", 16,
            width: 146, background: new ColorArgb(255, 76, 175, 80), foreground: ColorArgb.White);

        return screen;
    }

    private static void AddDigitRow(Screen screen, int row, string[] digits)
    {
        for (var col = 0; col < digits.Length; col++)
        {
            var digit = digits[col];
            AddKey(screen, col, row, digit, FunctionKeyAction.Digit, digit, "Key" + digit, 22);
        }
    }

    private static void AddKey(Screen screen, int column, int row, string label, FunctionKeyAction action,
        string value, string name, double fontSize, double? width = null,
        ColorArgb? background = null, ColorArgb? foreground = null)
    {
        const double cellWidth = 75;
        const double cellHeight = 61.8;
        const double margin = 2;

        var key = new FunctionKeyWidget
        {
            Name = name,
            X = column * cellWidth + margin,
            Y = DisplayHeight + row * cellHeight + margin,
            Width = (width ?? cellWidth) - margin * 2,
            Height = cellHeight - margin * 2,
            Label = label,
            Action = action,
            Value = value,
            FontSize = fontSize,
            BackgroundColor = background ?? new ColorArgb(255, 224, 224, 224),
            FontColor = foreground ?? new ColorArgb(255, 45, 45, 45),
        };

        screen.Widgets.Add(key);
    }
}
