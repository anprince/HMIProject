using System.Windows;

namespace Hmi.Studio.Converters;

/// <summary>
/// 把 DataContext 装进一个可被 <c>StaticResource</c> 引用的对象里。
/// 用途：<see cref="System.Windows.Data.CompositeCollection"/> / CollectionContainer 不在可视树里，
/// 也没有继承上下文，直接写 <c>{Binding}</c> 取不到 DataContext（表现是"菜单里一条记录都没有"），
/// 必须先经由本代理转一手。
/// </summary>
public sealed class BindingProxy : Freezable
{
    public static readonly DependencyProperty DataProperty =
        DependencyProperty.Register(nameof(Data), typeof(object), typeof(BindingProxy),
            new UIPropertyMetadata(null));

    public object? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    /// <summary>★ 不要 Freeze：冻结后绑定失效，代理就只剩个空壳。</summary>
    protected override Freezable CreateInstanceCore() => new BindingProxy();
}
