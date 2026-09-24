using System.Text;

namespace Hmi.Controls;

/// <summary>
/// 列表行集合签名。
/// <para>
/// 报警列表 / 事件列表在运行时每 200ms 被刷新一次，原先每次都 <c>Items.Clear()</c> 后重填：
/// 既反复分配视觉元素，又把 <c>SelectedItem</c> 清空（依赖选中项的双击确认因此长期失效）。
/// 调用方用本签名判断"本帧内容是否与上帧相同"，相同就整段跳过重建。
/// </para>
/// </summary>
public static class RowListSignature
{
    /// <summary>
    /// 构造签名。<paramref name="rowKeys"/> 每行一个键（应包含决定行外观的全部字段，
    /// 如 Id/时间/优先级/消息/确认状态），<paramref name="extra"/> 放影响整表外观的参数（字号、行高等）。
    /// </summary>
    public static string Build(IEnumerable<string> rowKeys, string? extra = null)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrEmpty(extra))
            sb.Append(extra).Append('\u0001');
        foreach (var key in rowKeys)
            sb.Append(key).Append('\u0002');
        return sb.ToString();
    }
}
