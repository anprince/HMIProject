namespace Hmi.ProjectGeneration.Services;

/// <summary>
/// AutoShop 绝对地址（<c>0X…</c>）→ 标签地址的映射策略。
/// <para>
/// 两套实现：<see cref="EasyAddressMapper"/>（Easy 原生协议的 <c>UB/UW</c> 地址）与
/// <see cref="ModbusAddressMapper"/>（Modbus 的 <c>X/Y/M/B/D/R</c> 软元件名）。
/// 导入器只依赖本接口，协议切换不触碰解析逻辑。
/// </para>
/// </summary>
public interface IAbsoluteAddressMapper
{
    /// <summary>绝对地址 + 位宽 → 标签地址；失败时给出可读原因。</summary>
    bool TryMap(string absoluteAddress, int bitWidth, out string address, out string? error);

    /// <summary>校验已生成的标签地址是否符合当前协议的地址语法。</summary>
    bool IsWellFormed(string address);

    /// <summary>
    /// 绝对地址是否落在「位区」（1 个地址单位 = 1 个位）。
    /// 位区里的位宽 &gt; 1 变量是多个点打包存放，需要导入器按位展开。
    /// </summary>
    bool IsBitArea(string absoluteAddress);

    /// <summary>
    /// 数组相邻元素在绝对地址空间中的步长（单位个数）。
    /// 位区返回 1，字区返回 1 个寄存器的单位数（汇川为 16）；Easy 原生协议不适用时返回 0。
    /// </summary>
    int ElementStride(string absoluteAddress);

    /// <summary>映射规则的一句话描述，供校验清单/控制台输出。</summary>
    string Describe();
}
