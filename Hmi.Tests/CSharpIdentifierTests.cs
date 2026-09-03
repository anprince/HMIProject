using Hmi.Core.Validation;
using Xunit;

namespace Hmi.Tests;

/// <summary>Hmi.Core.Validation.CSharpIdentifier 校验工具测试</summary>
public class CSharpIdentifierTests
{
    [Theory]
    [InlineData("PLC_Group")]
    [InlineData("变量组1")]
    [InlineData("_private")]
    [InlineData("Group_2")]
    [InlineData("a")]
    [InlineData("_")]
    public void ValidIdentifiers_ShouldPass(string name)
    {
        Assert.True(CSharpIdentifier.IsValidCSharpIdentifier(name));
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public void EmptyOrNull_ShouldFail(string? name)
    {
        Assert.False(CSharpIdentifier.IsValidCSharpIdentifier(name));
    }

    [Theory]
    [InlineData("1Group")]
    [InlineData("my-group")]
    [InlineData("my name")]
    [InlineData("my.name")]
    [InlineData("int@")]
    public void InvalidCharacters_ShouldFail(string name)
    {
        Assert.False(CSharpIdentifier.IsValidCSharpIdentifier(name));
    }

    [Theory]
    [InlineData("class")]
    [InlineData("int")]
    [InlineData("bool")]
    [InlineData("double")]
    [InlineData("string")]
    [InlineData("var")]
    [InlineData("return")]
    [InlineData("void")]
    [InlineData("if")]
    [InlineData("else")]
    [InlineData("for")]
    [InlineData("while")]
    [InlineData("new")]
    [InlineData("null")]
    [InlineData("true")]
    [InlineData("false")]
    [InlineData("this")]
    [InlineData("namespace")]
    [InlineData("using")]
    [InlineData("public")]
    [InlineData("private")]
    [InlineData("static")]
    public void CSharpKeywords_ShouldFail(string name)
    {
        Assert.False(CSharpIdentifier.IsValidCSharpIdentifier(name));
    }

    [Theory]
    [InlineData("class1")]
    [InlineData("Int")]
    [InlineData("VAR")]
    [InlineData("MyClass")]
    public void KeywordLikeButNotKeyword_ShouldPass(string name)
    {
        Assert.True(CSharpIdentifier.IsValidCSharpIdentifier(name));
    }
}
