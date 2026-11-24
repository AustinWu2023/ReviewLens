using ReviewLens.Infrastructure.Reviews.Analysis;
using Q = ReviewLens.Infrastructure.Reviews.Analysis.RoslynGuidelineQueryBuilder;

namespace ReviewLens.UnitTests.Reviews;

/// <summary>依程式碼結構產生規範查詢。</summary>
public sealed class RoslynGuidelineQueryBuilderTests
{
    private static readonly RoslynGuidelineQueryBuilder Builder = new();

    [Fact]
    public void Structures_MapToGuidelineQueries_InPriorityOrder()
    {
        var queries = Builder.BuildQueries("""
            public sealed class Account<T>
            {
                public event EventHandler? Saved;
                public bool IsActive { get; set; }
                public List<string> Orders { get; } = [];

                public int GetInt(string text)
                {
                    try { return int.Parse(text); }
                    catch (FormatException) { throw new InvalidOperationException("bad"); }
                }
            }
            """);

        Assert.Equal(
            [
                Q.SpecificExceptions, Q.CatchOnlyHandled, Q.LanguageSpecificNames, Q.BooleanProperties, Q.CollectionProperties,
                Q.EventBeforeAfter, Q.EventNames, Q.GenericTypeParameters, Q.ClassPrefix, Q.TypeNames, Q.MethodNames, Q.PropertyNames,
                Q.ParameterNames, Q.Abbreviations, Q.Readability,
            ],
            queries);
    }

    [Fact]
    public void AsyncInterfaceEnumAndLocals_AreRecognized()
    {
        var queries = Builder.BuildQueries("""
            public interface IStore { }
            [Flags] public enum Access { None = 0, Read = 1 }
            public static class Loader
            {
                public static async Task Load() { var x = 1; await Task.Delay(x); }
            }
            """);

        Assert.Contains(Q.AsyncSuffix, queries);
        Assert.Contains(Q.AsyncGuidelines, queries);
        Assert.Contains(Q.InterfaceNames, queries);
        Assert.Contains(Q.FlagsEnumNames, queries);
        Assert.Contains(Q.EnumValuePrefix, queries);
        Assert.DoesNotContain(Q.EnumNames, queries);
        Assert.Contains(Q.VariableNames, queries);
        Assert.DoesNotContain(Q.ParameterNames, queries);
    }

    [Fact]
    public void DerivedTypes_BlockingCalls_NewVersions_PropertyGetMethods_AndHungarianNames_AreRecognized()
    {
        var queries = Builder.BuildQueries("""
            public sealed class Audit : System.Attribute { }
            public sealed class Failed : Exception { }
            public sealed class Client
            {
                public int Count => 0;
                public int GetCount() => 0;
                public int ParseEx(string strText) => Task.FromResult(strText.Length).Result;
            }
            """);

        Assert.Equal(
            [Q.BlockingTasks, Q.SuffixQuery("Attribute"), Q.SuffixQuery("Exception"), Q.DerivedClassNames, Q.NewVersionNames, Q.HungarianNotation, Q.PropertiesMatchingGetMethods],
            queries.Take(7));
    }

    [Fact]
    public void StatementsWithoutDeclarations_ProduceNoQueries() =>
        Assert.Empty(Builder.BuildQueries("Console.WriteLine(1 + 2);"));

    [Theory]
    [InlineData("GetIntValue", true)]
    [InlineData("ToLong", true)]
    [InlineData("GetInterval", false)]
    [InlineData("ToString", false)]
    public void LanguageSpecificWords_MatchWholeWords(string name, bool expected) =>
        Assert.Equal(expected, Builder.BuildQueries($"class A {{ public int {name}() => 0; }}").Contains(Q.LanguageSpecificNames));
}
