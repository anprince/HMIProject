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
}
