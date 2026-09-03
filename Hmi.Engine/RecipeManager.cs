using Hmi.Core;
using NLog;

namespace Hmi.Engine;

/// <summary>配方管理器——配方下载/上传/值校验</summary>
public sealed class RecipeManager
{
    private static readonly ILogger Logger = LogManager.GetCurrentClassLogger();

    /// <summary>将配方值写入 PLC（下载），含值范围校验</summary>
    /// <param name="recipe">目标配方</param>
    /// <param name="driver">设备驱动</param>
    /// <param name="recipeFields">配方字段定义（含 Min/Max 用于校验）</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>写入结果（成功数/总数 + 校验错误列表）</returns>
    public async Task<DownloadResult> DownloadAsync(
        Recipe recipe, IDeviceDriver driver,
        List<RecipeField> recipeFields,
        CancellationToken ct = default)
    {
        int success = 0;
        var errors = new List<string>();

        foreach (var field in recipe.Fields)
        {
            ct.ThrowIfCancellationRequested();

            // ─── 值范围校验 ───
            var def = recipeFields.FirstOrDefault(f => f.TagName == field.TagName);
            if (def != null)
            {
                if (!ValidateField(def, field.Value, out var errMsg))
                {
                    errors.Add($"{field.TagName}: {errMsg}");
                    continue; // 跳过错值
                }
            }

            try
            {
                // 尝试根据值的实际类型写入
                var dataType = field.Value switch
                {
                    int => DataType.Int32,
                    double => DataType.Double,
                    float => DataType.Float,
                    short => DataType.Int16,
                    bool => DataType.Bool,
                    string => DataType.String,
                    _ => DataType.Int32
                };

                if (await driver.WriteAsync(field.TagName, field.Value, dataType, ct))
                    success++;
                else
                    errors.Add($"{field.TagName}: 写入失败");
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Download field {Tag} failed", field.TagName);
                errors.Add($"{field.TagName}: {ex.Message}");
            }
        }

        Logger.Info("Recipe download: {Success}/{Total} success, {Errors} errors", success, recipe.Fields.Count, errors.Count);
        return new DownloadResult(success, recipe.Fields.Count, errors);
    }

    /// <summary>从 PLC 上传当前值作为配方（上传）</summary>
    public async Task<Recipe> UploadAsync(RecipeGroup group, IDeviceDriver driver, CancellationToken ct = default)
    {
        var recipe = new Recipe { Name = group.Name + "_uploaded" };
        var fields = group.Recipes.FirstOrDefault()?.Fields ?? new List<RecipeField>();
        if (fields.Count == 0) return recipe;

        var tagRefs = fields.Select(f => new TagRef(f.TagName, f.TagName, DataType.Int32)).ToArray();
        var values = await driver.ReadBatchAsync(tagRefs, ct);

        for (int i = 0; i < values.Length; i++)
        {
            if (i >= fields.Count) break;
            if (values[i].Quality == Quality.Good)
                recipe.Fields.Add(new RecipeField { TagName = fields[i].TagName, Value = values[i].Raw ?? 0 });
        }

        Logger.Info("Recipe uploaded: {Name}, {Count} fields", recipe.Name, recipe.Fields.Count);
        return recipe;
    }

    /// <summary>校验单个配方字段的值是否在 Min/Max 范围内</summary>
    public static bool ValidateField(RecipeField field, object value, out string? error)
    {
        error = null;
        if (field.Min == null && field.Max == null) return true;

        double numericValue;
        try
        {
            numericValue = Convert.ToDouble(value);
        }
        catch
        {
            error = "值无法转换为数字";
            return false;
        }

        if (field.Min.HasValue && numericValue < field.Min.Value)
        {
            error = $"值 {numericValue} 低于最小值 {field.Min.Value}";
            return false;
        }

        if (field.Max.HasValue && numericValue > field.Max.Value)
        {
            error = $"值 {numericValue} 超过最大值 {field.Max.Value}";
            return false;
        }

        return true;
    }

    /// <summary>下载结果</summary>
    public readonly record struct DownloadResult(int SuccessCount, int TotalCount, List<string> Errors);
}
