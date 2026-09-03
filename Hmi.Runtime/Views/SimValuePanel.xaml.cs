using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Hmi.Runtime.Views;

/// <summary>模拟变量条目</summary>
public class SimVarEntry : INotifyPropertyChanged
{
    public string Name { get; set; } = "";
    private double _value;
    public double Value
    {
        get => _value;
        set { _value = value; OnPropertyChanged(nameof(Value)); OnPropertyChanged(nameof(DisplayValue)); }
    }

    public string DisplayValue
    {
        get => Value.ToString("F2");
        set
        {
            if (double.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out var v))
                Value = v;
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>手动置值面板——运行时浮窗，用于模拟调试</summary>
public partial class SimValuePanel : Window
{
    private readonly ObservableCollection<SimVarEntry> _vars = new();

    public SimValuePanel()
    {
        InitializeComponent();
        VarList.ItemsSource = _vars;

        // 默认示例变量
        _vars.Add(new SimVarEntry { Name = "Temperature", Value = 25.0 });
        _vars.Add(new SimVarEntry { Name = "Motor_Speed", Value = 0.0 });
        _vars.Add(new SimVarEntry { Name = "Flow_Rate", Value = 80.0 });
    }

    /// <summary>获取当前所有变量快照</summary>
    public IReadOnlyDictionary<string, double> GetValues()
    {
        var dict = new Dictionary<string, double>();
        foreach (var v in _vars)
            dict[v.Name] = v.Value;
        return dict;
    }

    /// <summary>更新变量值（从外部 SimDriver 同步）</summary>
    public void UpdateValue(string name, double value)
    {
        var entry = FindOrCreate(name);
        entry.Value = value;
    }

    private SimVarEntry FindOrCreate(string name)
    {
        foreach (var v in _vars)
            if (v.Name == name) return v;

        var entry = new SimVarEntry { Name = name };
        _vars.Add(entry);
        return entry;
    }

    private void AddVar_Click(object sender, RoutedEventArgs e)
    {
        var name = NewVarName.Text.Trim();
        if (string.IsNullOrWhiteSpace(name)) return;

        FindOrCreate(name);
        NewVarName.Text = "";
    }

    private void ValueBox_KeyDown(object sender, KeyEventArgs e)
    {
        // Enter 确认输入
    }

    private void StepUp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is SimVarEntry entry)
            entry.Value += 1.0;
    }

    private void StepDown_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is SimVarEntry entry)
            entry.Value -= 1.0;
    }
}
