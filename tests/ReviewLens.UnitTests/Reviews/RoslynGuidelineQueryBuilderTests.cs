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
    [InlineData("using System.Collections.ObjectModel; public sealed class Vouchers : Collection<string> { }", "Collection")]
    [InlineData("using System.Collections.ObjectModel; public sealed class Rows : ObservableCollection<int> { }", "Collection")]
    [InlineData("public sealed class Lines : List<string> { }", "Collection")]
    [InlineData("public sealed class Items : IReadOnlyList<string> { }", "Collection")]
    [InlineData("public sealed class Prices : Dictionary<string, decimal> { }", "Dictionary")]
    [InlineData("using System.Collections.Concurrent; public sealed class Sessions : ConcurrentDictionary<string, int> { }", "Dictionary")]
    [InlineData("using System.Collections; public sealed class Settings : DictionaryBase { }", "Dictionary")]
    public void CommonCollectionBaseClasses_MapToInterfaceSuffixQueries(string code, string suffix)
    {
        var queries = Builder.BuildQueries(code);

        Assert.Contains(Q.InterfaceSuffixQuery(suffix), queries);
        Assert.DoesNotContain(Q.InterfaceSuffixQuery(suffix == "Collection" ? "Dictionary" : "Collection"), queries);
    }

    [Theory]
    [InlineData("public sealed class JobQueue : Queue<string> { }")]
    [InlineData("public sealed class UndoStack : Stack<string> { }")]
    [InlineData("public sealed class Tags : HashSet<string> { }")]
    public void QueueStackAndSetBaseClasses_DoNotRequestCollectionSuffix(string code) =>
        Assert.DoesNotContain(Q.InterfaceSuffixQuery("Collection"), Builder.BuildQueries(code));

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
    [InlineData("""
        using Microsoft.EntityFrameworkCore;

        public sealed class InvoiceExport(BillingContext db)
        {
            public void Print()
            {
                foreach (var invoice in db.Invoices.ToList()) { Console.WriteLine(invoice.Customer.Name); }
            }
        }
        """, true)]
    [InlineData("""
        using Microsoft.EntityFrameworkCore;

        public sealed class InvoiceExport(BillingContext db)
        {
            public void Print()
            {
                foreach (var invoice in db.Invoices.Include(i => i.Customer).ToList()) { Console.WriteLine(invoice.Customer.Name); }
            }
        }
        """, false)]
    [InlineData("""
        using Microsoft.EntityFrameworkCore;

        public sealed class InvoiceExport(BillingContext db)
        {
            public void Print()
            {
                foreach (var invoice in db.Invoices.Include("Customer.Address").ToList()) { Console.WriteLine(invoice.Customer.Address.City); }
            }
        }
        """, false)]
    [InlineData("""
        using Microsoft.EntityFrameworkCore;

        public sealed class InvoiceExport(BillingContext db)
        {
            public void Print()
            {
                foreach (var invoice in db.Invoices.ToList()) { Console.WriteLine(invoice.Number.ToString()); }
            }
        }
        """, false)]
    [InlineData("""
        using Microsoft.EntityFrameworkCore;

        public sealed class InvoiceExport(BillingContext db)
        {
            public void Print()
            {
                foreach (var invoice in db.Invoices.ToList()) { Console.WriteLine(invoice.Number.Length); }
            }
        }
        """, false)]
    [InlineData("""
        public sealed class Printer
        {
            public void Print(List<Invoice> invoices)
            {
                foreach (var invoice in invoices) { Console.WriteLine(invoice.Customer.Name); }
            }
        }
        """, false)]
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

    [Theory]
    [InlineData("class R { void M(int[] xs) { var found = new List<int>(); Parallel.ForEach(xs, x => { if (x > 0) found.Add(x); }); } }", true, true)]
    [InlineData("class R { void M() { long total = 0; Parallel.For(0, 100, i => { total += i; }); } }", true, false)]
    [InlineData("class R { int _hits; void M(int[] xs) => xs.AsParallel().ForAll(x => _hits++); }", true, false)]
    [InlineData("using System.Collections.Concurrent; class R { void M(int[] xs) { var found = new ConcurrentBag<int>(); Parallel.ForEach(xs, x => found.Add(x)); } }", false, false)]
    [InlineData("class R { void M() { long total = 0; Parallel.For(0, 100, i => Interlocked.Add(ref total, i)); } }", false, false)]
    [InlineData("class R { readonly object _sync = new(); void M() { long total = 0; Parallel.For(0, 100, i => { lock (_sync) { total += i; } }); } }", false, false)]
    [InlineData("class R { void M(int[] xs) { var results = new int[xs.Length]; Parallel.For(0, xs.Length, i => { var square = xs[i] * xs[i]; results[i] = square; }); } }", false, false)]
    [InlineData("class R { void M(string[] words) { var counts = new Dictionary<string, int>(); Parallel.ForEach(words, word => { counts[word] = word.Length; }); } }", true, false)]
    [InlineData("class R { void M(List<int> xs) { var found = new List<int>(); foreach (var x in xs) { found.Add(x); } } }", false, false)]
    public void ParallelLoopsWritingSharedState_MapToParallelPitfallQueries(string code, bool shared, bool collection)
    {
        var queries = Builder.BuildQueries(code);

        Assert.Equal(shared, queries.Contains(Q.SharedMemoryInParallel));
        Assert.Equal(shared, queries.Contains(Q.NonThreadSafeCallsInParallel));
        Assert.Equal(collection, queries.Contains(Q.ConcurrentCollections));
    }

    [Theory]
    [InlineData("Task.WaitAll(tasks);", true)]
    [InlineData("Task.WaitAny(tasks);", true)]
    [InlineData("tasks[0].Wait();", true)]
    [InlineData("var value = ((Task<int>)tasks[0]).Result;", true)]
    [InlineData("await Task.WhenAll(tasks);", false)]
    public void SynchronousWaits_MapToBlockingTasksQuery(string statement, bool expected)
    {
        var queries = Builder.BuildQueries($$"""
            public sealed class Refresher
            {
                public async Task RefreshAsync(Task[] tasks)
                {
                    {{statement}}
                }
            }
            """);

        Assert.Equal(expected, queries.Contains(Q.BlockingTasks));
    }

    [Theory]
    [InlineData("class Order { private static int s_count; public Order() { s_count++; } }", true, false, false)]
    [InlineData("class Cache { private static readonly List<string> s_items = []; public static void Remember(string item) => s_items.Add(item); }", false, true, false)]
    [InlineData("class Stats { private static int s_total; public static void Record(int value) { s_total += value; } }", true, true, false)]
    [InlineData("class Order { private static readonly object s_sync = new(); private static int s_count; public Order() { lock (s_sync) { s_count++; } } }", false, false, false)]
    [InlineData("class Order { private static int s_count; public Order() { Interlocked.Increment(ref s_count); } }", false, false, false)]
    [InlineData("static class Rates { private static readonly Dictionary<string, decimal> s_rates = new(); public static void Update(string c, decimal r) { s_rates[c] = r; } }", false, true, false)]
    [InlineData("class Order { private static int s_count; static Order() { s_count = 1; } }", false, false, false)]
    [InlineData("class Order { [ThreadStatic] private static int t_count; public void Track() { t_count++; } }", false, false, false)]
    [InlineData("class Order { private int _count; public void Track() { _count++; } }", false, false, false)]
    [InlineData("class SearchHistory { private static readonly List<string> s_recent = []; public void Remember(string q) { s_recent.Add(q); } }", false, false, true)]
    [InlineData("class Settings { private static string? s_current; public void Apply(string value) { s_current = value; } }", false, false, true)]
    [InlineData("class SearchHistory { private static readonly Lock s_sync = new(); private static readonly List<string> s_recent = []; public void Remember(string q) { lock (s_sync) { s_recent.Add(q); } } }", false, false, false)]
    [InlineData("class SearchHistory { private static readonly ConcurrentQueue<string> s_recent = new(); public void Remember(string q) { s_recent.Enqueue(q); } }", false, false, false)]
    public void StaticFieldsChangedOutsideALock_MapToThreadingQueries(string code, bool increment, bool staticMethod, bool staticData)
    {
        var queries = Builder.BuildQueries(code);

        Assert.Equal(increment, queries.Contains(Q.RaceConditionIncrement));
        Assert.Equal(staticMethod, queries.Contains(Q.StaticMethodsAlterStaticState));
        Assert.Equal(staticData, queries.Contains(Q.StaticDataThreadSafe));
    }

    [Theory]
    [InlineData("""
        public sealed class ProductService(StoreContext db, IDistributedCache cache)
        {
            public async Task RenameAsync(int id, string name)
            {
                var product = await db.Products.FindAsync(id);
                product!.Name = name;
                await db.SaveChangesAsync();
            }
        }
        """, true)]
    [InlineData("""
        public sealed class ProductService(StoreContext db, HybridCache cache)
        {
            public async Task RenameAsync(int id, string name)
            {
                await db.Products.Where(p => p.Id == id).ExecuteUpdateAsync(s => s.SetProperty(p => p.Name, name));
                await cache.RemoveAsync($"product:{id}");
            }
        }
        """, false)]
    [InlineData("""
        public sealed class ProductService(StoreContext db, IDistributedCache cache)
        {
            public async Task RenameAsync(int id, string name)
            {
                db.Products.Remove(new Product { Id = id });
                await db.SaveChangesAsync();
                await InvalidateAsync(id);
            }

            private Task InvalidateAsync(int id) => cache.RemoveAsync($"product:{id}");
        }
        """, false)]
    [InlineData("""
        public sealed class ProductService(DbConnection connection, IConnectionMultiplexer redis)
        {
            public async Task RenameAsync(int id, string name)
            {
                await connection.ExecuteAsync("UPDATE Products SET Name = @name WHERE Id = @id", new { id, name });
                var cache = redis.GetDatabase();
                await cache.KeyDeleteAsync($"product:{id}");
            }
        }
        """, false)]
    [InlineData("""
        public sealed class ProductService(StoreContext db)
        {
            public Task RenameAsync() => db.SaveChangesAsync();
        }
        """, false)]
    [InlineData("""
        public sealed class ProductService(StoreContext db, IMemoryCache cache)
        {
            public Task<Product?> FindAsync(int id) => cache.GetOrCreateAsync(id, _ => db.Products.FindAsync(id).AsTask());
        }
        """, false)]
    public void DataWritesWithoutCacheInvalidation_MapToRemoveCacheEntriesQuery(string code, bool expected) =>
        Assert.Equal(expected, Builder.BuildQueries(code).Contains(Q.RemoveStaleCacheEntries));

    [Fact]
    public void DescribeFocus_PointsCacheGuidelinesAtTheDataWrite()
    {
        const string code = """
            public sealed class ProductService(StoreContext db, IDistributedCache cache)
            {
                public async Task RenameAsync(int id, string name)
                {
                    var product = await db.Products.FindAsync(id);
                    product!.Name = name;
                    await db.SaveChangesAsync();
                }
            }
            """;

        var focus = Q.DescribeFocus(code, "Remove cache entries by key");

        Assert.NotNull(focus);
        Assert.Contains("line 7 (`db.SaveChangesAsync()`)", focus);
        Assert.Null(Q.DescribeFocus(code, "Names of Methods"));
    }

    [Fact]
    public void DescribeFocus_PointsThreadingGuidelinesAtTheSharedWrites()
    {
        const string code = """
            public sealed class Report
            {
                private static int s_runs;

                public List<int> Positives(int[] values)
                {
                    s_runs++;
                    var found = new List<int>();
                    Parallel.ForEach(values, value =>
                    {
                        if (value > 0)
                        {
                            found.Add(value);
                        }
                    });
                    return found;
                }
            }
            """;

        var parallel = Q.DescribeFocus(code, "Avoid Writing to Shared Memory Locations");
        var race = Q.DescribeFocus(code, "Race conditions");

        Assert.NotNull(parallel);
        Assert.Contains("line 13 (`found.Add(value)`)", parallel);
        Assert.DoesNotContain("s_runs", parallel);
        Assert.NotNull(race);
        Assert.Contains("line 7 (`s_runs++`)", race);
        Assert.Null(Q.DescribeFocus(code, "Names of Methods"));
        Assert.Null(Q.DescribeFocus("class A { void M(int[] xs) { foreach (var x in xs) { } } }", "Race conditions"));
    }

    [Fact]
    public void DescribeFocus_PointsStaticStateGuidelinesAtInstanceMethodWrites()
    {
        const string code = """
            public sealed class SearchHistory
            {
                private static readonly List<string> s_recent = [];

                public void Remember(string query)
                {
                    s_recent.Add(query);
                }
            }
            """;

        var focus = Q.DescribeFocus(code, "Recommendations for class libraries");

        Assert.NotNull(focus);
        Assert.Contains("line 7 (`s_recent.Add(query)`)", focus);
    }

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

    [Theory]
    // 同一個查詢 Include 兩個集合、沒有 AsSplitQuery：回報。
    [InlineData("db.Orders.Where(o => o.CustomerId == id).Include(o => o.Lines).Include(o => o.Payments).ToListAsync()", true)]
    [InlineData("db.Orders.Include(\"Lines\").Include(\"Payments\").ToList()", true)]
    // 已使用 AsSplitQuery、只 Include 一個集合、或 ThenInclude 同一條關聯：不回報。
    [InlineData("db.Orders.Include(o => o.Lines).Include(o => o.Payments).AsSplitQuery().ToListAsync()", false)]
    [InlineData("db.Orders.Include(o => o.Lines).ToListAsync()", false)]
    [InlineData("db.Orders.Include(o => o.Lines).ThenInclude(l => l.Products).ToListAsync()", false)]
    // 參考導覽屬性（單數）不算集合。
    [InlineData("db.Orders.Include(o => o.Customer).Include(o => o.Lines).ToListAsync()", false)]
    public void IncludingSeveralCollections_MapsToCartesianExplosionQuery(string query, bool expected)
    {
        var code = $$"""
            using Microsoft.EntityFrameworkCore;

            public sealed class OrderHistory(ShopContext db)
            {
                public Task<List<Order>> LoadAsync(int id) => {{query}};
            }
            """;

        Assert.Equal(expected, Builder.BuildQueries(code).Contains(Q.CartesianExplosion));
        Assert.Equal(expected, Q.DescribeFocus(code, "Avoid cartesian explosion when loading related entities") is not null);
    }

    [Theory]
    // ToList 之後再於記憶體中加總、投影：回報。
    [InlineData("List<Order> orders = await db.Orders.Where(o => o.Year == year).ToListAsync().ConfigureAwait(false);\n        return orders.Sum(o => o.Total);", true)]
    [InlineData("var customers = await db.Customers.ToListAsync();\n        return customers.Select(c => c.Email).Count();", true)]
    // 在資料庫中加總、只用 foreach 逐筆處理、或沒有 ToList：不回報。
    [InlineData("return await db.Orders.Where(o => o.Year == year).SumAsync(o => o.Total);", false)]
    [InlineData("var orders = await db.Orders.ToListAsync();\n        foreach (var order in orders) { Console.WriteLine(order.Id); }\n        return 0;", false)]
    [InlineData("var totals = new List<decimal> { 1m, 2m };\n        return totals.Sum();", false)]
    public void ProcessingQueryResultsInMemory_MapsToProjectionQuery(string body, bool expected)
    {
        var code = $$"""
            using Microsoft.EntityFrameworkCore;

            public sealed class SalesReport(ShopContext db)
            {
                public async Task<decimal> GetTotalAsync(int year)
                {
                    {{body}}
                }
            }
            """;

        var queries = Builder.BuildQueries(code);

        Assert.Equal(expected, queries.Contains(Q.ProjectOnlyNeeded));
        Assert.Equal(expected, Q.DescribeFocus(code, "Project only properties you need") is not null);
    }

    [Fact]
    public void NewEfQueries_OnlyApplyToTheMatchingEvaluationCases()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "ReviewEval", "cases.json");
        using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
        var matched = document.RootElement.GetProperty("guidelineCases").EnumerateArray()
            .Select(c => (Id: c.GetProperty("id").GetString()!, Queries: Builder.BuildQueries(string.Join('\n', c.GetProperty("code").EnumerateArray().Select(l => l.GetString())))))
            .ToList();

        Assert.Equal(["ef-include-two-collections"], matched.Where(c => c.Queries.Contains(Q.CartesianExplosion)).Select(c => c.Id).Order());
        Assert.Equal(["ef-load-entities-for-one-column", "ef-read-only-report-tracking"], matched.Where(c => c.Queries.Contains(Q.ProjectOnlyNeeded)).Select(c => c.Id).Order());
    }

    [Theory]
    // Where 的比較一側是對欄位的方法呼叫或算術運算：回報。
    [InlineData("s => s.StartedAt.AddDays(30) < now", true)]
    [InlineData("p => p.Price / 2 > 10m", true)]
    [InlineData("c => c.Email.ToLower() == \"a@b.c\"", true)]
    // 運算在另一側的值上、直接比較欄位、或集合導覽屬性的子查詢：不回報。
    [InlineData("s => s.StartedAt < now.AddDays(-30)", false)]
    [InlineData("s => s.Id > 10", false)]
    [InlineData("s => s.Lines.Count() > 0", false)]
    public void FilteringOnColumnExpressions_MapsToIndexQuery(string predicate, bool expected)
    {
        var code = $$"""
            using Microsoft.EntityFrameworkCore;

            public sealed class Queries(ShopContext db)
            {
                public Task<List<Item>> FindAsync(DateTime now) => db.Items.Where({{predicate}}).ToListAsync();
            }
            """;

        Assert.Equal(expected, Builder.BuildQueries(code).Contains(Q.ColumnExpressionFilters));
    }

    [Theory]
    [InlineData("db.Posts.OrderBy(p => p.Id).Skip(page * size).Take(size).ToListAsync()", true)]
    [InlineData("db.Posts.Where(p => p.Id > lastId).OrderBy(p => p.Id).Take(size).ToListAsync()", false)]
    public void SkipThenTake_MapsToKeysetPaginationQuery(string query, bool expected)
    {
        var code = $$"""
            using Microsoft.EntityFrameworkCore;

            public sealed class Feed(FeedContext db)
            {
                public Task<List<Post>> PageAsync(int page, int size, int lastId) => {{query}};
            }
            """;

        Assert.Equal(expected, Builder.BuildQueries(code).Contains(Q.KeysetPagination));
    }

    [Theory]
    // 處置建構函式注入的參數，或由參數指派的欄位：回報。
    [InlineData("public sealed class Printer(Renderer renderer) { public void Print() { renderer.Render(); renderer.Dispose(); } }", true)]
    [InlineData("public sealed class Printer { private readonly Renderer _renderer; public Printer(Renderer renderer) { _renderer = renderer; } public async Task PrintAsync() { await _renderer.DisposeAsync(); } }", true)]
    // 在自己的 Dispose 中處置（取得所有權的包裝類別）、或處置自己建立的物件：不回報。
    [InlineData("public sealed class Printer(Renderer renderer) : IDisposable { public void Dispose() => renderer.Dispose(); }", false)]
    [InlineData("public sealed class Printer { public void Print() { var renderer = new Renderer(); renderer.Dispose(); } }", false)]
    public void DisposingInjectedServices_MapsToServiceDisposalQuery(string code, bool expected)
    {
        Assert.Equal(expected, Builder.BuildQueries(code).Contains(Q.ServiceDisposal));
    }

    [Theory]
    [InlineData("RequestDelegate next, AuditLog auditLog", "HttpContext context", true)]
    // 建構函式只有 RequestDelegate 與通常是 singleton 的框架服務、或服務由 InvokeAsync 注入：不回報。
    [InlineData("RequestDelegate next, ILogger<AuditMiddleware> logger, IOptions<AuditOptions> options", "HttpContext context", false)]
    [InlineData("RequestDelegate next", "HttpContext context, AuditLog auditLog", false)]
    public void ServicesInMiddlewareConstructor_MapToPerRequestDependencyQuery(string constructorParameters, string invokeParameters, bool expected)
    {
        var code = $$"""
            public sealed class AuditMiddleware({{constructorParameters}})
            {
                public Task InvokeAsync({{invokeParameters}}) => Task.CompletedTask;
            }
            """;

        Assert.Equal(expected, Builder.BuildQueries(code).Contains(Q.MiddlewareScopedServices));
    }

    [Theory]
    [InlineData("Parallel.ForEach(paths, path => Console.WriteLine(path));", true)]
    [InlineData("Parallel.For(0, paths.Count, i => { System.Diagnostics.Debug.WriteLine(paths[i]); });", true)]
    // 迴圈結束後才輸出：不回報。
    [InlineData("Parallel.ForEach(paths, path => File.ReadAllBytes(path));\n        foreach (var path in paths) { Console.WriteLine(path); }", false)]
    public void ConsoleOutputInParallelLoops_MapsToThreadSafeCallsQuery(string body, bool expected)
    {
        var code = $$"""
            public sealed class Report
            {
                public void Print(IReadOnlyList<string> paths)
                {
                    {{body}}
                }
            }
            """;

        Assert.Equal(expected, Builder.BuildQueries(code).Contains(Q.SynchronizedCallsInParallel));
    }

    [Theory]
    // 迴圈中逐一 await 以迴圈變數呼叫的方法並使用結果：回報。
    [InlineData("foreach (int id in ids) { users.Add(await client.GetUserAsync(id).ConfigureAwait(false)); }", true)]
    [InlineData("for (int i = 0; i < ids.Count; i++) { var user = await client.GetUserAsync(ids[i]); users.Add(user); }", true)]
    // 只 await、不使用結果（依序寫入），或 await 的呼叫與迴圈變數無關：不回報。
    [InlineData("foreach (int id in ids) { await writer.WriteLineAsync(id.ToString()); }", false)]
    [InlineData("foreach (int id in ids) { users.Add(await client.GetDefaultAsync()); }", false)]
    public void AwaitingEachItemInLoops_MapsToWhenAllQuery(string body, bool expected)
    {
        var code = $$"""
            public sealed class Loader(UserClient client, TextWriter writer)
            {
                public async Task<List<User>> LoadAsync(IReadOnlyList<int> ids)
                {
                    List<User> users = [];
                    {{body}}
                    return users;
                }
            }
            """;

        Assert.Equal(expected, Builder.BuildQueries(code).Contains(Q.WaitForMultipleTasks));
    }

    [Fact]
    public void QueriesPerItemInEfCoreLoops_DoNotMapToWhenAllQuery()
    {
        var queries = Builder.BuildQueries("""
            using Microsoft.EntityFrameworkCore;

            public sealed class Totals(ShopContext db)
            {
                public async Task<List<int>> CountAsync(IReadOnlyList<int> customerIds)
                {
                    List<int> counts = [];
                    foreach (int id in customerIds)
                    {
                        counts.Add(await db.Orders.CountAsync(o => o.CustomerId == id));
                    }

                    return counts;
                }
            }
            """);

        Assert.Contains(Q.EagerLoading, queries);
        Assert.DoesNotContain(Q.WaitForMultipleTasks, queries);
    }

    [Theory]
    [InlineData("public sealed class Task { }", true)]
    [InlineData("public enum Path { Root }", true)]
    [InlineData("public sealed class TodoItem { }", false)]
    // 領域模型中常見的 Range、Timer 不列入。
    [InlineData("public readonly record struct Range(int Start, int End);", false)]
    public void TypeNamesOfCoreTypes_MapToTypeNameConflictQuery(string code, bool expected)
    {
        Assert.Equal(expected, Builder.BuildQueries(code).Contains(Q.CoreTypeNameConflicts));
    }

    [Fact]
    public void BatchFiveQueries_OnlyApplyToTheMatchingEvaluationCases()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "ReviewEval", "cases.json");
        using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
        var matched = document.RootElement.GetProperty("guidelineCases").EnumerateArray()
            .Concat(document.RootElement.GetProperty("suggestionCases").EnumerateArray())
            .Select(c => (Id: c.GetProperty("id").GetString()!, Queries: Builder.BuildQueries(string.Join('\n', c.GetProperty("code").EnumerateArray().Select(l => l.GetString())))))
            .ToList();
        string[] Matching(string query) => [.. matched.Where(c => c.Queries.Contains(query)).Select(c => c.Id).Order()];

        Assert.Equal(["ef-filter-on-column-expression"], Matching(Q.ColumnExpressionFilters));
        Assert.Equal(["ef-offset-pagination-next-page"], Matching(Q.KeysetPagination));
        Assert.Equal(["injected-service-disposed-by-consumer"], Matching(Q.ServiceDisposal));
        Assert.Equal(["middleware-scoped-service-in-constructor"], Matching(Q.MiddlewareScopedServices));
        Assert.Equal(["console-write-in-parallel-loop"], Matching(Q.SynchronizedCallsInParallel));
        Assert.Equal(["independent-awaits-in-loop"], Matching(Q.WaitForMultipleTasks));
        Assert.Equal(["type-name-conflicts-with-core"], Matching(Q.CoreTypeNameConflicts));
    }

    [Fact]
    public void BatchFiveFocus_PointsAtTheFlaggedStatementsOfTheMatchingCasesOnly()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "ReviewEval", "cases.json");
        using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
        var cases = document.RootElement.GetProperty("guidelineCases").EnumerateArray()
            .Concat(document.RootElement.GetProperty("suggestionCases").EnumerateArray())
            .Select(c => (Id: c.GetProperty("id").GetString()!, Code: string.Join('\n', c.GetProperty("code").EnumerateArray().Select(l => l.GetString()))))
            .ToList();
        Dictionary<string, string> Focus(string heading) => cases
            .Select(c => (c.Id, Focus: Q.DescribeFocus(c.Code, heading)))
            .Where(c => c.Focus is not null)
            .ToDictionary(c => c.Id, c => c.Focus!);

        var indexes = Focus("Use indexes properly");
        var tasks = Focus("Wait for multiple tasks to complete");

        Assert.Equal(["ef-filter-on-column-expression"], indexes.Keys);
        Assert.Contains("line 7 (`s.StartedAt.AddDays(30) < now`)", indexes["ef-filter-on-column-expression"], StringComparison.Ordinal);
        Assert.Equal(["independent-awaits-in-loop"], tasks.Keys);
        Assert.Contains("line 8 (`await client.GetUserAsync(userId).ConfigureAwait(false)` in the loop over `userIds`, lines 6-9)", tasks["independent-awaits-in-loop"], StringComparison.Ordinal);
    }

    [Theory]
    // 運算放在比較的另一側、或沒有使用 EF Core：沒有重點說明。
    [InlineData("using Microsoft.EntityFrameworkCore;\nclass Q(Db db) { object M(DateTime now) => db.Subs.Where(s => s.StartedAt < now.AddDays(-30)).ToListAsync(); }")]
    [InlineData("class Q { object M(List<Sub> subs, DateTime now) => subs.Where(s => s.StartedAt.AddDays(30) < now).ToList(); }")]
    public void IndexFocus_IgnoresFiltersThatKeepTheColumnBare(string code) =>
        Assert.Null(Q.DescribeFocus(code, "Use indexes properly"));

    [Theory]
    // 只 await、不使用結果（依序寫入），或 await 的呼叫與迴圈變數無關：沒有重點說明。
    [InlineData("class L { async Task M(int[] ids, Store s) { foreach (var id in ids) { await s.SaveAsync(id); } } }")]
    [InlineData("class L { async Task<int> M(int[] ids, Store s) { var n = 0; foreach (var id in ids) { n += await s.CountAsync(); } return n; } }")]
    public void MultipleTasksFocus_IgnoresSequentialWritesAndUnrelatedAwaits(string code) =>
        Assert.Null(Q.DescribeFocus(code, "Wait for multiple tasks to complete"));
}
