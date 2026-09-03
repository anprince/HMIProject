using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Hmi.Controls;
using Hmi.Core;
using Hmi.Engine;

namespace Hmi.Studio.ViewModels;

/// <summary>工程树 ViewModel —— 管理变量/设备/画面/报警/配方树形结构</summary>
public partial class ProjectTreeViewModel : ObservableObject
{
    private Project? _project;
    private readonly WidgetRegistry _widgetRegistry;

    public ProjectTreeViewModel(WidgetRegistry widgetRegistry)
    {
        _widgetRegistry = widgetRegistry;
    }

    /// <summary>工程树根节点</summary>
    public ObservableCollection<ProjectTreeNode> Nodes { get; } = new();

    /// <summary>显示欢迎提示节点（无工程时）</summary>
    public void ShowWelcomeHint()
    {
        Nodes.Clear();
        Nodes.Add(new ProjectTreeNode
        {
            Name = "请新建或打开工程",
            IconKey = "InfoCircle",
            NodeType = "WelcomeHint"
        });
    }

    /// <summary>加载工程数据到树</summary>
    public void LoadProject(Project project)
    {
        _project = project;
        Nodes.Clear();

        // 设备节点
        var devicesNode = new ProjectTreeNode { Name = $"设备 ({project.Devices.Count})", IconKey = "Server", NodeType = "Devices" };
        foreach (var dev in project.Devices)
            devicesNode.Children.Add(new ProjectTreeNode
            {
                Name = $"{dev.Id} ({dev.PlcType})",
                IconKey = "Plug",
                NodeType = "Device",
                Tag = dev
            });
        Nodes.Add(devicesNode);

        // 变量节点（分组 → Tag 两级）
        var totalTagCount = project.TagGroups.Sum(g => g.Tags.Count);
        var tagsNode = new ProjectTreeNode { Name = $"变量 ({totalTagCount})", IconKey = "Database", NodeType = "Tags" };
        foreach (var group in project.TagGroups)
        {
            var groupNode = new ProjectTreeNode
            {
                Name = $"{group.Name} ({group.Tags.Count})",
                IconKey = "Folder",
                NodeType = "TagGroup",
                Tag = group
            };
            foreach (var tag in group.Tags)
                groupNode.Children.Add(new ProjectTreeNode
                {
                    Name = tag.Name,
                    IconKey = "Tag",
                    NodeType = "Tag",
                    Tag = tag
                });
            tagsNode.Children.Add(groupNode);
        }
        Nodes.Add(tagsNode);

        // 画面节点（平铺，按编号排序）
        var screensNode = new ProjectTreeNode { Name = $"画面 ({project.Screens.Count})", IconKey = "WindowMaximize", NodeType = "Screens" };
        foreach (var screen in project.Screens.OrderBy(s => s.ScreenNumber))
        {
            var screenNode = new ProjectTreeNode
            {
                Name = $"{screen.ScreenNumber}. {screen.Name}",
                IconKey = "Image",
                NodeType = "Screen",
                Tag = screen
            };
            foreach (var widget in screen.Widgets)
                screenNode.Children.Add(CreateWidgetNode(screen, widget));
            screensNode.Children.Add(screenNode);
        }
        Nodes.Add(screensNode);

        // 报警节点（按分组两级展示：分组 → 报警）
        var allAlarmCount = project.AllAlarms.Count();
        var alarmsNode = new ProjectTreeNode { Name = $"报警 ({allAlarmCount})", IconKey = "ExclamationTriangle", NodeType = "Alarms" };
        foreach (var group in project.AlarmGroups)
        {
            var groupNode = new ProjectTreeNode
            {
                Name = $"{group.Name} ({group.Alarms.Count})",
                IconKey = "Folder",
                NodeType = "AlarmGroup",
                Tag = group
            };
            foreach (var alarm in group.Alarms)
            {
                groupNode.Children.Add(new ProjectTreeNode
                {
                    // 直接地址模式显示原始 PLC 地址，变量模式显示变量名（FullName）
                    Name = alarm.DataSource == DataSourceType.DirectAddress
                        ? (string.IsNullOrEmpty(alarm.DirectAddress) ? alarm.Message : alarm.DirectAddress)
                        : (alarm.GetBindingKey() ?? alarm.Message),
                    IconKey = "Bell",
                    NodeType = "Alarm",
                    Tag = alarm
                });
            }
            alarmsNode.Children.Add(groupNode);
        }
        Nodes.Add(alarmsNode);

        // 配方节点
        var recipesNode = new ProjectTreeNode { Name = $"配方 ({project.Recipes.Count})", IconKey = "Book", NodeType = "Recipes" };
        foreach (var recipe in project.Recipes)
            recipesNode.Children.Add(new ProjectTreeNode
            {
                Name = recipe.Name,
                IconKey = "File",
                NodeType = "Recipe",
                Tag = recipe
            });
        Nodes.Add(recipesNode);

        // 脚本节点
        var scriptsNode = new ProjectTreeNode { Name = $"脚本 ({project.Scripts.Count})", IconKey = "Code", NodeType = "Scripts" };
        foreach (var script in project.Scripts)
            scriptsNode.Children.Add(new ProjectTreeNode
            {
                Name = script.Name,
                IconKey = "FileCode",
                NodeType = "Script",
                Tag = script
            });
        Nodes.Add(scriptsNode);
    }

    /// <summary>为指定画面添加控件树节点（增量更新）</summary>
    public void AddWidgetNode(Screen screen, Widget widget)
    {
        var screenNode = FindScreenNode(screen);
        if (screenNode == null) return;
        screenNode.Children.Add(CreateWidgetNode(screen, widget));
    }

    /// <summary>增量添加一个画面节点（保持树其余部分展开状态），并同步"画面 (N)"计数。</summary>
    public void AddScreenNode(Screen screen)
    {
        var screensNode = FindRootNode("Screens");
        if (screensNode == null) return;

        var screenNode = new ProjectTreeNode
        {
            Name = $"{screen.ScreenNumber}. {screen.Name}",
            IconKey = "Image",
            NodeType = "Screen",
            Tag = screen
        };
        foreach (var widget in screen.Widgets)
            screenNode.Children.Add(CreateWidgetNode(screen, widget));

        // 按 ScreenNumber 顺序插入，保持与全量加载一致的排序
        int insertIdx = screensNode.Children.Count;
        for (int i = 0; i < screensNode.Children.Count; i++)
        {
            if (screensNode.Children[i].Tag is Screen existing &&
                existing.ScreenNumber > screen.ScreenNumber)
            {
                insertIdx = i;
                break;
            }
        }
        screensNode.Children.Insert(insertIdx, screenNode);

        UpdateScreensCount(screensNode);
    }

    /// <summary>增量移除一个画面节点（保持树其余部分展开状态），并同步"画面 (N)"计数。</summary>
    public void RemoveScreenNode(Screen screen)
    {
        var screensNode = FindRootNode("Screens");
        if (screensNode == null) return;

        for (int i = screensNode.Children.Count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(screensNode.Children[i].Tag, screen))
            {
                screensNode.Children.RemoveAt(i);
                break;
            }
        }
        UpdateScreensCount(screensNode);
    }

    /// <summary>更新"画面 (N)"节点计数文本（增量增删画面后调用，避免整树重建折叠）。</summary>
    private void UpdateScreensCount(ProjectTreeNode screensNode)
    {
        var count = screensNode.Children.Count;
        screensNode.Name = $"画面 ({count})";
    }

    // ═══════════════════════════════════════════
    //  设备节点增量方法（平铺结构）
    // ═══════════════════════════════════════════

    /// <summary>增量添加一个设备节点，并同步"设备 (N)"计数。</summary>
    public void AddDeviceNode(DeviceConfig dev)
    {
        var devicesNode = FindRootNode("Devices");
        if (devicesNode == null) return;
        devicesNode.Children.Add(CreateDeviceNode(dev));
        UpdateDevicesCount(devicesNode);
    }

    /// <summary>增量移除一个设备节点，并同步"设备 (N)"计数。</summary>
    public void RemoveDeviceNode(DeviceConfig dev)
    {
        var devicesNode = FindRootNode("Devices");
        if (devicesNode == null) return;
        for (int i = devicesNode.Children.Count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(devicesNode.Children[i].Tag, dev))
            {
                devicesNode.Children.RemoveAt(i);
                break;
            }
        }
        UpdateDevicesCount(devicesNode);
    }

    private static ProjectTreeNode CreateDeviceNode(DeviceConfig dev) => new()
    {
        Name = $"{dev.Id} ({dev.PlcType})",
        IconKey = "Plug",
        NodeType = "Device",
        Tag = dev
    };

    private static void UpdateDevicesCount(ProjectTreeNode devicesNode)
    {
        devicesNode.Name = $"设备 ({devicesNode.Children.Count})";
    }

    // ═══════════════════════════════════════════
    //  变量节点增量方法（分组 → Tag 两级）
    // ═══════════════════════════════════════════

    /// <summary>增量添加一个变量分组节点，并同步根"变量 (N)"计数。</summary>
    public void AddTagGroupNode(TagGroup group)
    {
        var tagsNode = FindRootNode("Tags");
        if (tagsNode == null) return;
        tagsNode.Children.Add(CreateTagGroupNode(group));
        UpdateTagsRootCount(tagsNode);
    }

    /// <summary>增量移除一个变量分组节点（含其下所有变量），并同步根计数。</summary>
    public void RemoveTagGroupNode(TagGroup group)
    {
        var tagsNode = FindRootNode("Tags");
        if (tagsNode == null) return;
        var groupNode = FindGroupNode(tagsNode, group);
        if (groupNode != null) tagsNode.Children.Remove(groupNode);
        UpdateTagsRootCount(tagsNode);
    }

    /// <summary>增量向指定变量分组节点下添加一个变量节点，并同步根/分组计数。</summary>
    public void AddTagNode(TagGroup group, Tag tag)
    {
        var tagsNode = FindRootNode("Tags");
        var groupNode = tagsNode == null ? null : FindGroupNode(tagsNode, group);
        if (groupNode == null)
        {
            AddTagGroupNode(group);
            groupNode = FindGroupNode(FindRootNode("Tags")!, group);
        }
        groupNode?.Children.Add(CreateTagNode(tag));
        UpdateTagsRootCount(FindRootNode("Tags")!);
        if (groupNode != null) UpdateGroupCount(groupNode);
    }

    /// <summary>增量从指定变量分组节点移除一个变量节点，并同步根/分组计数。</summary>
    public void RemoveTagNode(TagGroup group, Tag tag)
    {
        var tagsNode = FindRootNode("Tags");
        var groupNode = tagsNode == null ? null : FindGroupNode(tagsNode, group);
        if (groupNode != null)
        {
            for (int i = groupNode.Children.Count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(groupNode.Children[i].Tag, tag))
                {
                    groupNode.Children.RemoveAt(i);
                    break;
                }
            }
        }
        if (tagsNode != null) UpdateTagsRootCount(tagsNode);
        if (groupNode != null) UpdateGroupCount(groupNode);
    }

    private static ProjectTreeNode CreateTagGroupNode(TagGroup group) => new()
    {
        Name = $"{group.Name} ({group.Tags.Count})",
        IconKey = "Folder",
        NodeType = "TagGroup",
        Tag = group
    };

    private static ProjectTreeNode CreateTagNode(Tag tag) => new()
    {
        Name = tag.Name,
        IconKey = "Tag",
        NodeType = "Tag",
        Tag = tag
    };

    private void UpdateTagsRootCount(ProjectTreeNode tagsNode)
    {
        int count = 0;
        foreach (var g in tagsNode.Children)
            if (g.Tag is TagGroup tg) count += tg.Tags.Count;
        tagsNode.Name = $"变量 ({count})";
    }

    // ═══════════════════════════════════════════
    //  报警节点增量方法（分组 → Alarm 两级）
    // ═══════════════════════════════════════════

    /// <summary>增量添加一个报警分组节点，并同步根"报警 (N)"计数。</summary>
    public void AddAlarmGroupNode(AlarmGroup group)
    {
        var alarmsNode = FindRootNode("Alarms");
        if (alarmsNode == null) return;
        alarmsNode.Children.Add(CreateAlarmGroupNode(group));
        UpdateAlarmsRootCount(alarmsNode);
    }

    /// <summary>增量移除一个报警分组节点（含其下所有报警），并同步根计数。</summary>
    public void RemoveAlarmGroupNode(AlarmGroup group)
    {
        var alarmsNode = FindRootNode("Alarms");
        if (alarmsNode == null) return;
        var groupNode = FindGroupNode(alarmsNode, group);
        if (groupNode != null) alarmsNode.Children.Remove(groupNode);
        UpdateAlarmsRootCount(alarmsNode);
    }

    /// <summary>增量向指定报警分组节点下添加一个报警节点，并同步根/分组计数。</summary>
    public void AddAlarmNode(AlarmGroup group, AlarmDef alarm)
    {
        var alarmsNode = FindRootNode("Alarms");
        var groupNode = alarmsNode == null ? null : FindGroupNode(alarmsNode, group);
        if (groupNode == null)
        {
            AddAlarmGroupNode(group);
            groupNode = FindGroupNode(FindRootNode("Alarms")!, group);
        }
        groupNode?.Children.Add(CreateAlarmNode(alarm));
        UpdateAlarmsRootCount(FindRootNode("Alarms")!);
        if (groupNode != null) UpdateGroupCount(groupNode);
    }

    /// <summary>增量从指定报警分组节点移除一个报警节点，并同步根/分组计数。</summary>
    public void RemoveAlarmNode(AlarmGroup group, AlarmDef alarm)
    {
        var alarmsNode = FindRootNode("Alarms");
        var groupNode = alarmsNode == null ? null : FindGroupNode(alarmsNode, group);
        if (groupNode != null)
        {
            for (int i = groupNode.Children.Count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(groupNode.Children[i].Tag, alarm))
                {
                    groupNode.Children.RemoveAt(i);
                    break;
                }
            }
        }
        if (alarmsNode != null) UpdateAlarmsRootCount(alarmsNode);
        if (groupNode != null) UpdateGroupCount(groupNode);
    }

    private static ProjectTreeNode CreateAlarmGroupNode(AlarmGroup group) => new()
    {
        Name = $"{group.Name} ({group.Alarms.Count})",
        IconKey = "Folder",
        NodeType = "AlarmGroup",
        Tag = group
    };

    private static ProjectTreeNode CreateAlarmNode(AlarmDef alarm) => new()
    {
        Name = alarm.DataSource == DataSourceType.DirectAddress
            ? (string.IsNullOrEmpty(alarm.DirectAddress) ? alarm.Message : alarm.DirectAddress)
            : (alarm.GetBindingKey() ?? alarm.Message),
        IconKey = "Bell",
        NodeType = "Alarm",
        Tag = alarm
    };

    private void UpdateAlarmsRootCount(ProjectTreeNode alarmsNode)
    {
        int count = 0;
        foreach (var g in alarmsNode.Children)
            if (g.Tag is AlarmGroup ag) count += ag.Alarms.Count;
        alarmsNode.Name = $"报警 ({count})";
    }

    /// <summary>更新分组节点（变量分组/报警分组通用）"(名称) (N)"计数文本。</summary>
    private static void UpdateGroupCount(ProjectTreeNode groupNode)
    {
        if (groupNode.Tag is TagGroup tg)
            groupNode.Name = $"{tg.Name} ({tg.Tags.Count})";
        else if (groupNode.Tag is AlarmGroup ag)
            groupNode.Name = $"{ag.Name} ({ag.Alarms.Count})";
    }

    /// <summary>在指定根节点下按 Tag 引用查找分组节点。</summary>
    private static ProjectTreeNode? FindGroupNode(ProjectTreeNode rootNode, object tag)
    {
        foreach (var child in rootNode.Children)
            if (ReferenceEquals(child.Tag, tag)) return child;
        return null;
    }

    /// <summary>查找指定 NodeType 的根节点（如 Screens）。</summary>
    private ProjectTreeNode? FindRootNode(string nodeType)
    {
        foreach (var root in Nodes)
            if (root.NodeType == nodeType) return root;
        return null;
    }

    /// <summary>从指定画面移除控件树节点（增量更新）</summary>
    public void RemoveWidgetNode(Screen screen, Widget widget)
    {
        var screenNode = FindScreenNode(screen);
        if (screenNode == null) return;
        for (int i = screenNode.Children.Count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(screenNode.Children[i].Tag, widget))
            {
                screenNode.Children.RemoveAt(i);
                return;
            }
        }
    }

    /// <summary>全量同步指定画面下的 Widget 子树（用于撤销/重做后重建）</summary>
    public void SyncScreenWidgets(Screen screen)
    {
        var screenNode = FindScreenNode(screen);
        if (screenNode == null) return;
        screenNode.Children.Clear();
        foreach (var widget in screen.Widgets)
            screenNode.Children.Add(CreateWidgetNode(screen, widget));
    }

    /// <summary>增量刷新指定画面下控件节点的越界标记（保留选中/展开状态，用于拖动结束等低频操作）。</summary>
    public void RefreshWidgetBounds(Screen screen)
    {
        var screenNode = FindScreenNode(screen);
        if (screenNode == null) return;
        foreach (var node in screenNode.Children)
        {
            if (node.NodeType != "Widget" || node.Tag is not Widget widget) continue;
            node.IsOutOfBounds = ProjectChecker.IsOutOfBounds(widget, screen.Width, screen.Height);
        }
    }

    /// <summary>构建控件树节点（含越界状态计算，判定与画布蒙层/工程检查一致）。</summary>
    private ProjectTreeNode CreateWidgetNode(Screen screen, Widget widget)
    {
        return new ProjectTreeNode
        {
            Name = $"{widget.Name} ({WidgetTypeName(widget)})",
            IconKey = "Cube",
            NodeType = "Widget",
            Tag = widget,
            IsOutOfBounds = ProjectChecker.IsOutOfBounds(widget, screen.Width, screen.Height)
        };
    }

    /// <summary>将 Widget 类型映射为可读名称（优先使用 WidgetRegistry）</summary>
    private string WidgetTypeName(Widget widget)
    {
        return _widgetRegistry.GetDiscriminator(widget.GetType()) ?? widget.GetType().Name;
    }

    /// <summary>在树中查找指定画面的节点（平铺结构）</summary>
    private ProjectTreeNode? FindScreenNode(Screen screen)
    {
        foreach (var root in Nodes)
        {
            if (root.NodeType != "Screens") continue;
            foreach (var child in root.Children)
            {
                if (ReferenceEquals(child.Tag, screen))
                    return child;
            }
            return null;
        }
        return null;
    }

    /// <summary>选中的节点</summary>
    [ObservableProperty]
    private ProjectTreeNode? _selectedNode;
}

public partial class ProjectTreeNode : ObservableObject
{
    public string Name { get; set; } = "";
    public string IconKey { get; set; } = "Circle";
    public string NodeType { get; set; } = "";
    public object? Tag { get; set; }
    public ObservableCollection<ProjectTreeNode> Children { get; } = new();

    /// <summary>控件节点是否越出画面边界（用于工程树警告图标标记）</summary>
    [ObservableProperty]
    private bool _isOutOfBounds;
}
