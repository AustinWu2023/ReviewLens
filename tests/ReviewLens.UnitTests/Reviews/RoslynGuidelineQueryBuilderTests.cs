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
        Assert.DoesNotContain(Q.EnumValuePrefix, queries);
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

    [Theory]
    [InlineData("public enum Shapes { Circle, Square }", new[] { Q.EnumNames })]
    [InlineData("[Flags] public enum OptionsFlags { None = 0, Compress = 1 }", new[] { Q.FlagsEnumNames, Q.EnumFlagsSuffix })]
    [InlineData("public enum ShippingMethodEnum { Standard, Express }", new[] { Q.EnumNames, Q.EnumSuffix })]
    [InlineData("public enum Color { ClrRed, ClrGreen }", new[] { Q.EnumNames, Q.EnumValuePrefix })]
    [InlineData("public enum Color { Red, Green }", new[] { Q.EnumNames })]
    public void EnumSuffixAndPrefixQueries_RequireASignal_SoTheyDoNotCrowdOutNamingRules(string code, string[] expected) =>
        Assert.Equal(expected, Builder.BuildQueries(code).Where(q => q.Contains("enum", StringComparison.OrdinalIgnoreCase)));

    [Fact]
    public void IndirectBaseTypes_AndCollectionInterfaces_MapToSuffixQueries()
    {
        Assert.Contains(Q.SuffixQuery("Stream"), Builder.BuildQueries("public sealed class EncryptedData : MemoryStream { }"));
        Assert.Contains(Q.SuffixQuery("Exception"), Builder.BuildQueries("public sealed class BadInput : ArgumentException { }"));

        var collection = Builder.BuildQueries("public sealed class Orders : IEnumerable<string> { }");
        Assert.Equal([Q.InterfaceSuffixQuery("Collection"), Q.DerivedClassNames], collection.Take(2));

        var dictionary = Builder.BuildQueries("public sealed class Prices : IDictionary<string, decimal>, ICollection<KeyValuePair<string, decimal>> { }");
        Assert.Contains(Q.InterfaceSuffixQuery("Dictionary"), dictionary);
        Assert.DoesNotContain(Q.InterfaceSuffixQuery("Collection"), dictionary);
    }

    [Theory]
    [InlineData("""command.CommandText = "SELECT * FROM Users WHERE Name = '" + name + "'";""", true)]
    [InlineData("""command.CommandText = $"delete from Orders where Id = {id}";""", true)]
    [InlineData("""var sql = "UPDATE Users SET Name = '" + name + "' WHERE Id = " + id;""", true)]
    [InlineData("""db.Users.FromSqlRaw($"Users_ByName {name}");""", true)]
    [InlineData("""db.Users.FromSqlRaw("Users_ByName " + name);""", true)]
    [InlineData("""db.Users.FromSql($"SELECT * FROM Users WHERE Name = {name}");""", false)]
    [InlineData("""command.CommandText = "SELECT * FROM Users WHERE Name = @name";""", false)]
    [InlineData("""command.CommandText = "SELECT * FROM Users " + "WHERE Name = @name";""", false)]
    [InlineData("""var message = "Selected " + count + " items";""", false)]
    [InlineData("""var message = $"Update available: {version}";""", false)]
    [InlineData("""var message = "Select a file from " + folder;""", false)]
    [InlineData("""var sql = "SELECT " + columns + " FROM Users";""", true)]
    [InlineData("""command.CommandText = "EXEC dbo.FindUser '" + name + "'";""", true)]
    public void DynamicSql_MapsToParameterizedCommandsQuery_FirstInPriority(string statement, bool expected)
    {
        var queries = Builder.BuildQueries($$"""
            public sealed class Repository
            {
                public void Run()
                {
                    {{statement}}
                }
            }
            """);

        Assert.Equal(expected, queries.FirstOrDefault() == Q.ParameterizedCommands);
        Assert.Equal(expected, queries.Contains(Q.ParameterizedCommands));
    }

    [Theory]
    [InlineData("""
        public sealed class BlogReport(BloggingContext db)
        {
            public void Print()
            {
                foreach (var blog in db.Blogs.ToList())
                {
                    foreach (var post in blog.Posts) { Console.WriteLine(post.Title); }
                }
            }
        }
        public sealed class BloggingContext : DbContext { public DbSet<Blog> Blogs => Set<Blog>(); }
        """, true)]
    [InlineData("""
        public sealed class OrderTotals(ShopDbContext db)
        {
            public async Task<int> CountAsync(IEnumerable<int> customerIds)
            {
                var total = 0;
                foreach (var id in customerIds) { total += await db.Orders.Where(o => o.CustomerId == id).CountAsync(); }
                return total;
            }
        }
        """, true)]
    [InlineData("""
        public sealed class BlogReport(BloggingContext db)
        {
            public void Print()
            {
                foreach (var blog in db.Blogs.Include(b => b.Posts).ToList()) { Console.WriteLine(blog.Posts.Count); }
            }
        }
        """, false)]
    [InlineData("""
        public sealed class Printer
        {
            public void Print(List<Blog> blogs)
            {
                foreach (var blog in blogs) { foreach (var post in blog.Posts) { Console.WriteLine(post.Title); } }
            }
        }
        """, false)]
    [InlineData("""
        using Microsoft.EntityFrameworkCore;

        public sealed class BlogReport(BloggingContext db)
        {
            public void Print()
            {
                foreach (var blog in db.Blogs.ToList()) { foreach (var post in blog.Posts) { Console.WriteLine(post.Title); } }
            }
        }
        """, true)]
    public void PerItemDataLoading_WithEfCore_MapsToEagerAndLazyLoadingQueries(string code, bool expected)
    {
        var queries = Builder.BuildQueries(code);

        Assert.Equal(expected, queries.Contains(Q.EagerLoading));
        Assert.Equal(expected, queries.Contains(Q.LazyLoading));
    }

    [Theory]
    [InlineData("[ApiController] public sealed class AdminController : ControllerBase { [HttpDelete] public IActionResult Delete(int id) => NoContent(); }", true)]
    [InlineData("public sealed class AccountController : Controller { public IActionResult Index() => View(); }", true)]
    [InlineData("[Authorize] public sealed class AccountController : Controller { [AllowAnonymous] public IActionResult Login() => View(); }", true)]
    [InlineData("[Authorize(Roles = \"Admin\")] public sealed class AdminController : ControllerBase { public IActionResult Delete(int id) => NoContent(); }", false)]
    [InlineData("public sealed class AccountService { public bool Login(string user) => true; }", false)]
    [InlineData("[AllowAnonymous] public sealed class AccountsController : Controller { [Authorize] public IActionResult Delete() => View(); }", false)]
    public void ControllersWithoutAuthorizeOrWithAllowAnonymous_MapToAuthorizeQuery(string code, bool expected) =>
        Assert.Equal(expected, Builder.BuildQueries(code).Contains(Q.AuthorizeAttribute));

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

    [Fact]
    public void DescribeFocus_PointsLoadingGuidelinesAtTheOuterPerItemLoop()
    {
        const string code = """
            using Microsoft.EntityFrameworkCore;

            public sealed class BlogReport(BloggingContext db)
            {
                public void Print()
                {
                    foreach (var blog in db.Blogs.ToList())
                    {
                        foreach (var post in blog.Posts)
                        {
                            Console.WriteLine(post.Title);
                        }
                    }
                }
            }
            """;

        var focus = Q.DescribeFocus(code, "Beware of lazy loading");

        Assert.NotNull(focus);
        Assert.Contains("lines 7-13 (the loop over `db.Blogs.ToList()`)", focus);
        Assert.DoesNotContain("blog.Posts`)", focus);
        Assert.NotNull(Q.DescribeFocus(code, "Load related entities eagerly when possible"));
        Assert.Null(Q.DescribeFocus(code, "Names of Methods"));
        Assert.Null(Q.DescribeFocus("public class A { void M(int[] xs) { foreach (var x in xs) { } } }", "Beware of lazy loading"));
    }
}
