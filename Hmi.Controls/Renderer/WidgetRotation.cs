using Hmi.Core;

namespace Hmi.Controls;

/// <summary>
/// 控件旋转能力判断的统一入口。
/// 属性面板、旋转手柄、拖拽旋转、顶点编辑三处共用此判断，避免各处理硬编码类型清单造成漂移。
/// </summary>
public static class WidgetRotation
{
    /// <summary>
    /// 判断控件是否具备旋转能力。
    /// 统一几何语义后，顶点型图元（直线/折线/多边形/圆弧）的顶点被约束在 [0,Width]×[0,Height] 内，
    /// 旋转中心（= 包围盒中心）恒定，旋转与顶点编辑/包围盒逻辑不再冲突，
    /// 因此所有实现 <see cref="IRotatable"/> 的控件均可旋转，一视同仁，无需类型黑名单。
    /// </summary>
    public static bool SupportsRotation(Widget w)
        => SupportsRotation(w.GetType());

    /// <summary>按控件类型判断是否具备旋转能力（纯接口判断）</summary>
    public static bool SupportsRotation(Type type)
        => typeof(IRotatable).IsAssignableFrom(type);
}
