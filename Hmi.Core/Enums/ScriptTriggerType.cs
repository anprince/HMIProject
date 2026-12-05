namespace Hmi.Core;

/// <summary>脚本触发器类型</summary>
public enum ScriptTriggerType
{
    /// <summary>变量值变化时触发（TriggerCondition 为 Tag 名称）</summary>
    OnTagChange,

    /// <summary>定时触发（TriggerCondition 为周期毫秒数，独立 PeriodicTimer）</summary>
    OnTimer,

    /// <summary>画面加载时触发（TriggerCondition 为 ScreenId）</summary>
    OnScreenLoad,

    /// <summary>画面卸载时触发（TriggerCondition 为 ScreenId）</summary>
    OnScreenUnload,

    /// <summary>按钮点击时触发（TriggerCondition 为 WidgetId）</summary>
    OnButtonClick,

    /// <summary>工程加载时触发（TriggerCondition 为空）</summary>
    OnProjectLoad,

    /// <summary>工程退出时触发（TriggerCondition 为空）</summary>
    OnProjectUnload,

    /// <summary>
    /// 子程序脚本：不自主触发，供其他脚本以函数形式调用（预留值）。
    /// 注意：本枚举按数字序列化进 .hproj（ProjectService 未启用 JsonStringEnumConverter），
    /// 只允许在末尾追加新值，插入中间位置会改变既有工程的语义。
    /// </summary>
    Function,
}
