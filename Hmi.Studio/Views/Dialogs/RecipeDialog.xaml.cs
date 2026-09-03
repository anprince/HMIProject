using System.Collections.ObjectModel;
using System.Text.Json;
using System.Windows;
using Hmi.Core;
using Hmi.Studio.Services;

namespace Hmi.Studio.Views.Dialogs;

public partial class RecipeDialog : Window
{
    public ObservableCollection<RecipeGroup> Groups { get; } = new();
    public ObservableCollection<string> AllTagNames { get; } = new();

    private readonly IMessageDialogService _dialogService;
    private readonly IFileDialogService _fileDialogService;

    private RecipeGroup? _selectedGroup;
    public RecipeGroup? SelectedGroup
    {
        get => _selectedGroup;
        set
        {
            _selectedGroup = value;
            IsGroupSelected = value != null;
            RefreshRecipes();
        }
    }

    private Recipe? _selectedRecipe;
    public Recipe? SelectedRecipe
    {
        get => _selectedRecipe;
        set
        {
            _selectedRecipe = value;
            if (value != null)
                RecipeName = value.Name;
            IsRecipeSelected = value != null;
            RefreshFields();
        }
    }

    public ObservableCollection<Recipe> Recipes { get; } = new();
    public ObservableCollection<RecipeField> Fields { get; } = new();

    private string _recipeName = "";
    public string RecipeName
    {
        get => _recipeName;
        set
        {
            _recipeName = value;
            if (SelectedRecipe != null)
                SelectedRecipe.Name = value;
        }
    }

    private bool _isGroupSelected;
    public bool IsGroupSelected
    {
        get => _isGroupSelected;
        set { _isGroupSelected = value; /* trigger binding refresh */ }
    }

    private bool _isRecipeSelected;
    public bool IsRecipeSelected
    {
        get => _isRecipeSelected;
        set { _isRecipeSelected = value; /* trigger binding refresh */ }
    }

    private bool _committed;

    /// <summary>原始构造函数（向后兼容）</summary>
    public RecipeDialog(IEnumerable<RecipeGroup> existingGroups)
        : this(existingGroups, Array.Empty<string>(), null!, null!)
    {
    }

    /// <summary>含变量名列表的构造函数</summary>
    public RecipeDialog(IEnumerable<RecipeGroup> existingGroups, IEnumerable<string> tagNames,
        IMessageDialogService dialogService, IFileDialogService fileDialogService)
    {
        InitializeComponent();
        DataContext = this;
        _dialogService = dialogService;
        _fileDialogService = fileDialogService;

        foreach (var group in existingGroups)
            Groups.Add(group);

        foreach (var tagName in tagNames)
            AllTagNames.Add(tagName);
    }

    public List<RecipeGroup> GetResult() => _committed ? Groups.ToList() : new List<RecipeGroup>();

    // ─── 组操作 ───

    private void GroupListBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        // 通过绑定 SelectedGroup 自动触发 RefreshRecipes
    }

    private void AddGroup_Click(object sender, RoutedEventArgs e)
    {
        var group = new RecipeGroup { Name = $"配方组{Groups.Count + 1}" };
        Groups.Add(group);
        SelectedGroup = group;
    }

    private void DeleteGroup_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedGroup != null)
        {
            Groups.Remove(SelectedGroup);
            SelectedGroup = Groups.FirstOrDefault();
        }
    }

    // ─── 配方操作 ───

    private void RefreshRecipes()
    {
        Recipes.Clear();
        Fields.Clear();
        SelectedRecipe = null;
        if (SelectedGroup != null)
        {
            foreach (var recipe in SelectedGroup.Recipes)
                Recipes.Add(recipe);
        }
    }

    private void AddRecipe_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedGroup == null) return;

        var recipe = new Recipe { Name = $"配方{Recipes.Count + 1}" };
        SelectedGroup.Recipes.Add(recipe);
        Recipes.Add(recipe);
        SelectedRecipe = recipe;
    }

    private void DeleteRecipe_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedGroup == null || SelectedRecipe == null) return;

        SelectedGroup.Recipes.Remove(SelectedRecipe);
        Recipes.Remove(SelectedRecipe);
        SelectedRecipe = Recipes.FirstOrDefault();
    }

    // ─── 字段操作 ───

    private void RefreshFields()
    {
        Fields.Clear();
        if (SelectedRecipe != null)
        {
            foreach (var field in SelectedRecipe.Fields)
                Fields.Add(field);
        }
    }

    private void AddField_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedRecipe == null) return;

        var tagName = AllTagNames.Count > 0 ? AllTagNames[0] : $"Var{Fields.Count + 1}";
        var field = new RecipeField { TagName = tagName, Value = 0 };
        SelectedRecipe.Fields.Add(field);
        Fields.Add(field);
    }

    private void DeleteField_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedRecipe == null) return;

        var selected = FieldGrid.SelectedItems.Cast<RecipeField>().ToList();
        foreach (var field in selected)
        {
            SelectedRecipe.Fields.Remove(field);
            Fields.Remove(field);
        }
    }

    // ─── 导入/导出 ───

    private void ExportRecipe_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedGroup == null) return;

        var path = _fileDialogService.ShowSaveFileDialog(
            "Recipe JSON|*.recipe|All Files|*.*", "导出配方组",
            $"{SelectedGroup.Name}.recipe", ".recipe");
        if (path != null)
        {
            try
            {
                var json = JsonSerializer.Serialize(SelectedGroup, new JsonSerializerOptions { WriteIndented = true });
                System.IO.File.WriteAllText(path, json);
                _dialogService.ShowInfo($"配方组已导出到:\n{path}", "导出成功");
            }
            catch (Exception ex)
            {
                _dialogService.ShowError($"导出失败: {ex.Message}", "错误");
            }
        }
    }

    private void ImportRecipe_Click(object sender, RoutedEventArgs e)
    {
        var path = _fileDialogService.ShowOpenFileDialog("Recipe JSON|*.recipe|All Files|*.*", "导入配方组");
        if (path != null)
        {
            try
            {
                var json = System.IO.File.ReadAllText(path);
                var group = JsonSerializer.Deserialize<RecipeGroup>(json);
                if (group == null)
                {
                    _dialogService.ShowWarning("文件格式无效", "导入失败");
                    return;
                }
                // 确保 ID 唯一
                group.Id = Guid.NewGuid().ToString();
                Groups.Add(group);
                SelectedGroup = group;
                _dialogService.ShowInfo($"配方组 \"{group.Name}\" 已导入 ({group.Recipes.Count} 个配方)", "导入成功");
            }
            catch (Exception ex)
            {
                _dialogService.ShowError($"导入失败: {ex.Message}", "错误");
            }
        }
    }

    // ─── 确定/取消 ───

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        // 去重检查
        var dupes = Groups.GroupBy(g => g.Name).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (dupes.Count > 0)
        {
            _dialogService.ShowWarning($"配方组名重复: {string.Join(", ", dupes)}", "校验错误");
            return;
        }
        _committed = true;
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
