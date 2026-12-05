using System.Collections;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Hmi.Core;

namespace Hmi.Controls;

/// <summary>标记字符串属性显示文件浏览按钮，可指定文件过滤器</summary>
[AttributeUsage(AttributeTargets.Property)]
public class HasBrowseButtonAttribute : Attribute
{
    /// <summary>文件过滤器（WPF OpenFileDialog 格式："描述|*.ext"）</summary>
    public string Filter { get; set; } = "All Files|*.*";
}

/// <summary>文件浏览请求事件参数（路由事件）</summary>
public class FileBrowseEventArgs : RoutedEventArgs
{
    public string Filter { get; }
    public string FileName { get; }
    public string? SelectedPath { get; set; }

    public FileBrowseEventArgs(RoutedEvent routedEvent, string filter, string fileName)
        : base(routedEvent)
    {
        Filter = filter;
        FileName = fileName;
    }
}

/// <summary>变量(Tag)选择请求事件参数（路由事件）——由宿主层弹出搜索选择窗口处理。Tag 值为 FullName（分组.变量名）。</summary>
public class TagPickerEventArgs : RoutedEventArgs
{
    /// <summary>可选的完整 TagItem 列表（宿主可用它，也可自行从数据源获取）</summary>
    public IEnumerable<TagItem>? TagList { get; }

    /// <summary>当前已绑定的 Tag（FullName，回填到弹窗作为初始值）</summary>
    public string? CurrentTag { get; }

    /// <summary>宿主弹窗后写回的被选中 Tag（FullName）；null 表示取消/未修改</summary>
    public string? SelectedTag { get; set; }

    public TagPickerEventArgs(RoutedEvent routedEvent, IEnumerable<TagItem>? tagList, string? currentTag)
        : base(routedEvent)
    {
        TagList = tagList;
        CurrentTag = currentTag;
    }
}

/// <summary>
/// 词条 Key 新建请求（路由事件）——宿主负责把 Key 写进工程语言表，然后回填控件的 *Key 属性。
/// </summary>
public class LanguageKeyCreateEventArgs : RoutedEventArgs
{
    /// <summary>触发新建的属性行（宿主用它的 Value 写回 Key，走上正常的属性改动通道）。</summary>
    public PropertyItem Item { get; }

    /// <summary>按 <c>画面名.控件名.用途</c> 约定生成、且当前不存在的建议 Key。</summary>
    public string Key { get; }

    public LanguageKeyCreateEventArgs(RoutedEvent routedEvent, PropertyItem item, string key)
        : base(routedEvent)
    {
        Item = item;
        Key = key;
    }
}

/// <summary>PropertyGrid 的内部事件宿主接口，解耦 PropertyItem 对 PropertyGrid 的循环依赖</summary>
internal interface IPropertyGridOwner
{
    void OnPropertyValueChanging(PropertyValueChangingEventArgs e);
}

/// <summary>Hex 颜色字符串 / ColorArgb → Brush 转换器（用于 ColorEditor 色块）</summary>
public class StringToBrushConverter : IValueConverter
{
    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is ColorArgb ca)
        {
            return new SolidColorBrush(new Color { A = ca.A, R = ca.R, G = ca.G, B = ca.B });
        }
        if (value is string hex && !string.IsNullOrEmpty(hex))
        {
            try
            {
                var color = (Color)ColorConverter.ConvertFromString(hex);
                return new SolidColorBrush(color);
            }
            catch { }
        }
        return new SolidColorBrush(Colors.Transparent);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotImplementedException();
}

/// <summary>PropertyGrid 属性值即将改变时的事件参数</summary>
public class PropertyValueChangingEventArgs : EventArgs
{
    public string PropertyName { get; }
    public object? OldValue { get; }
    public object? NewValue { get; }
    public PropertyInfo PropertyInfo { get; }
    public bool Handled { get; set; }

    public PropertyValueChangingEventArgs(string propertyName, PropertyInfo propInfo, object? oldValue, object? newValue)
    {
        PropertyName = propertyName;
        PropertyInfo = propInfo;
        OldValue = oldValue;
        NewValue = newValue;
    }
}

/// <summary>
/// WPF 自定义 PropertyGrid 控件。基于反射读取对象的公有属性，按 Category 分组显示。
/// </summary>
public partial class PropertyGrid : UserControl, IPropertyGridOwner
{
    public static readonly DependencyProperty TargetObjectProperty =
        DependencyProperty.Register(nameof(TargetObject), typeof(object), typeof(PropertyGrid),
            new PropertyMetadata(null, OnTargetObjectChanged));

    public object TargetObject
    {
        get => GetValue(TargetObjectProperty);
        set => SetValue(TargetObjectProperty, value);
    }

    public static readonly DependencyProperty FileFilterProperty =
        DependencyProperty.Register(nameof(FileFilter), typeof(string), typeof(PropertyGrid),
            new PropertyMetadata("All Files|*.*"));

    public string FileFilter
    {
        get => (string)GetValue(FileFilterProperty);
        set => SetValue(FileFilterProperty, value);
    }

    public static readonly DependencyProperty ShowDescriptionBarProperty =
        DependencyProperty.Register(nameof(ShowDescriptionBar), typeof(bool), typeof(PropertyGrid),
            new PropertyMetadata(true));

    public bool ShowDescriptionBar
    {
        get => (bool)GetValue(ShowDescriptionBarProperty);
        set => SetValue(ShowDescriptionBarProperty, value);
    }

    public static readonly DependencyProperty ShowLabelsProperty =
        DependencyProperty.Register(nameof(ShowLabels), typeof(bool), typeof(PropertyGrid),
            new PropertyMetadata(true));

    public bool ShowLabels
    {
        get => (bool)GetValue(ShowLabelsProperty);
        set => SetValue(ShowLabelsProperty, value);
    }

    public static readonly DependencyProperty NestLevelProperty =
        DependencyProperty.Register(nameof(NestLevel), typeof(int), typeof(PropertyGrid),
            new PropertyMetadata(0));

    public int NestLevel
    {
        get => (int)GetValue(NestLevelProperty);
        set => SetValue(NestLevelProperty, value);
    }

    public static readonly DependencyProperty RefreshTriggerProperty =
        DependencyProperty.Register(nameof(RefreshTrigger), typeof(int), typeof(PropertyGrid),
            new PropertyMetadata(0, OnRefreshTriggerChanged));

    public int RefreshTrigger
    {
        get => (int)GetValue(RefreshTriggerProperty);
        set => SetValue(RefreshTriggerProperty, value);
    }

    private static void OnRefreshTriggerChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if ((int)e.NewValue != (int)e.OldValue)
            ((PropertyGrid)d).Refresh();
    }

    public static readonly DependencyProperty SchemaProperty =
        DependencyProperty.Register(nameof(Schema), typeof(WidgetSchema), typeof(PropertyGrid),
            new PropertyMetadata(null, OnSchemaChanged));

    public WidgetSchema? Schema
    {
        get => (WidgetSchema?)GetValue(SchemaProperty);
        set => SetValue(SchemaProperty, value);
    }

    public static readonly DependencyProperty DeviceListSourceProperty =
        DependencyProperty.Register(nameof(DeviceListSource), typeof(IEnumerable<DeviceOption>), typeof(PropertyGrid),
            new PropertyMetadata(null));

    public IEnumerable<DeviceOption>? DeviceListSource
    {
        get => (IEnumerable<DeviceOption>?)GetValue(DeviceListSourceProperty);
        set => SetValue(DeviceListSourceProperty, value);
    }

    public static readonly DependencyProperty ScreenListSourceProperty =
        DependencyProperty.Register(nameof(ScreenListSource), typeof(IEnumerable<ScreenDisplayItem>), typeof(PropertyGrid),
            new PropertyMetadata(null));

    public IEnumerable<ScreenDisplayItem>? ScreenListSource
    {
        get => (IEnumerable<ScreenDisplayItem>?)GetValue(ScreenListSourceProperty);
        set => SetValue(ScreenListSourceProperty, value);
    }

    public static readonly DependencyProperty TagListSourceProperty =
        DependencyProperty.Register(nameof(TagListSource), typeof(IEnumerable<TagItem>), typeof(PropertyGrid),
            new PropertyMetadata(null, OnTagListSourceChanged));

    /// <summary>可用的 TagItem 列表（显示分组.变量名，存储 FullName），供 TagSelector 下拉（绑定变量）选择/过滤</summary>
    public IEnumerable<TagItem>? TagListSource
    {
        get => (IEnumerable<TagItem>?)GetValue(TagListSourceProperty);
        set => SetValue(TagListSourceProperty, value);
    }

    /// <summary>TagListSource 变更时清除 TagSelector 的缓存，避免引用过期集合实例。</summary>
    private static void OnTagListSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is PropertyGrid pg)
            pg._tagAllItems = null;
    }

    public static readonly DependencyProperty LanguageKeysSourceProperty =
        DependencyProperty.Register(nameof(LanguageKeysSource), typeof(IEnumerable<string>), typeof(PropertyGrid),
            new PropertyMetadata(null, OnLanguageKeysSourceChanged));

    /// <summary>
    /// 可用词条 Key（属性面板 LangKey 编辑器的下拉数据源）。由宿主（Studio）注入工程语言表的 key 并集。
    /// </summary>
    public IEnumerable<string>? LanguageKeysSource
    {
        get => (IEnumerable<string>?)GetValue(LanguageKeysSourceProperty);
        set => SetValue(LanguageKeysSourceProperty, value);
    }

    private static void OnLanguageKeysSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        // 词条列表变了（翻译管理新增/删除 key）→ 重建属性行，让下拉拿到新数据源
        if (d is PropertyGrid pg && pg.TargetObject != null)
            pg.RebuildProperties(pg.TargetObject);
    }

    public static readonly DependencyProperty LanguageKeySuggestionProperty =
        DependencyProperty.Register(nameof(LanguageKeySuggestion), typeof(Func<string, string?>), typeof(PropertyGrid),
            new PropertyMetadata(null));

    /// <summary>
    /// 新建词条 Key 的建议器：入参属性名（如 <c>TextKey</c>），返回建议 Key；
    /// 返回 null 表示宿主不支持自动命名（"＋"按钮点击无效）。
    /// </summary>
    public Func<string, string?>? LanguageKeySuggestion
    {
        get => (Func<string, string?>?)GetValue(LanguageKeySuggestionProperty);
        set => SetValue(LanguageKeySuggestionProperty, value);
    }

    public static readonly DependencyProperty FilterTextProperty =
        DependencyProperty.Register(nameof(FilterText), typeof(string), typeof(PropertyGrid),
            new PropertyMetadata("", OnFilterTextChanged));

    /// <summary>属性搜索过滤文本 —— 空字符串或空表示不过滤，显示全部属性</summary>
    public string FilterText
    {
        get => (string)GetValue(FilterTextProperty);
        set => SetValue(FilterTextProperty, value);
    }

    private static void OnFilterTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        ((PropertyGrid)d).ApplyPropertyFilter((string)e.NewValue);
    }

    private void ApplyPropertyFilter(string filterText)
    {
        if (PropertyItemsControl.ItemsSource is ListCollectionView view)
        {
            var filter = string.IsNullOrWhiteSpace(filterText) ? null : filterText.Trim();
            if (filter == null)
                view.Filter = null; // 清除过滤，显示全部
            else
                view.Filter = item =>
                {
                    if (item is PropertyItem pi)
                        return pi.DisplayName?.Contains(filter, StringComparison.OrdinalIgnoreCase) == true
                            || pi.Category?.Contains(filter, StringComparison.OrdinalIgnoreCase) == true
                            || pi.Description?.Contains(filter, StringComparison.OrdinalIgnoreCase) == true;
                    return true;
                };
        }
    }

    private static void OnSchemaChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var grid = (PropertyGrid)d;
        if (grid.TargetObject != null)
            grid.RebuildProperties(grid.TargetObject);
    }

    /// <summary>Widget DataSource 联动条件可见性映射（键=属性名，值=计算可见性的 lambda）</summary>
    private static readonly Dictionary<string, Func<Widget, bool>> DataSourceVisibilityMap = new()
    {
        { nameof(IHasDataBinding.DirectAddress),   w => w is IHasDataBinding d && d.DataSource == DataSourceType.DirectAddress },
        { nameof(IHasDataBinding.DirectDataType),  w => w is IHasDataBinding d && d.DataSource == DataSourceType.DirectAddress },
        { nameof(IHasDataBinding.DirectDeviceId),  w => w is IHasDataBinding d && d.DataSource == DataSourceType.DirectAddress },
        { nameof(IHasDataBinding.DirectAddressOffset),    w => w is IHasDataBinding d && d.DataSource == DataSourceType.DirectAddress },
        { nameof(IHasDataBinding.DirectAddressOffsetTag), w => w is IHasDataBinding d && d.DataSource == DataSourceType.DirectAddress },
        { nameof(IHasDataBinding.TagName),         w => w is IHasDataBinding d && d.DataSource == DataSourceType.Variable },

        // ── ImageWidget SourceType 联动 ──
        { nameof(ImageWidget.Source),     w => w is ImageWidget iw && iw.SourceType == ImageSourceType.File },
        { nameof(ImageWidget.Stretch),    w => w is ImageWidget iw && iw.SourceType != ImageSourceType.Icon },
        { nameof(ImageWidget.IconGlyph),  w => w is ImageWidget iw && iw.SourceType == ImageSourceType.Icon },
        { nameof(ImageWidget.IconColor),  w => w is ImageWidget iw && iw.SourceType == ImageSourceType.Icon },
        { nameof(ImageWidget.IconFont),   w => w is ImageWidget iw && iw.SourceType == ImageSourceType.Icon },
    };

    public PropertyGrid()
    {
        InitializeComponent();
    }

    /// <summary>属性值即将改变时触发，订阅方可设置 Handled=true 自行处理写入</summary>
    public event EventHandler<PropertyValueChangingEventArgs>? PropertyValueChanging;

    void IPropertyGridOwner.OnPropertyValueChanging(PropertyValueChangingEventArgs e)
    {
        PropertyValueChanging?.Invoke(this, e);
    }

    /// <summary>文件浏览请求路由事件（由宿主层注入 IFileDialogService 处理）</summary>
    public static readonly RoutedEvent FileBrowseRequestedEvent =
        EventManager.RegisterRoutedEvent(nameof(FileBrowseRequested), RoutingStrategy.Bubble,
            typeof(EventHandler<FileBrowseEventArgs>), typeof(PropertyGrid));

    public event EventHandler<FileBrowseEventArgs> FileBrowseRequested
    {
        add => AddHandler(FileBrowseRequestedEvent, value);
        remove => RemoveHandler(FileBrowseRequestedEvent, value);
    }

    /// <summary>变量(Tag)选择请求路由事件（由宿主层弹出搜索选择窗口处理）</summary>
    public static readonly RoutedEvent TagPickerRequestedEvent =
        EventManager.RegisterRoutedEvent(nameof(TagPickerRequested), RoutingStrategy.Bubble,
            typeof(EventHandler<TagPickerEventArgs>), typeof(PropertyGrid));

    public event EventHandler<TagPickerEventArgs> TagPickerRequested
    {
        add => AddHandler(TagPickerRequestedEvent, value);
        remove => RemoveHandler(TagPickerRequestedEvent, value);
    }

    /// <summary>词条 Key 新建请求路由事件（由宿主层把 Key 写进工程语言表）</summary>
    public static readonly RoutedEvent LanguageKeyCreateRequestedEvent =
        EventManager.RegisterRoutedEvent(nameof(LanguageKeyCreateRequested), RoutingStrategy.Bubble,
            typeof(EventHandler<LanguageKeyCreateEventArgs>), typeof(PropertyGrid));

    public event EventHandler<LanguageKeyCreateEventArgs> LanguageKeyCreateRequested
    {
        add => AddHandler(LanguageKeyCreateRequestedEvent, value);
        remove => RemoveHandler(LanguageKeyCreateRequestedEvent, value);
    }

    private INotifyPropertyChanged? _observedTarget;

    private static void OnTargetObjectChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var grid = (PropertyGrid)d;
        grid.UnsubscribeTarget(e.OldValue as INotifyPropertyChanged);
        grid.RebuildProperties(e.NewValue);
    }

    private void UnsubscribeTarget(INotifyPropertyChanged? oldTarget)
    {
        if (oldTarget != null)
            oldTarget.PropertyChanged -= OnTargetPropertyChanged;
        _observedTarget = null;
    }

    private void RebuildProperties(object? target)
    {
        PropertyItemsControl.ItemsSource = null;

        // 同一控件重复重建（如词条列表变化）时先退订，避免重复挂 PropertyChanged
        UnsubscribeTarget(_observedTarget);

        if (target is INotifyPropertyChanged inpc)
        {
            _observedTarget = inpc;
            inpc.PropertyChanged += OnTargetPropertyChanged;
        }

        if (target == null) return;

        var allItems = new List<PropertyItem>();
        var type = target.GetType();
        var schema = Schema;

        // 预构建 Schema 属性查找字典（O(1) 查找）
        Dictionary<string, PropertyDef>? schemaProps = null;
        if (schema != null)
        {
            schemaProps = new Dictionary<string, PropertyDef>(StringComparer.OrdinalIgnoreCase);
            foreach (var propDef in schema.Properties)
                schemaProps[propDef.Name] = propDef;
        }

        var props = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.GetCustomAttribute<BrowsableAttribute>(inherit: false)?.Browsable != false)
            .Where(p => p.GetIndexParameters().Length == 0)
            .Where(p => p.GetGetMethod() != null && p.GetSetMethod() != null)
            .Select(p =>
            {
                PropertyDef? propDef = null;
                schemaProps?.TryGetValue(p.Name, out propDef);
                var item = new PropertyItem(p, target, propDef) { NestLevel = NestLevel, _owner = this };
                return item;
            })
            .ToList();

        foreach (var item in props)
        {
            allItems.Add(item);
            BuildChildren(item, allItems);
        }

        // ── LangKey 编辑器：把宿主注入的词条列表落到对应属性行 ──
        if (LanguageKeysSource != null)
        {
            foreach (var item in allItems)
            {
                if (string.Equals(item.EditorType, "LangKey", StringComparison.OrdinalIgnoreCase))
                    item.LanguageKeys = LanguageKeysSource;
            }
        }

        // ── DataSource 条件可见性：根据选择器动态显示/隐藏对应字段 ──
        if (target is Widget widget)
        {
            foreach (var item in allItems)
            {
                if (DataSourceVisibilityMap.TryGetValue(item.Name, out var condition))
                {
                    item.VisibilityCondition = () => condition(widget);
                }
                item.UpdateRowVisibility();
            }
        }

        var view = new ListCollectionView(allItems);
        view.GroupDescriptions.Add(new PropertyGroupDescription("Category"));
        view.SortDescriptions.Add(new SortDescription("Category", ListSortDirection.Ascending));
        view.SortDescriptions.Add(new SortDescription("DisplayOrder", ListSortDirection.Ascending));

        PropertyItemsControl.ItemsSource = view;
    }

    private void OnTargetPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName)) return;
        Dispatcher.Invoke(() =>
        {
            // 数据来源切到"直接地址"时，若数据类型尚未设置则自动填充默认值 Int16（不覆盖已选值）
            if (e.PropertyName == "DataSource" &&
                TargetObject is IHasDataBinding bindingTarget &&
                bindingTarget.DataSource == DataSourceType.DirectAddress &&
                bindingTarget.DirectDataType == null)
            {
                bindingTarget.DirectDataType = DataType.Int16;
            }

            if (PropertyItemsControl.ItemsSource is ListCollectionView view)
            {
                // DataSource / SourceType 变更时：重评估所有含 VisibilityCondition 的行的可见性
                if (e.PropertyName == "DataSource" ||
                    e.PropertyName == nameof(ImageWidget.SourceType))
                {
                    foreach (var item in view)
                    {
                        if (item is PropertyItem pi && pi.VisibilityCondition != null)
                            pi.UpdateRowVisibility();
                    }
                }

                // 刷新对应属性值
                foreach (var item in view)
                {
                    if (item is PropertyItem pi && pi.Name == e.PropertyName)
                    {
                        pi.RefreshValue();
                        return;
                    }
                }
            }
        });
    }

    public void Refresh()
    {
        if (PropertyItemsControl.ItemsSource is ListCollectionView view)
        {
            foreach (var item in view)
                (item as PropertyItem)?.RefreshValue();
        }
    }

    private void BuildChildren(PropertyItem parent, List<PropertyItem> allItems)
    {
        if (!parent.IsExpandableObject) return;
        var childObj = parent.Value;
        if (childObj == null) return;

        var childType = childObj.GetType();
        var childProps = childType.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.GetCustomAttribute<BrowsableAttribute>(inherit: false)?.Browsable != false)
            .Where(p => p.GetIndexParameters().Length == 0)
            .Where(p => p.GetGetMethod() != null && p.GetSetMethod() != null)
            .Select(p =>
            {
                var child = new PropertyItem(p, childObj)
                {
                    NestLevel = parent.NestLevel + 1,
                    Parent = parent,
                    Category = parent.Category,
                    _owner = parent._owner
                };
                child.UpdateRowVisibility();
                return child;
            });

        foreach (var child in childProps)
        {
            parent.Children.Add(child);
            allItems.Add(child);
            BuildChildren(child, allItems);
        }
    }

    private void OnBrowseButtonClick(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not Button btn) return;
        if (btn.DataContext is not PropertyItem item) return;

        // 集合编辑器按钮 → 打开 CollectionEditorWindow
        if (item.IsCollectionEditor)
        {
            e.Handled = true;

            // TableWidget 的 HeaderTexts / CellTexts → 专用 2D 表格编辑器
            if (item.CollectionEditorType == "Strings"
                && item.TargetObject is TableWidget tw
                && (item.Name == nameof(TableWidget.HeaderTexts)
                    || item.Name == nameof(TableWidget.CellTexts)))
            {
                var tableWindow = new TableTextEditorWindow(tw) { Owner = Window.GetWindow(this) };
                if (tableWindow.ShowDialog() == true)
                {
                    // 同时刷新 HeaderTexts 和 CellTexts（两个属性可能都被修改）
                    TargetObject = TargetObject;
                }
                return;
            }

            var collection = item.Value as IList;
            if (collection == null) return;
            var window = new CollectionEditorWindow(item.CollectionEditorType, item.DisplayName, collection)
            {
                Owner = Window.GetWindow(this)
            };
            if (window.ShowDialog() == true)
                item.RefreshValue();
            return;
        }

        // 文件浏览 → 通过路由事件让宿主层注入文件对话框逻辑
        // 优先使用属性级 Filter（来自 [HasBrowseButton(Filter="...")]），回退到全局 FileFilter
        var effectiveFilter = !string.IsNullOrEmpty(item.BrowseFilter) && item.BrowseFilter != "All Files|*.*"
            ? item.BrowseFilter : FileFilter;
        var args = new FileBrowseEventArgs(FileBrowseRequestedEvent, effectiveFilter, item.Value as string ?? string.Empty);
        RaiseEvent(args);

        if (!string.IsNullOrEmpty(args.SelectedPath))
            item.Value = args.SelectedPath;
    }

    /// <summary>变量(Tag)选择按钮点击 → 通过路由事件让宿主层弹出搜索选择窗口，选中结果写回 PropertyItem.Value。</summary>
    private void OnTagPickerButtonClick(object sender, RoutedEventArgs e)
    {
        // 标记为已处理，避免冒泡触发外层 OnBrowseButtonClick 又调起 FileBrowseRequested 弹文件对话框
        e.Handled = true;

        if (sender is not Button btn) return;
        if (btn.DataContext is not PropertyItem item) return;

        var args = new TagPickerEventArgs(TagPickerRequestedEvent, TagListSource,
            item.Value as string ?? string.Empty);
        RaiseEvent(args);

        if (!string.IsNullOrEmpty(args.SelectedTag))
            item.Value = args.SelectedTag;
    }

    /// <summary>
    /// LangKey 编辑器"＋"按钮：按宿主约定生成建议 Key，交给宿主建词条后再写回控件属性。
    /// </summary>
    private void OnLangKeyAddClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;

        if (sender is not FrameworkElement { DataContext: PropertyItem item }) return;

        var suggestion = LanguageKeySuggestion?.Invoke(item.Name);
        if (string.IsNullOrWhiteSpace(suggestion)) return;

        var args = new LanguageKeyCreateEventArgs(LanguageKeyCreateRequestedEvent, item, suggestion!) { Source = this };
        RaiseEvent(args);
    }

    /// <summary>
    /// 日期时间选择按钮点击 → 弹日历/时间窗（历史趋势的起止时间）。
    /// </summary>
    private void OnDateTimePickerButtonClick(object sender, RoutedEventArgs e)
    {
        // 标记为已处理，避免冒泡触发外层 OnBrowseButtonClick 又调起文件对话框
        e.Handled = true;

        if (sender is not Button btn) return;
        if (btn.DataContext is not PropertyItem item) return;

        var current = item.Value is DateTime dt ? dt : DateTime.Now;
        var window = new DateTimePickerWindow(item.DisplayName, current) { Owner = Window.GetWindow(this) };
        if (window.ShowDialog() == true)
            item.Value = window.SelectedDateTime;
    }

    private void OnEditorKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox tb) return;

        // 回车（含中文输入法 IME 确认的 Return）→ 提交绑定源并移焦，确保值立即写入模型
        if (e.Key == Key.Enter || e.Key == Key.Return)
        {
            e.Handled = true;
            if (TryCommitBinding(tb))
            {
                // 提交成功后移焦到下一个元素，视觉上确认已提交，避免焦点停留导致后续 LostFocus 重复提交
                tb.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            }
            return;
        }

        // Esc → 取消编辑，恢复绑定源原值
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            var binding = tb.GetBindingExpression(TextBox.TextProperty);
            binding?.UpdateTarget();
        }
    }

    /// <summary>显式提交 TextBox 的 Text 绑定源；返回是否提交成功。</summary>
    private static bool TryCommitBinding(TextBox tb)
    {
        var binding = tb.GetBindingExpression(TextBox.TextProperty);
        if (binding == null) return true;
        // 无验证错误时才提交，避免非法输入被静默丢弃
        if (System.Windows.Controls.Validation.GetHasError(tb)) return false;
        binding.UpdateSource();
        return true;
    }

    /// <summary>
    /// 焦点即将离开整个 PropertyGrid（如点击画布、工程树、工具栏）时，
    /// 主动提交当前聚焦编辑器的绑定源。否则焦点转移触发 RebuildProperties（ItemsSource=null）
    /// 会先销毁编辑器，导致依赖 LostFocus 的提交失败。
    /// </summary>
    private void OnPropertyGridPreviewLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        var newFocus = e.NewFocus as DependencyObject;
        if (newFocus != null && newFocus.FindVisualParent<PropertyGrid>() == this)
            return; // 焦点仍在 PropertyGrid 内部，交给绑定 LostFocus 正常处理

        CommitFocusedEditor();
    }

    /// <summary>可编辑 ComboBox（StringComboEditor）回车提交：提交 Text 绑定源并移焦。</summary>
    private void OnComboEditorKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter && e.Key != Key.Return) return;
        if (sender is not ComboBox combo || !combo.IsEditable) return;

        e.Handled = true;
        var binding = combo.GetBindingExpression(ComboBox.TextProperty);
        if (binding != null && !System.Windows.Controls.Validation.GetHasError(combo))
            binding.UpdateSource();
        combo.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
    }

    /// <summary>提交当前键盘焦点所在编辑器的绑定源（TextBox/ComboBox）。</summary>
    private void CommitFocusedEditor()
    {
        var focused = Keyboard.FocusedElement;
        switch (focused)
        {
            case TextBox tb:
                TryCommitBinding(tb);
                break;
            case ComboBox cb when cb.IsEditable:
                var comboBinding = cb.GetBindingExpression(ComboBox.TextProperty);
                if (comboBinding != null && !System.Windows.Controls.Validation.GetHasError(cb))
                    comboBinding.UpdateSource();
                break;
        }
    }

    /// <summary>TagSelector 下拉：完整 TagItem 列表缓存（自管理 ItemsSource 过滤时，用它作为基准集合）</summary>
    private List<TagItem>? _tagAllItems;

    /// <summary>取 TagSelector 的完整候选列表；若 TagListSource 变更则重建缓存，保证与下拉的 ItemsSource 始终是同一稳定实例。</summary>
    private List<TagItem>? GetTagAllItems()
    {
        if (TagListSource == null) return null;
        if (_tagAllItems == null || _tagAllItems.Count != GetTagCount(TagListSource))
        {
            _tagAllItems = TagListSource as List<TagItem> ?? TagListSource.ToList();
        }
        return _tagAllItems;
    }

    private static int GetTagCount(IEnumerable<TagItem> src) =>
        (src as ICollection<TagItem>)?.Count ?? src.Count();

    /// <summary>将过滤后的列表赋给下拉 ItemsSource；空搜索时恢复完整列表。按 FullName（显示文本）子串匹配。</summary>
    private static void SetTagItemsSource(ComboBox combo, List<TagItem> all, string? search)
    {
        search = search?.Trim();
        if (string.IsNullOrEmpty(search))
        {
            if (!ReferenceEquals(combo.ItemsSource, all))
                combo.ItemsSource = all;
            return;
        }
        var filtered = all.Where(t => t.FullName.Contains(search, StringComparison.OrdinalIgnoreCase)).ToList();
        if (filtered.Count == 0)
            combo.ItemsSource = all; // 无匹配时显示完整列表，避免下拉空
        else
            combo.ItemsSource = filtered;
    }

    /// <summary>TagSelector 下拉：每次击键后实时过滤下拉列表（子串匹配、大小写不敏感）</summary>
    private void OnTagSelectorKeyUp(object sender, KeyEventArgs e)
    {
        if (sender is not ComboBox combo) return;
        if (GetTagAllItems() is { } all)
            SetTagItemsSource(combo, all, combo.Text);
    }

    /// <summary>TagSelector 下拉：选中合法 TagItem 时同步显示 FullName 文本（修复 IsEditable+SelectedItem 不刷新的问题）</summary>
    private void OnTagSelectorSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox combo) return;
        // 选中合法项时强制把 Text 同步为 SelectedItem.FullName（解决 SelectedItem 绑定不更新 Text 的问题）
        if (combo.SelectedItem is TagItem selected)
        {
            combo.Text = selected.FullName;
            if (combo.DataContext is PropertyItem pi && pi.Value as string != selected.FullName)
                pi.Value = selected.FullName;
        }
        // 恢复完整列表，保证下次打开下拉是全集
        if (_tagAllItems != null)
            combo.ItemsSource = _tagAllItems;
    }

    /// <summary>TagSelector 下拉：仅允许选择列表内已有 Tag，失焦时校验并回退无效文本</summary>
    private void OnTagSelectorLostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is not ComboBox combo) return;
        var all = GetTagAllItems();
        if (all == null) return;

        var text = combo.Text?.Trim();
        // 若当前文本能精确匹配某个已有 Tag 的 FullName 则视为合法；否则回退到 PropertyItem 原值
        bool valid = all.Any(t => string.Equals(t.FullName, text, StringComparison.OrdinalIgnoreCase));
        if (!valid)
        {
            // 回退到绑定源（PropertyItem.Value）的原始值，避免输入非法文本后 Value 被覆写
            var fallback = (combo.DataContext as PropertyItem)?.Value as string ?? string.Empty;
            combo.Text = fallback;
        }
        // 恢复完整列表
        combo.ItemsSource = all;
    }

    /// <summary>TagSelector 下拉：回车时若输入文本不匹配任何已有 Tag，则回退到已选值并关闭下拉</summary>
    private void OnTagSelectorKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || sender is not ComboBox combo) return;
        var all = GetTagAllItems();
        var text = combo.Text?.Trim();
        if (all != null && !string.IsNullOrEmpty(text)
            && !all.Any(t => string.Equals(t.FullName, text, StringComparison.OrdinalIgnoreCase)))
        {
            combo.Text = (combo.SelectedItem as TagItem)?.FullName ?? string.Empty;
            combo.ItemsSource = all;
            e.Handled = true;
            combo.IsDropDownOpen = false;
        }
    }

    /// <summary>TagSelector 下拉：下拉关闭时恢复完整列表（与 SelectionChanged 幂等），保证下次打开为全集。</summary>
    private void OnTagSelectorDropDownClosed(object sender, EventArgs e)
    {
        if (sender is not ComboBox combo) return;
        if (_tagAllItems != null && !ReferenceEquals(combo.ItemsSource, _tagAllItems))
            combo.ItemsSource = _tagAllItems;
    }

    private void OnEditorGotFocus(object sender, RoutedEventArgs e)
    {
        ShowDescription(e.OriginalSource as DependencyObject);
    }

    private void OnPropertyScrollViewerPreviewMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        if (e.Handled) return;
        var sv = sender as ScrollViewer;
        if (sv == null) return;

        bool atBottom = e.Delta < 0 && sv.VerticalOffset >= sv.ScrollableHeight;
        bool atTop = e.Delta > 0 && sv.VerticalOffset <= 0;

        if (atBottom || atTop)
        {
            e.Handled = true;
            var parentEvent = new System.Windows.Input.MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
            {
                RoutedEvent = UIElement.MouseWheelEvent,
                Source = e.Source
            };
            var parent = VisualTreeHelper.GetParent(this) as UIElement;
            parent?.RaiseEvent(parentEvent);
        }
    }

    private void OnRowMouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        ShowDescription(sender as DependencyObject);
    }

    private void ShowDescription(DependencyObject? source)
    {
        DependencyObject? current = source;
        while (current != null)
        {
            if (current is FrameworkElement fe && fe.DataContext is PropertyItem item)
            {
                DescriptionText.Text = item.Description;
                return;
            }
            current = VisualTreeHelper.GetParent(current);
        }
    }

    // ─── Color Editor Event Handlers ───

    private static readonly ColorArgb[] PresetColors =
    {
        new(255,255,0,0), new(255,0,255,0), new(255,0,0,255), new(255,255,255,0), new(255,255,0,255), new(255,0,255,255),
        new(255,255,68,68), new(255,68,255,68), new(255,68,68,255), new(255,255,255,68), new(255,255,68,255), new(255,68,255,255),
        new(255,136,0,0), new(255,0,136,0), new(255,0,0,136), new(255,136,136,0), new(255,255,136,0), new(255,0,136,255),
        new(255,255,0,136), new(255,136,255,0), new(255,255,255,255), new(255,204,204,204), new(255,153,153,153), new(255,102,102,102),
        new(255,51,51,51), new(255,0,0,0), new(255,255,204,0), new(255,204,0,255), new(255,0,204,255), new(255,255,102,153)
    };

    // 存储当前打开的 ColorEditor Popup 及关联控件引用，避免 Visual Tree 遍历
    private Popup? _currentColorPopup;
    private TextBox? _currentHexInput;
    private PropertyItem? _currentColorPropertyItem;

    private void OnColorSwatchClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Rectangle swatch) return;
        var parent = swatch.FindVisualParent<Grid>();
        if (parent == null) return;
        var popup = parent.FindName("ColorPopup") as Popup;
        if (popup == null) return;

        // 存储引用，供 OnColorItemClick / OnColorApplyClick / OnHexInputKeyDown 使用
        _currentColorPopup = popup;
        _currentHexInput = popup.FindName("HexInput") as TextBox;
        _currentColorPropertyItem = swatch.DataContext as PropertyItem;

        var palette = popup.FindName("ColorPalette") as WrapPanel;

        // 填充预设色板（只需填充一次）
        if (palette != null && palette.Children.Count == 0)
        {
            foreach (var preset in PresetColors)
            {
                var color = new Color { A = preset.A, R = preset.R, G = preset.G, B = preset.B };
                var rect = new Rectangle
                {
                    Width = 22, Height = 22, Margin = new Thickness(2),
                    RadiusX = 2, RadiusY = 2, Cursor = Cursors.Hand,
                    Fill = new SolidColorBrush(color),
                    Stroke = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#CCCCCC")),
                    StrokeThickness = 0.5,
                    Tag = preset
                };
                rect.PreviewMouseLeftButtonDown += OnColorItemClick;
                palette.Children.Add(rect);
            }
        }

        // 同步当前值到输入框
        if (_currentHexInput != null && _currentColorPropertyItem != null)
        {
            _currentHexInput.Text = _currentColorPropertyItem.Value is ColorArgb ca ? ca.ToString() : (_currentColorPropertyItem.Value as string ?? "");
        }

        popup.IsOpen = true;
        e.Handled = true;
    }

    private void OnColorItemClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Rectangle rect || rect.Tag is not ColorArgb color) return;

        // 单击色块 → 直接应用颜色并关闭 Popup
        if (_currentHexInput != null)
        {
            _currentHexInput.Text = color.ToString();
        }
        CommitColorAndClose();
        e.Handled = true;
    }

    private void OnHexInputKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;

        if (sender is not TextBox) return;
        CommitColorAndClose();
    }

    private void OnColorApplyClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true; // 阻止事件冒泡到 ItemsControl → OnBrowseButtonClick（否则会弹出文件对话框）
        CommitColorAndClose();
    }

    /// <summary>读取 HexInput 文本并应用到 PropertyItem，然后关闭 Popup</summary>
    private void CommitColorAndClose()
    {
        if (_currentColorPopup == null || _currentColorPropertyItem == null) return;

        var hex = _currentHexInput?.Text?.Trim();
        if (!string.IsNullOrEmpty(hex))
        {
            try { _currentColorPropertyItem.Value = hex; }
            catch (FormatException) { return; } // hex 无效时保持 Popup 打开供用户修正
        }

        _currentColorPopup.IsOpen = false;

        // 清理引用
        _currentColorPopup = null;
        _currentHexInput = null;
        _currentColorPropertyItem = null;
    }

    /// <summary>点击 PropertyGrid 空白区域时关闭颜色 Popup（不提交旧值）</summary>
    private void OnPropertyGridMouseDown(object sender, MouseButtonEventArgs e)
    {
        // WPF Popup 内容在独立视觉树中，PreviewMouseDown 不会冒泡/隧道到 PropertyGrid。
        // 因此此 handler 仅在点击 Popup 外部（包括 ColorSwatch）时触发。
        if (_currentColorPopup != null && _currentColorPopup.IsOpen)
        {
            // 仅关闭，不提交 hex 值。ColorSwatch 的 handler 会在之后重新打开。
            _currentColorPopup.IsOpen = false;
            // 不清空引用 — ColorSwatch handler 会重新设置
        }
    }
}

/// <summary>Visual Tree 辅助扩展方法</summary>
internal static class VisualTreeExtensions
{
    public static T? FindVisualParent<T>(this DependencyObject child) where T : DependencyObject
    {
        var parent = VisualTreeHelper.GetParent(child);
        while (parent != null)
        {
            if (parent is T t) return t;
            parent = VisualTreeHelper.GetParent(parent);
        }
        return null;
    }
}

/// <summary>Font Awesome 图标选择项（Name=图标名称, Glyph=Unicode 码点）。</summary>
/// <remarks>
/// 下拉框除名称外还展示：字形预览（用 <see cref="PreviewFont"/>，保证预览一定画得出来）
/// 与可用样式徽标 <see cref="StylesBadge"/>（S=Solid / R=Regular / B=Brands，· 表示该样式无此字形）。
/// 这样用户在选中之前就能看出「这个图标在当前字体样式下画不出来」，而不是选完对着一片空白猜。
/// </remarks>
public readonly record struct IconGlyphItem(string Name, string Glyph)
{
    /// <summary>预览用字体：取首个存在该字形的样式（三套都没有时退回 Solid，如实显示豆腐块）。</summary>
    public FontFamily PreviewFont =>
        FontAwesomeFonts.Get(FontAwesomeFonts.FirstStyleWith(Glyph) ?? FaFontStyle.Solid);

    /// <summary>可用样式徽标：S/R/B，无该字形的样式显示为 ·。</summary>
    public string StylesBadge =>
        (FontAwesomeFonts.HasGlyph(FaFontStyle.Solid, Glyph) ? "S" : "·") +
        (FontAwesomeFonts.HasGlyph(FaFontStyle.Regular, Glyph) ? "R" : "·") +
        (FontAwesomeFonts.HasGlyph(FaFontStyle.Brands, Glyph) ? "B" : "·");
}

/// <summary>PropertyGrid 中单个属性项</summary>
public class PropertyItem : INotifyPropertyChanged
{
    private readonly PropertyInfo _propertyInfo;
    private readonly object _targetObject;

    /// <summary>获取此属性所属的目标对象（如 TableWidget 实例）</summary>
    public object TargetObject => _targetObject;

    private static int _orderCounter;

    /// <summary>Nullable 枚举值为 null 时的占位 token</summary>
    internal sealed class NullSentinelType
    {
        private NullSentinelType() { }
        public static readonly NullSentinelType Instance = new();
        public override string ToString() => "未设置";
    }
    internal static readonly object NullSentinel = NullSentinelType.Instance;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Name { get; }
    public string DisplayName { get; }
    public string Category { get; internal set; }
    public string Description { get; }
    public string PropertyTypeName { get; }
    public bool IsEnum { get; }
    public Array? EnumValues { get; }
    public bool IsBool { get; }
    public bool HasBrowseButton { get; }
    public string BrowseFilter { get; } = "All Files|*.*";
    public bool IsEvenRow { get; }
    public int DisplayOrder { get; }
    public bool IsExpandableObject { get; }

    /// <summary>可空枚举（Nullable&lt;T&gt; where T : Enum），如 DataType?</summary>
    public bool IsNullableEnum { get; }

    /// <summary>编辑器类型标识：ColorPicker / ComboBox / TextBox / CheckBox / Numeric / Slider</summary>
    public string EditorType { get; set; } = "";

    /// <summary>编辑器附加参数</summary>
    public object? EditorParams { get; set; }

    /// <summary>LangKey 编辑器的候选 Key（宿主通过 LanguageKeysSource 注入，仅该编辑器类型使用）</summary>
    public IEnumerable<string>? LanguageKeys { get; set; }

    /// <summary>是否为需要专用编辑器的集合属性（Points/Thresholds/States）</summary>
    public bool IsCollectionEditor { get; }

    /// <summary>集合编辑器类型：Points / Thresholds / States</summary>
    public string CollectionEditorType { get; } = "";
    public int NestLevel
    {
        get => _nestLevel;
        internal set { if (_nestLevel != value) { _nestLevel = value; OnPropertyChanged(); OnPropertyChanged(nameof(LabelPadding)); } }
    }
    private int _nestLevel;

    public bool IsObjectExpanded
    {
        get => _isObjectExpanded;
        set
        {
            if (_isObjectExpanded != value)
            {
                _isObjectExpanded = value;
                OnPropertyChanged();
                foreach (var child in Children)
                    child.UpdateRowVisibility();
            }
        }
    }
    private bool _isObjectExpanded;

    public ObservableCollection<PropertyItem> Children { get; } = new();
    public Visibility RowVisibility => _rowVisibility;
    private Visibility _rowVisibility = Visibility.Visible;
    public PropertyItem? Parent { get; internal set; }

    /// <summary>条件可见性谓词：返回 false 时隐藏该行（用于 DataSource 选择器等联动场景）</summary>
    public Func<bool>? VisibilityCondition { get; set; }

    /// <summary>统一计算可见性：父级展开状态 × DataSource 条件</summary>
    private Visibility ComputeVisibility()
    {
        // 父级折叠 → 隐藏
        if (Parent != null && !Parent.IsObjectExpanded)
            return Visibility.Collapsed;
        // 条件谓词不满足 → 隐藏
        if (VisibilityCondition != null && !VisibilityCondition())
            return Visibility.Collapsed;
        return Visibility.Visible;
    }

    public void UpdateRowVisibility()
    {
        var newVis = ComputeVisibility();
        if (_rowVisibility != newVis)
        {
            _rowVisibility = newVis;
            OnPropertyChanged(nameof(RowVisibility));
        }
    }

    public Thickness LabelPadding => new(10 + NestLevel * 20, 7, 10, 7);

    public PropertyItem(PropertyInfo propertyInfo, object targetObject, PropertyDef? propDef = null)
    {
        _propertyInfo = propertyInfo;
        _targetObject = targetObject;

        Name = propertyInfo.Name;
        var displayAttr = propertyInfo.GetCustomAttribute<DisplayNameAttribute>();
        DisplayName = displayAttr?.DisplayName ?? propDef?.DisplayName ?? propertyInfo.Name;

        var categoryAttr = propertyInfo.GetCustomAttribute<CategoryAttribute>();
        Category = categoryAttr?.Category ?? propDef?.Category ?? "General";

        var descAttr = propertyInfo.GetCustomAttribute<DescriptionAttribute>();
        Description = descAttr?.Description ?? propDef?.Description ?? string.Empty;

        // Schema/PropertyDef 驱动的编辑器类型解析
        if (propDef != null)
        {
            EditorType = propDef.Editor;
            EditorParams = propDef.EditorParams;
        }

        // ── 反射回退：Schema 未传递时从 [WidgetEditor] 特性读取编辑器类型 ──
        if (string.IsNullOrEmpty(EditorType))
        {
            var editorAttr = propertyInfo.GetCustomAttribute<WidgetEditorAttribute>();
            if (editorAttr != null)
            {
                EditorType = editorAttr.Editor;
                EditorParams = editorAttr.ToEditorParams();
            }
        }

        PropertyTypeName = propertyInfo.PropertyType.FullName!;

        IsEnum = propertyInfo.PropertyType.IsEnum;
        if (IsEnum) EnumValues = Enum.GetValues(propertyInfo.PropertyType);

        // 检测 Nullable<T> 可空枚举（如 DataType?）
        if (propertyInfo.PropertyType.IsGenericType &&
            propertyInfo.PropertyType.GetGenericTypeDefinition() == typeof(Nullable<>))
        {
            var innerType = propertyInfo.PropertyType.GenericTypeArguments[0];
            if (innerType.IsEnum)
            {
                IsNullableEnum = true;
                var enumVals = Enum.GetValues(innerType);
                var allVals = new object[enumVals.Length + 1];
                allVals[0] = NullSentinel;
                Array.Copy(enumVals, 0, allVals, 1, enumVals.Length);
                EnumValues = allVals;
            }
        }

        IsBool = propertyInfo.PropertyType == typeof(bool);
        var browseAttr = propertyInfo.GetCustomAttribute<HasBrowseButtonAttribute>();
        HasBrowseButton = browseAttr != null;
        if (browseAttr != null)
            BrowseFilter = browseAttr.Filter;

        IsExpandableObject = propertyInfo.PropertyType.IsClass
            && propertyInfo.PropertyType != typeof(string)
            && !IsEnum && !IsBool;

        // 检测是否需要集合编辑器（Points / Thresholds / States）
        (IsCollectionEditor, CollectionEditorType) = DetectCollectionEditor(propertyInfo.PropertyType);

        // 排序值：优先使用 Schema 定义的 SortOrder（默认 0），回退到构造顺序
        int idx = propDef?.SortOrder > 0 ? propDef.SortOrder : Interlocked.Increment(ref _orderCounter);
        DisplayOrder = idx;
        IsEvenRow = idx % 2 == 0;
    }

    /// <summary>
    /// 图标字形与字体样式的一致性校正：新选的字形若在当前 <see cref="ImageWidget.IconFont"/> 中不存在，
    /// 就把 IconFont 校正到首个可用样式，避免出现「选了图标却画不出」（渲染层另有同样的回退兜底，
    /// 这里让模型也收敛到可渲染状态，用户能在属性面板上直接看到 IconFont 被改成了哪个样式）。
    /// </summary>
    private void NormalizeIconFontStyle(object? incomingValue)
    {
        if (Name != nameof(ImageWidget.IconGlyph)) return;
        if (_targetObject is not ImageWidget image) return;
        if (incomingValue is not string text) return;

        var glyph = FontAwesomeFonts.Resolve(text);
        if (glyph == null || FontAwesomeFonts.HasGlyph(image.IconFont, glyph)) return;

        if (FontAwesomeFonts.FirstStyleWith(glyph) is { } usable)
            image.IconFont = usable;
    }

    public object? Value
    {
        get
        {
            var val = _propertyInfo.GetValue(_targetObject);
            return (IsNullableEnum && val == null) ? NullSentinel : val;
        }
        set
        {
            object? actualValue = (IsNullableEnum && value == NullSentinel) ? null : value;
            object? convertedValue = ConvertValue(actualValue, _propertyInfo.PropertyType);
            var oldVal = _propertyInfo.GetValue(_targetObject);
            if (!Equals(oldVal, convertedValue))
            {
                // 图标字形 → 字体样式联动校正（在写入前完成，保证宿主 Undo 管道与画布刷新拿到的是一致的模型）
                NormalizeIconFontStyle(convertedValue);

                if (_owner != null)
                {
                    var args = new PropertyValueChangingEventArgs(Name, _propertyInfo, oldVal, convertedValue);
                    _owner.OnPropertyValueChanging(args);
                    if (args.Handled) return;
                }
                _propertyInfo.SetValue(_targetObject, convertedValue);
                OnPropertyChanged();
                OnPropertyChanged(nameof(DateTimeText));
            }
        }
    }

    /// <summary>
    /// <see cref="DateTime"/> 属性在属性面板里的文本形态（<c>yyyy-MM-dd HH:mm:ss</c>）。
    /// </summary>
    /// <remarks>
    /// 不直接绑 <see cref="Value"/> 的原因：Value 是 <c>object</c>，TextBox 会按当前文化显示成
    /// <c>2026/9/23 0:00:00</c> 这类带歧义的写法，而历史趋势的起止时间需要"看到什么就是什么"
    /// （跨天/跨班的边界时间差一分钟，查出来的曲线就是另一段）。
    /// </remarks>
    public string? DateTimeText
    {
        get => Value switch
        {
            DateTime dt => Hmi.Core.DateTimeText.ToText(dt),
            null => null,
            var v => v.ToString(),
        };
        set
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            var parsed = Hmi.Core.DateTimeText.Parse(value);
            if (Value is DateTime current && current == parsed) return;
            Value = parsed;
            OnPropertyChanged();
        }
    }

    internal IPropertyGridOwner? _owner;

    /// <summary>检测是否为需要专用集合编辑器的类型</summary>
    private static (bool isCollection, string type) DetectCollectionEditor(Type propType)
    {
        if (!propType.IsGenericType || propType.GetGenericTypeDefinition() != typeof(List<>))
            return (false, "");

        var itemType = propType.GenericTypeArguments[0];

        // List<PointD> → Points 编辑器
        if (itemType == typeof(PointD))
            return (true, "Points");

        // List<PieSlice> → PieSlices 编辑器（标签/变量/静态值/颜色）
        if (itemType == typeof(PieSlice))
            return (true, "PieSlices");

        // List<ValueTuple<...>> → 检测具体元组类型
        if (itemType.IsGenericType && itemType.GetGenericTypeDefinition().Name.StartsWith("ValueTuple"))
        {
            var args = itemType.GenericTypeArguments;
            // (double, double, ColorArgb) → Thresholds 编辑器
            if (args.Length == 3 && args[0] == typeof(double) && args[1] == typeof(double) && args[2] == typeof(ColorArgb))
                return (true, "Thresholds");
            // (string, string) → States 编辑器（Slices）
            if (args.Length == 2 && args[0] == typeof(string) && args[1] == typeof(string))
                return (true, "States");
            // (int, string) → States 编辑器
            if (args.Length == 2 && args[0] == typeof(int) && args[1] == typeof(string))
                return (true, "States");
        }

        // List<string> → Strings 编辑器（如 TableWidget.CellTexts）
        if (itemType == typeof(string))
            return (true, "Strings");

        // List<double> → Numbers 编辑器（如 TableWidget.RowHeights/ColumnWidths）
        if (itemType == typeof(double))
            return (true, "Numbers");

        return (false, "");
    }

    private static object? ConvertValue(object? value, Type targetType)
    {
        // 处理 Nullable<T> 类型
        if (targetType.IsGenericType && targetType.GetGenericTypeDefinition() == typeof(Nullable<>))
        {
            if (value == null) return null;
            targetType = targetType.GenericTypeArguments[0]; // 取内部类型继续转换
        }

        if (value == null) return targetType.IsValueType ? Activator.CreateInstance(targetType) : null;
        var valueType = value.GetType();
        if (targetType.IsAssignableFrom(valueType)) return value;

        if (value is string str)
        {
            if (targetType == typeof(ColorArgb))
            {
                try { return ColorArgb.Parse(str); }
                catch (FormatException) { throw new FormatException($"无法将 '{str}' 转换为颜色"); }
            }
            if (targetType == typeof(int)) return int.TryParse(str, out int iv) ? iv : throw new FormatException($"无法将 '{str}' 转换为整数");
            if (targetType == typeof(double)) return double.TryParse(str, out double dv) ? dv : throw new FormatException($"无法将 '{str}' 转换为数字");
            if (targetType == typeof(float)) return float.TryParse(str, out float fv) ? fv : throw new FormatException($"无法将 '{str}' 转换为数字");
            if (targetType == typeof(bool)) return bool.TryParse(str, out bool bv) ? bv : throw new FormatException($"无法将 '{str}' 转换为布尔值");
            if (targetType == typeof(PointD)) return PointD.TryParse(str, out var pv) ? pv : throw new FormatException($"无法将 '{str}' 转换为坐标（格式 x,y）");
            if (targetType == typeof(DateTime)) return Hmi.Core.DateTimeText.Parse(str);
        }

        return Convert.ChangeType(value, targetType);
    }

    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    public void RefreshValue()
    {
        OnPropertyChanged(nameof(Value));
        OnPropertyChanged(nameof(DateTimeText));
    }
}

/// <summary>设备选择下拉列表项（显示名 + 底层值，用于 PropertyGrid DeviceSelector 编辑器数据源）。
/// 通过 Display 展示用户可读名称（如"本机内存 (ModbusPro)"），Value 保存实际设备 ID。</summary>
public class DeviceOption
{
    public string Value { get; }
    public string Display { get; }

    public DeviceOption(string value, string display)
    {
        Value = value;
        Display = display;
    }

    public override bool Equals(object? obj) =>
        obj is DeviceOption other && string.Equals(Value, other.Value, StringComparison.Ordinal);

    public override int GetHashCode() => Value?.GetHashCode() ?? 0;

    public override string ToString() => Display;
}

/// <summary>画面选择下拉列表项（用于 PropertyGrid ScreenSelector 编辑器数据源）</summary>
public class ScreenDisplayItem
{
    public string Id { get; }
    public string DisplayName { get; }

    public ScreenDisplayItem(string id, string displayName)
    {
        Id = id;
        DisplayName = displayName;
    }

    public override bool Equals(object? obj) =>
        obj is ScreenDisplayItem other && string.Equals(Id, other.Id, StringComparison.Ordinal);

    public override int GetHashCode() => Id?.GetHashCode() ?? 0;

    public override string ToString() => DisplayName;
}

/// <summary>
/// 属性编辑器模板选择器 —— 根据 PropertyItem.EditorType 和属性特征选择 DataTemplate。
/// 优先级：EditorType（Schema/Attribute 驱动）→ 集合编辑器 → Bool → NullableEnum → Enum → 可展开对象 → 类型回退 → Fallback
/// </summary>
public sealed class PropertyEditorTemplateSelector : DataTemplateSelector
{
    public override DataTemplate? SelectTemplate(object item, DependencyObject container)
    {
        if (item is not PropertyItem pi || container is not FrameworkElement fe)
            return base.SelectTemplate(item, container);

        // Tier 1: EditorType 优先（WidgetSchema 或 Attribute 驱动）
        if (!string.IsNullOrEmpty(pi.EditorType))
        {
            var template = pi.EditorType switch
            {
                "ColorPicker" => fe.FindResource("ColorEditor") as DataTemplate,
                "StringCombo" => fe.FindResource("StringComboEditor") as DataTemplate,
                "IconGlyphCombo" => fe.FindResource("IconGlyphComboEditor") as DataTemplate,
                "ComboBox" => fe.FindResource(pi.IsNullableEnum ? "NullableEnumEditor" : "EnumEditor") as DataTemplate,
                "DeviceSelector" => fe.FindResource("DeviceSelectorEditor") as DataTemplate,
                "ScreenSelector" => fe.FindResource("ScreenSelectorEditor") as DataTemplate,
                "TagSelector" => fe.FindResource("TagSelectorEditor") as DataTemplate,
                "TagPicker" => fe.FindResource("TagPickerEditor") as DataTemplate,
                "LangKey" => fe.FindResource("LangKeyEditor") as DataTemplate,
                "CheckBox" => fe.FindResource("BoolEditor") as DataTemplate,
                "Numeric" => fe.FindResource("DoubleEditor") as DataTemplate,
                "DateTime" => fe.FindResource("DateTimeEditor") as DataTemplate,
                _ => null
            };
            if (template != null) return template;
        }

        // Tier 2: 特殊特征（集合编辑器、Bool、NullableEnum、Enum、可展开对象）
        if (pi.IsCollectionEditor) return fe.FindResource("CollectionEditor") as DataTemplate;
        if (pi.IsBool) return fe.FindResource("BoolEditor") as DataTemplate;
        if (pi.IsNullableEnum) return fe.FindResource("NullableEnumEditor") as DataTemplate;
        if (pi.IsEnum) return fe.FindResource("EnumEditor") as DataTemplate;
        if (pi.IsExpandableObject) return fe.FindResource("ExpandableObjectEditor") as DataTemplate;

        // Tier 3: 属性类型回退（先解包 Nullable<T>，如 ColorArgb? → ColorArgb）
        var typeName = pi.PropertyTypeName;
        if (typeName.StartsWith("System.Nullable`1"))
        {
            if (typeName.Contains("Hmi.Core.ColorArgb"))
                return fe.FindResource("ColorEditor") as DataTemplate;
            if (typeName.Contains("Hmi.Core.PointD"))
                return fe.FindResource("PointEditor") as DataTemplate;
            // 可空数值类型（如 double? / int?）解包到对应的可编辑数值编辑器，避免落入只读 FallbackEditor
            if (typeName.Contains("System.Double") || typeName.Contains("System.Single"))
                return fe.FindResource("DoubleEditor") as DataTemplate;
            if (typeName.Contains("System.Int") || typeName.Contains("System.UInt"))
                return fe.FindResource("IntEditor") as DataTemplate;
        }

        return typeName switch
        {
            "System.String" => fe.FindResource("StringEditor") as DataTemplate,
            "System.Int32" => fe.FindResource("IntEditor") as DataTemplate,
            "System.Double" or "System.Single" => fe.FindResource("DoubleEditor") as DataTemplate,
            "Hmi.Core.ColorArgb" => fe.FindResource("ColorEditor") as DataTemplate,
            "Hmi.Core.PointD" => fe.FindResource("PointEditor") as DataTemplate,
            "System.DateTime" => fe.FindResource("DateTimeEditor") as DataTemplate,
            _ => fe.FindResource("FallbackEditor") as DataTemplate,
        };
    }
}
