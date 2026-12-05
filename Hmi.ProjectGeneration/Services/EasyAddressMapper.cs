using System.Globalization;
using System.Text.RegularExpressions;

namespace Hmi.ProjectGeneration.Services;

/// <summary>
/// AutoShop 绝对变量地址 → 汇川 Easy 原生协议地址。
/// 规则来自对 HMI 导出变量表与 PLC 变量表的交叉核对：
///   0X2100006（位）  = UB2100006
///   0X2101020（字）  = UW2101020
///   0X100000（位）   = UB0100000
///   0X400000（字）   = UW0400000
/// InovanceEasyNet 的 AnalysisAddressBytes 已验证接受 UB/UW + 十六进制地址。
/// </summary>
public sealed partial class EasyAddressMapper : IAbsoluteAddressMapper
{
    private readonly string _bitPrefix;
    private readonly string _wordPrefix;
    private readonly int _hexPad;
    private readonly IReadOnlyDictionary<string, string> _overrides;

    [GeneratedRegex(@"^(UB|UW)[0-9A-F]{1,8}$", RegexOptions.Compiled | RegexOptions.IgnoreCase)]
    private static partial Regex EasyAddressRegex();

    [GeneratedRegex(@"^0X([0-9A-Fa-f]{1,8})$", RegexOptions.Compiled)]
    private static partial Regex AbsoluteAddressRegex();

    public EasyAddressMapper(string bitPrefix, string wordPrefix, int hexPad,
        IReadOnlyDictionary<string, string>? overrides = null)
    {
        _bitPrefix = string.IsNullOrWhiteSpace(bitPrefix) ? "UB" : bitPrefix.Trim().ToUpperInvariant();
        _wordPrefix = string.IsNullOrWhiteSpace(wordPrefix) ? "UW" : wordPrefix.Trim().ToUpperInvariant();
        _hexPad = Math.Clamp(hexPad, 1, 8);
        _overrides = overrides ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>绝对地址 → Easy 地址；bitWidth=1 用位前缀，其余用字前缀。</summary>
    public bool TryMap(string absoluteAddress, int bitWidth, out string easyAddress, out string? error)
    {
        easyAddress = string.Empty;
        error = null;

        if (string.IsNullOrWhiteSpace(absoluteAddress))
        {
            error = "地址为空";
            return false;
        }

        var raw = absoluteAddress.Trim();
        if (_overrides.TryGetValue(raw, out var overridden) && EasyAddressRegex().IsMatch(overridden.Trim()))
        {
            easyAddress = overridden.Trim().ToUpperInvariant();
            return true;
        }

        var match = AbsoluteAddressRegex().Match(raw);
        if (!match.Success)
        {
            error = $"不是 AutoShop 绝对地址：{raw}";
            return false;
        }

        var hex = match.Groups[1].Value.ToUpperInvariant();
        if (hex.Length > _hexPad)
        {
            error = $"地址超过 {_hexPad} 位十六进制：{raw}";
            return false;
        }

        var prefix = bitWidth == 1 ? _bitPrefix : _wordPrefix;
        easyAddress = prefix + hex.PadLeft(_hexPad, '0');
        return true;
    }

    /// <summary>把 HMI 导出表里的 "UB 2100CCF" / "UB-0101770" 归一为 "UB2100CCF" / "UB0101770"。</summary>
    public static string NormalizeHmiAddress(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var compact = raw.Trim().Replace(" ", "").Replace("-", "").ToUpperInvariant();
        var match = Regex.Match(compact, @"^(UB|UW)([0-9A-F]+)$");
        if (!match.Success) return compact;
        return match.Groups[1].Value + match.Groups[2].Value.PadLeft(7, '0');
    }

    /// <summary>校验一个 Easy 地址是否可交给 InovanceEasyNet。</summary>
    public static bool IsWellFormed(string address) => EasyAddressRegex().IsMatch(address);

    // ─── IAbsoluteAddressMapper ───

    bool IAbsoluteAddressMapper.IsWellFormed(string address) => IsWellFormed(address);

    /// <summary>Easy 原生协议的 UB/UW 是「绝对地址」直读，不存在按位打包的位区概念。</summary>
    bool IAbsoluteAddressMapper.IsBitArea(string absoluteAddress) => false;

    /// <summary>Easy 原生协议不做数组展开（绝对地址直读），返回 0 表示不适用。</summary>
    int IAbsoluteAddressMapper.ElementStride(string absoluteAddress) => 0;

    string IAbsoluteAddressMapper.Describe()
        => $"AutoShop 绝对地址 → Easy 原生地址：位变量 {_bitPrefix}+{_hexPad} 位十六进制，字变量 {_wordPrefix}+{_hexPad} 位十六进制。";

    public static int InferBitWidth(string? text, int fallback = 16)
        => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value > 0
            ? value
            : fallback;
}
