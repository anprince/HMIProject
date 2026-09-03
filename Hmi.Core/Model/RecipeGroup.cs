namespace Hmi.Core;

/// <summary>配方条目：变量名→目标值</summary>
public sealed class RecipeField
{
    public string TagName { get; set; } = "";
    public object Value { get; set; } = 0;
    public double? Min { get; set; }  // 值范围下限（null=无下限）
    public double? Max { get; set; }  // 值范围上限（null=无上限）

    /// <summary>值是否超出 Min/Max 范围（用于 UI 行高亮）</summary>
    public bool IsOutOfRange
    {
        get
        {
            if (Value == null) return false;

            if (Value is not IConvertible) return false;
            var d = Convert.ToDouble(Value);

            if (Min.HasValue && d < Min.Value) return true;
            if (Max.HasValue && d > Max.Value) return true;
            return false;
        }
    }
}

/// <summary>配方记录</summary>
public sealed class Recipe
{
    public string Name { get; set; } = "";
    public List<RecipeField> Fields { get; set; } = new();
}

/// <summary>配方组</summary>
public sealed class RecipeGroup
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = "";
    public List<Recipe> Recipes { get; set; } = new();
}
