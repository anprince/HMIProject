namespace Hmi.Core;

/// <summary>
/// 旋转能力标记接口。
/// 实现该接口的控件表示"具备绕中心旋转"的布局能力，UI 层会为其暴露旋转属性、旋转手柄与拖拽旋转交互。
/// <see cref="Widget"/> 基类默认实现（即默认所有控件可旋转）。
/// 顶点型图元（直线/折线/多边形/圆弧）的几何形状由自身参数（端点/顶点/角度）决定，
/// 旋转与顶点编辑、包围盒自动扩展逻辑冲突，因此这些图元通过 <see cref="SupportsRotation"/> 被排除旋转能力。
/// </summary>
public interface IRotatable
{
    /// <summary>旋转角度（度），绕控件几何中心旋转</summary>
    double Rotation { get; set; }
}
