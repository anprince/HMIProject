using Hmi.Core;
using Hmi.Drivers;
using Hmi.Engine;

namespace Hmi.Tests;

/// <summary>M2 配方管理测试——下载/上传/校验/持久化</summary>
public class M2_RecipeTests
{
    [Fact]
    public void RecipeField_MinMax_DefaultNull()
    {
        var field = new RecipeField { TagName = "Var1", Value = 100 };
        Assert.Null(field.Min);
        Assert.Null(field.Max);
    }

    [Fact]
    public void RecipeField_MinMax_SetAndSerialize()
    {
        var field = new RecipeField { TagName = "Speed", Value = 50, Min = 0, Max = 100 };
        Assert.Equal(0, field.Min);
        Assert.Equal(100, field.Max);
    }

    [Fact]
    public void RecipeManager_ValidateField_WithinRange()
    {
        var field = new RecipeField { TagName = "Temp", Min = 0, Max = 100 };

        Assert.True(RecipeManager.ValidateField(field, 50, out _));
    }

    [Fact]
    public void RecipeManager_ValidateField_BelowMin_Fails()
    {
        var field = new RecipeField { TagName = "Temp", Min = 10, Max = 100 };

        Assert.False(RecipeManager.ValidateField(field, 5, out var error));
        Assert.Contains("低于最小值", error);
    }

    [Fact]
    public void RecipeManager_ValidateField_AboveMax_Fails()
    {
        var field = new RecipeField { TagName = "Speed", Min = 0, Max = 200 };

        Assert.False(RecipeManager.ValidateField(field, 250, out var error));
        Assert.Contains("超过最大值", error);
    }

    [Fact]
    public void RecipeManager_ValidateField_NoLimits_Passes()
    {
        var field = new RecipeField { TagName = "Any", Min = null, Max = null };

        Assert.True(RecipeManager.ValidateField(field, 9999, out _));
    }

    [Fact]
    public async Task RecipeManager_Download_ValidatesAndWrites()
    {
        var sim = new SimDriver("Sim");
        await sim.ConnectAsync();
        // 注册地址以便写入
        sim.Register("T1", 0);
        sim.Register("T2", 0);

        var fieldDefs = new List<RecipeField>
        {
            new() { TagName = "T1", Min = 0, Max = 100 },
            new() { TagName = "T2", Min = 0, Max = 50 }
        };
        var recipe = new Recipe
        {
            Name = "Recipe1",
            Fields =
            {
                new() { TagName = "T1", Value = 75 },  // valid
                new() { TagName = "T2", Value = 99 }   // out of range!
            }
        };

        var mgr = new RecipeManager();
        var result = await mgr.DownloadAsync(recipe, sim, fieldDefs);

        Assert.Equal(1, result.SuccessCount);
        Assert.Equal(2, result.TotalCount);
        Assert.Single(result.Errors);
        Assert.Contains("T2", result.Errors[0]);
    }

    [Fact]
    public async Task RecipeManager_Upload_ReadsFromDriver()
    {
        var sim = new SimDriver("Sim");
        await sim.ConnectAsync();
        sim.Register("T1", 42.5);
        sim.Register("T2", 88.0);

        var group = new RecipeGroup
        {
            Name = "TestGroup",
            Recipes =
            {
                new Recipe
                {
                    Name = "Default",
                    Fields =
                    {
                        new() { TagName = "T1", Value = 0 },
                        new() { TagName = "T2", Value = 0 }
                    }
                }
            }
        };

        var mgr = new RecipeManager();
        var uploaded = await mgr.UploadAsync(group, sim);

        Assert.Equal("TestGroup_uploaded", uploaded.Name);
        Assert.Equal(2, uploaded.Fields.Count);
        Assert.Equal(42.5, uploaded.Fields[0].Value);
        Assert.Equal(88.0, uploaded.Fields[1].Value);
    }

    [Fact]
    public void RecipeGroup_Defaults_Works()
    {
        var group = new RecipeGroup { Name = "G1" };
        Assert.NotEmpty(group.Id);
        Assert.Empty(group.Recipes);
    }

    [Fact]
    public void RecipeGroup_AddRecipes_Works()
    {
        var group = new RecipeGroup { Name = "MotorParams" };
        group.Recipes.Add(new Recipe { Name = "Fast", Fields = { new() { TagName = "Speed", Value = 200 } } });
        group.Recipes.Add(new Recipe { Name = "Slow", Fields = { new() { TagName = "Speed", Value = 50 } } });

        Assert.Equal(2, group.Recipes.Count);
        Assert.Equal("Fast", group.Recipes[0].Name);
        Assert.Equal(200, group.Recipes[0].Fields[0].Value);
    }
}
