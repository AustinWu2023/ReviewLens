using ReviewLens.Application.Reviews;

namespace ReviewLens.UnitTests.Reviews;

public sealed class ProjectFileSettingsTests
{
    [Fact]
    public void Parse_ReadsCommonProperties()
    {
        var settings = ProjectFileSettings.Parse("""
            <Project Sdk="Microsoft.NET.Sdk.Web">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <Nullable>enable</Nullable>
                <ImplicitUsings>enable</ImplicitUsings>
                <LangVersion>12</LangVersion>
                <NoWarn>$(NoWarn);1591,CA2007</NoWarn>
              </PropertyGroup>
              <ItemGroup>
                <Using Include="System.Text.Json" />
                <Using Include="System.Math" Static="true" />
                <Using Include="Microsoft.Extensions.Logging.ILogger" Alias="Log" />
                <Using Remove="System.Net.Http" />
              </ItemGroup>
            </Project>
            """);

        Assert.Equal("Microsoft.NET.Sdk.Web", settings.Sdk);
        Assert.Equal(NullableSetting.Enable, settings.Nullable);
        Assert.True(settings.ImplicitUsings);
        Assert.Equal("12", settings.LangVersion);
        Assert.Equal(["CS1591", "CA2007"], settings.NoWarn);
        Assert.Equal(
            [new ProjectUsing("System.Text.Json"), new ProjectUsing("System.Math", IsStatic: true), new ProjectUsing("Microsoft.Extensions.Logging.ILogger", "Log")],
            settings.Usings);
        Assert.Equal(["System.Net.Http"], settings.RemovedUsings);
    }

    [Fact]
    public void Parse_IgnoresConditionalAndEvaluatedValues_AndLastValueWins()
    {
        var settings = ProjectFileSettings.Parse("""
            <Project Sdk="Microsoft.NET.Sdk/1.0">
              <PropertyGroup>
                <Nullable>disable</Nullable>
                <Nullable>enable</Nullable>
                <LangVersion>$(DefaultLangVersion)</LangVersion>
              </PropertyGroup>
              <PropertyGroup Condition="'$(Configuration)' == 'Release'">
                <Nullable>warnings</Nullable>
              </PropertyGroup>
              <PropertyGroup>
                <ImplicitUsings Condition="'$(X)' == ''">enable</ImplicitUsings>
              </PropertyGroup>
              <ItemGroup Condition="'$(X)' == ''">
                <Using Include="Conditional.Namespace" />
              </ItemGroup>
            </Project>
            """);

        Assert.Equal("Microsoft.NET.Sdk", settings.Sdk);
        Assert.Equal(NullableSetting.Enable, settings.Nullable);
        Assert.Null(settings.ImplicitUsings);
        Assert.Null(settings.LangVersion);
        Assert.Empty(settings.Usings);
        Assert.Empty(settings.NoWarn);
    }

    [Fact]
    public void Parse_AcceptsLegacyProjectNamespace_AndSdkElement()
    {
        var settings = ProjectFileSettings.Parse("""
            <?xml version="1.0" encoding="utf-8"?>
            <Project ToolsVersion="15.0" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
              <Sdk Name="Microsoft.NET.Sdk.Worker" />
              <PropertyGroup><LangVersion>7.3</LangVersion></PropertyGroup>
            </Project>
            """);

        Assert.Equal("Microsoft.NET.Sdk.Worker", settings.Sdk);
        Assert.Equal("7.3", settings.LangVersion);
    }

    [Theory]
    [InlineData("<Project><PropertyGroup>", "不是有效的 XML")]
    [InlineData("<PropertyGroup />", "根元素為 Project")]
    [InlineData("<Project><PropertyGroup><Nullable>yes</Nullable></PropertyGroup></Project>", "Nullable 只能是")]
    [InlineData("<Project><PropertyGroup><Nullable>1</Nullable></PropertyGroup></Project>", "Nullable 只能是")]
    [InlineData("<Project><PropertyGroup><ImplicitUsings>maybe</ImplicitUsings></PropertyGroup></Project>", "ImplicitUsings 只能是")]
    [InlineData("<Project><PropertyGroup><LangVersion>csharp12</LangVersion></PropertyGroup></Project>", "LangVersion 格式不正確")]
    [InlineData("<Project><ItemGroup><Using Include=\"System; class X {}\" /></ItemGroup></Project>", "不是有效的命名空間")]
    [InlineData("<Project><ItemGroup><Using Include=\"System.Text\" Alias=\"a b\" /></ItemGroup></Project>", "別名")]
    public void TryParse_RejectsInvalidProjectFiles(string xml, string expectedError)
    {
        Assert.False(ProjectFileSettings.TryParse(xml, out var settings, out var error));
        Assert.Null(settings);
        Assert.Contains(expectedError, error);
    }

    /// <summary>Visual Studio 儲存的 .csproj 與 .editorconfig 常以 BOM 開頭。</summary>
    [Fact]
    public void From_AcceptsByteOrderMark()
    {
        var settings = ProjectSettings.From(
            "\uFEFF<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><Nullable>enable</Nullable></PropertyGroup></Project>",
            "\uFEFF[*.cs]\ndotnet_diagnostic.CA2007.severity = none");

        Assert.Equal(NullableSetting.Enable, settings!.ProjectFile!.Nullable);
        Assert.Equal("[*.cs]\ndotnet_diagnostic.CA2007.severity = none", settings.EditorConfig);
    }

    [Fact]
    public void TryParse_RejectsDtd_SoExternalEntitiesAreNeverResolved()
    {
        const string xml = """
            <?xml version="1.0"?>
            <!DOCTYPE Project [ <!ENTITY secret SYSTEM "file:///etc/passwd"> ]>
            <Project><PropertyGroup><LangVersion>&secret;</LangVersion></PropertyGroup></Project>
            """;

        Assert.False(ProjectFileSettings.TryParse(xml, out _, out var error));
        Assert.Contains("不是有效的 XML", error);
    }

    [Fact]
    public void Describe_ListsAppliedSettings()
    {
        var settings = ProjectSettings.From(
            """<Project Sdk="Microsoft.NET.Sdk.Web"><PropertyGroup><Nullable>enable</Nullable><NoWarn>CS1591</NoWarn></PropertyGroup></Project>""",
            "root = true");

        Assert.Equal("已套用專案設定（.csproj：Microsoft.NET.Sdk.Web、Nullable enable、NoWarn 1 項；.editorconfig）。", settings!.Describe());
        Assert.Null(ProjectSettings.From(" ", null));
        Assert.Equal("已套用專案設定（.editorconfig）。", ProjectSettings.From(null, "[*.cs]")!.Describe());
    }
}
