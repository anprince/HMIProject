using Hmi.Core;

namespace Hmi.Tests;

public class CoreModelTests
{
    [Fact]
    public void PointD_Arithmetic_Works()
    {
        var a = new PointD(10, 20);
        var b = new PointD(5, 8);
        Assert.Equal(new PointD(15, 28), a + b);
        Assert.Equal(new PointD(5, 12), a - b);
    }

    [Fact]
    public void RectD_Contains_Works()
    {
        var r = new RectD(0, 0, 100, 50);
        Assert.True(r.Contains(new PointD(50, 25)));
        Assert.False(r.Contains(new PointD(120, 60)));
    }

    [Fact]
    public void TagValue_Bad_Returns_Bad_Quality()
    {
        var tv = TagValue.Bad("T1");
        Assert.Equal("T1", tv.TagId);
        Assert.Equal(Quality.Bad, tv.Quality);
        Assert.Null(tv.Raw);
    }

    [Fact]
    public void TagValue_CommError_Returns_CommError_Quality()
    {
        var tv = TagValue.CommError("T1");
        Assert.Equal(Quality.CommError, tv.Quality);
    }

    [Fact]
    public void ColorArgb_FromRgb_Sets_Alpha_To_255()
    {
        var c = ColorArgb.FromRgb(128, 64, 32);
        Assert.Equal((byte)255, c.A);
        Assert.Equal((byte)128, c.R);
        Assert.Equal((byte)64, c.G);
        Assert.Equal((byte)32, c.B);
    }

    [Fact]
    public void Tag_Serialization_RoundTrip_PreservesValues()
    {
        var tag = new Tag
        {
            Name = "Motor_Speed",
            DeviceId = "PLC1",
            Address = "D100",
            DataType = DataType.Int32,
            Access = AccessMode.ReadOnly,
            Scan = ScanClass.Fast,
            Scale = 1.5,
            Offset = 10.0,
            Unit = "rpm",
            Comment = "主轴转速"
        };
        var json = System.Text.Json.JsonSerializer.Serialize(tag);
        var restored = System.Text.Json.JsonSerializer.Deserialize<Tag>(json)!;

        Assert.Equal(tag.Name, restored.Name);
        Assert.Equal(tag.DeviceId, restored.DeviceId);
        Assert.Equal(tag.Address, restored.Address);
        Assert.Equal(tag.DataType, restored.DataType);
        Assert.Equal(tag.Access, restored.Access);
        Assert.Equal(tag.Scan, restored.Scan);
        Assert.Equal(tag.Scale, restored.Scale);
        Assert.Equal(tag.Offset, restored.Offset);
        Assert.Equal(tag.Unit, restored.Unit);
        Assert.Equal(tag.Comment, restored.Comment);
    }

    [Fact]
    public void Project_Serialization_RoundTrip_WithNestedObjects()
    {
        var project = new Project
        {
            Name = "TestProj",
            BaseResolution = new SizeD(1280, 800),
            DefaultLanguage = "en",
            Devices = { new DeviceConfig { Id = "PLC1", PlcType = PlcType.ModbusTcp, Host = "10.0.0.1", Port = 502 } },
            TagGroups =
            {
                new TagGroup
                {
                    Name = "默认分组",
                    Tags =
                    {
                        new Tag { Name = "T1", DeviceId = "PLC1", Address = "D0", DataType = DataType.Double },
                        new Tag { Name = "T2", DeviceId = "PLC1", Address = "D2", DataType = DataType.Int16 }
                    }
                }
            },
            Screens =
            {
                new Screen { Name = "Main", Width = 1024, Height = 768 },
                new Screen { Name = "Settings", Width = 800, Height = 600 }
            }
        };

        var options = new System.Text.Json.JsonSerializerOptions
        {
            PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase
        };

        var json = System.Text.Json.JsonSerializer.Serialize(project, options);
        var restored = System.Text.Json.JsonSerializer.Deserialize<Project>(json, options)!;

        Assert.Equal("TestProj", restored.Name);
        Assert.Equal(new SizeD(1280, 800), restored.BaseResolution);
        Assert.Equal("en", restored.DefaultLanguage);
        Assert.Single(restored.Devices);
        Assert.Single(restored.TagGroups);
        Assert.Equal(2, restored.AllTags.Count());
        Assert.Equal(2, restored.Screens.Count);
        Assert.Equal("Main", restored.Screens[0].Name);
        Assert.Equal(1024, restored.Screens[0].Width);
        Assert.Equal(768, restored.Screens[0].Height);
    }

    // ─── ColorArgb Parse & JSON Roundtrip ───

    [Fact]
    public void ColorArgb_Parse_6CharHex_WithHash()
    {
        var c = ColorArgb.Parse("#FF00FF");
        Assert.Equal((byte)255, c.A);
        Assert.Equal((byte)255, c.R);
        Assert.Equal((byte)0, c.G);
        Assert.Equal((byte)255, c.B);
    }

    [Fact]
    public void ColorArgb_Parse_6CharHex_WithoutHash()
    {
        var c = ColorArgb.Parse("00FF00");
        Assert.Equal((byte)255, c.A);
        Assert.Equal((byte)0, c.R);
        Assert.Equal((byte)255, c.G);
        Assert.Equal((byte)0, c.B);
    }

    [Fact]
    public void ColorArgb_Parse_8CharHex()
    {
        var c = ColorArgb.Parse("#8000FF00");
        Assert.Equal((byte)128, c.A);
        Assert.Equal((byte)0, c.R);
        Assert.Equal((byte)255, c.G);
        Assert.Equal((byte)0, c.B);
    }

    [Fact]
    public void ColorArgb_Parse_3CharHex()
    {
        var c = ColorArgb.Parse("#F00");
        Assert.Equal((byte)255, c.A);
        Assert.Equal((byte)255, c.R);
        Assert.Equal((byte)0, c.G);
        Assert.Equal((byte)0, c.B);
    }

    [Fact]
    public void ColorArgb_ToString_Opaque_Outputs6Char()
    {
        var c = new ColorArgb(255, 255, 0, 255);
        var s = c.ToString();
        Assert.Equal("#FF00FF", s);
        Assert.Equal(7, s.Length); // # + 6 hex
    }

    [Fact]
    public void ColorArgb_ToString_SemiTransparent_Outputs8Char()
    {
        var c = new ColorArgb(128, 0, 255, 0);
        var s = c.ToString();
        Assert.Equal("#8000FF00", s);
        Assert.Equal(9, s.Length); // # + 8 hex
    }

    [Fact]
    public void ColorArgb_Parse_RoundTrip_6Char()
    {
        var original = new ColorArgb(255, 33, 150, 243);
        var hex = original.ToString();
        var parsed = ColorArgb.Parse(hex);
        Assert.Equal(original, parsed);
    }

    [Fact]
    public void ColorArgb_Parse_RoundTrip_8Char()
    {
        var original = new ColorArgb(128, 0, 0, 0);
        var hex = original.ToString();
        var parsed = ColorArgb.Parse(hex);
        Assert.Equal(original, parsed);
    }

    [Fact]
    public void ColorArgb_Json_RoundTrip_6Char()
    {
        var options = new System.Text.Json.JsonSerializerOptions
        {
            Converters = { new ColorArgbJsonConverter() }
        };
        var original = new ColorArgb(255, 33, 150, 243);
        var json = System.Text.Json.JsonSerializer.Serialize(original, options);
        var restored = System.Text.Json.JsonSerializer.Deserialize<ColorArgb>(json, options);
        Assert.Equal(original, restored);
        Assert.Contains("\"#2196F3\"", json);
    }

    [Fact]
    public void ColorArgb_Json_RoundTrip_8Char()
    {
        var options = new System.Text.Json.JsonSerializerOptions
        {
            Converters = { new ColorArgbJsonConverter() }
        };
        var original = new ColorArgb(128, 0, 0, 0);
        var json = System.Text.Json.JsonSerializer.Serialize(original, options);
        var restored = System.Text.Json.JsonSerializer.Deserialize<ColorArgb>(json, options);
        Assert.Equal(original, restored);
        Assert.Contains("\"#80000000\"", json);
    }
}
