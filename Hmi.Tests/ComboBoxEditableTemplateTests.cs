using System.Threading;
using System.Windows;
using System.Windows.Controls;

namespace Hmi.Tests;

/// <summary>
/// 全局 ComboBox 模板的可编辑模式回归测试。
/// <para>
/// WPF 在 <c>IsEditable=True</c> 时只把 Text 写进 <c>PART_EditableTextBox</c>，
/// 不再更新 <c>SelectionBoxItem</c>（<c>ComboBox.Update()</c>：
/// <c>if (IsEditable) UpdateEditableTextBox(); else UpdateSelectionBoxItem();</c>）。
/// 模板缺这个部件时，属性面板的"多语言 Key / 变量选择"等可编辑下拉会表现为
/// "模型里有值、界面一片空白且无法输入"。
/// </para>
/// WPF 元素必须在 STA 线程创建，故用例统一经由 RunInSta 执行。
/// </summary>
public class ComboBoxEditableTemplateTests
{
    private static void RunInSta(Action action)
    {
        Exception? error = null;
        var t = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (error != null) throw error;
    }

    private static ComboBox CreateEditableComboBox(bool applyTemplate = true)
    {
        // 直接加载主题 XAML（构建时复制到输出目录）：不依赖 pack:// 方案注册，
        // 也不用起 Application，测试进程里可以直接构建模板。
        var xamlPath = Path.Combine(AppContext.BaseDirectory, "Themes", "CommonControls.xaml");
        var dictionary = (ResourceDictionary)System.Windows.Markup.XamlReader.Parse(File.ReadAllText(xamlPath));

        var comboBox = new ComboBox
        {
            Style = (Style)dictionary[typeof(ComboBox)],
            IsEditable = true,
            ItemsSource = new[] { "主画面.GoPage2.Label", "第二页.GoHome.Label" },
        };

        if (applyTemplate)
        {
            comboBox.Measure(new Size(240, 30));
            comboBox.Arrange(new Rect(0, 0, 240, 30));
            comboBox.ApplyTemplate();
        }

        return comboBox;
    }

    [Fact]
    public void EditableComboBox_Template_HasVisibleEditableTextBox() => RunInSta(() =>
    {
        var comboBox = CreateEditableComboBox();

        var textBox = comboBox.Template.FindName("PART_EditableTextBox", comboBox) as TextBox;
        Assert.NotNull(textBox);
        Assert.Equal(Visibility.Visible, textBox!.Visibility);

        // 只读展示层必须让位，否则两套文字会叠在一起
        var contentSite = comboBox.Template.FindName("ContentSite", comboBox) as ContentPresenter;
        Assert.NotNull(contentSite);
        Assert.Equal(Visibility.Collapsed, contentSite!.Visibility);
    });

    [Fact]
    public void EditableComboBox_Text_IsShownInEditableTextBox() => RunInSta(() =>
    {
        var comboBox = CreateEditableComboBox();
        var textBox = (TextBox)comboBox.Template.FindName("PART_EditableTextBox", comboBox)!;

        comboBox.Text = "主画面.GoPage2.Label";

        Assert.Equal("主画面.GoPage2.Label", textBox.Text);
    });

    [Fact]
    public void EditableComboBox_TextSetBeforeTemplate_IsShownAfterApply() => RunInSta(() =>
    {
        // 属性面板的真实时序：绑定先写入 ComboBox.Text，模板随后才实例化
        var comboBox = CreateEditableComboBox(applyTemplate: false);
        comboBox.Text = "主画面.GoPage2.Label";

        comboBox.Measure(new Size(240, 30));
        comboBox.Arrange(new Rect(0, 0, 240, 30));
        comboBox.ApplyTemplate();

        var textBox = (TextBox)comboBox.Template.FindName("PART_EditableTextBox", comboBox)!;
        Assert.Equal("主画面.GoPage2.Label", textBox.Text);
    });

    [Fact]
    public void NonEditableComboBox_StillShowsSelectionBoxItem() => RunInSta(() =>
    {
        var comboBox = CreateEditableComboBox();

        comboBox.IsEditable = false;
        comboBox.SelectedItem = "第二页.GoHome.Label";

        var contentSite = comboBox.Template.FindName("ContentSite", comboBox) as ContentPresenter;
        Assert.NotNull(contentSite);
        Assert.Equal(Visibility.Visible, contentSite!.Visibility);
        Assert.Equal("第二页.GoHome.Label", contentSite.Content);
    });
}
