using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ReviewLens.Application.Reviews;

namespace ReviewLens.Infrastructure.Reviews.Analysis;

/// <summary>
/// 以 Roslyn 語法樹找出程式碼中的結構，轉成規範用語的檢索查詢（計畫書 16.4 的查詢改寫）。
/// 查詢文字取自官方文件的規範句（設計指南與 C# 程式碼慣例），對應的是「結構」而不是特定案例；
/// 只用語法、不建立 Compilation，耗時可以忽略。
/// 已由 Roslyn 規則確定性檢查的項目（大小寫、var、字串串接等）不產生查詢，名額留給需要語意判斷的規範。
/// </summary>
public sealed partial class RoslynGuidelineQueryBuilder : IGuidelineQueryBuilder
{
    // 每個查詢對應一條規範（知識庫以規範條目切塊）。依優先順序排列：越具體的訊號越前面，一般性的命名規範放在最後。
    public const string ParameterizedCommands = "Use parameterized commands to guard against SQL injection attacks";
    public const string EagerLoading = "Load related entities eagerly when possible so that EF can fetch all the required data in one roundtrip";
    public const string LazyLoading = "Beware of lazy loading: it is prone to producing unneeded extra roundtrips (the N+1 problem)";
    public const string CartesianExplosion = "Avoid cartesian explosion when loading related entities: loading several one-to-many relationships in one query duplicates data; use split queries";
    public const string ProjectOnlyNeeded = "Project only properties you need: querying entity instances can frequently pull back more data than necessary from your database";
    public const string SharedMemoryInParallel = "Avoid writing to shared memory locations: static variables or class fields accessed by multiple threads in a parallel loop cause race conditions";
    public const string NonThreadSafeCallsInParallel = "Avoid calls to non-thread-safe methods: writing to non-thread-safe instance methods from a parallel loop can lead to data corruption";
    public const string ConcurrentCollections = "System.Collections.Generic collections such as List and Dictionary are not thread safe; use the concurrent collection classes in System.Collections.Concurrent";
    public const string RaceConditionIncrement = "Race condition: incrementing a static field with ++ from multiple threads; avoid it by using Interlocked.Increment";
    public const string StaticMethodsAlterStaticState = "Avoid providing static methods that alter static state; static state is shared across requests";
    public const string StaticDataThreadSafe = "Make static data thread safe by default; static fields are shared by every thread that uses the class";
    public const string RemoveStaleCacheEntries = "When the underlying data for a cache entry changes before it expires, remove the entry explicitly by calling RemoveAsync with the key to the entry";
    public const string AuthorizeAttribute = "Apply the [Authorize] attribute to a controller or action to limit access to authenticated users; [AllowAnonymous] bypasses authorization";
    public const string SpecificExceptions = "Use specific exception types to provide meaningful error messages";
    public const string CatchOnlyHandled = "Only catch exceptions that can be properly handled; avoid catching general exceptions";
    public const string BlockingTasks = "Write code that awaits tasks in a nonblocking manner: use await instead of Task.Wait or Task.Result";
    public const string AsyncSuffix = "Add the Async suffix to asynchronous method names";
    public const string NewVersionNames = "DO NOT use the Ex suffix to distinguish a new version of an existing API; use a numeric suffix or a new meaningful name";
    public const string LanguageSpecificNames = "DO use semantically interesting names rather than language-specific keywords for type names, for example GetLength rather than GetInt";
    public const string HungarianNotation = "DO NOT use Hungarian notation";
    public const string BooleanProperties = "DO name Boolean properties with an affirmative phrase (CanSeek instead of CantSeek)";
    public const string CollectionProperties = "DO name collection properties with a plural phrase describing the items in the collection instead of using a singular phrase followed by List or Collection";
    public const string PropertiesMatchingGetMethods = "DO NOT have properties that match the name of Get methods";
    public const string EventBeforeAfter = "DO NOT use Before or After prefixes or postfixes to indicate pre- and post-events; use present and past tenses";
    public const string EventNames = "DO name events with a verb or a verb phrase";
    public const string FlagsEnumNames = "DO use a plural type name for an enumeration with bit fields as values, also called flags enum";
    public const string EnumValuePrefix = "DO NOT use a prefix on enumeration value names";
    public const string EnumSuffix = "DO NOT use an Enum suffix in enum type names";
    public const string EnumNames = "DO use a singular type name for an enumeration unless its values are bit fields";
    public const string EnumFlagsSuffix = "DO NOT use \"Flag\" or \"Flags\" suffixes in enum type names";
    public const string GenericTypeParameters = "DO name generic type parameters with descriptive names and prefix them with T";
    public const string DerivedClassNames = "CONSIDER ending the name of derived classes with the name of the base class";
    public const string ClassPrefix = "DO NOT give class names a prefix (e.g., \"C\")";
    public const string TypeNames = "DO name classes and structs with nouns or noun phrases";
    public const string InterfaceNames = "DO name interfaces with adjective phrases, or occasionally with nouns or noun phrases";
    public const string MethodNames = "DO give methods names that are verbs or verb phrases";
    public const string PropertyNames = "DO name properties using a noun, noun phrase, or adjective";
    public const string ParameterNames = "DO use descriptive parameter names; consider names based on a parameter's meaning rather than the parameter's type";
    public const string VariableNames = "Don't use variable names to specify the type of the variable";
    public const string Abbreviations = "DO NOT use abbreviations or contractions as part of identifier names";
    public const string Readability = "DO choose easily readable identifier names";
    public const string AsyncGuidelines = "Use asynchronous programming with async and await for I/O-bound operations";

    /// <summary>
    /// 名稱應加上基底型別名稱作為尾碼的常見基底型別（設計指南 Names of Common Types）。
    /// 以基底型別名稱的結尾比對，間接的基底型別也算（例如 MemoryStream → Stream、ArgumentException → Exception）。
    /// </summary>
    private static readonly string[] SuffixBaseTypes = ["Attribute", "EventArgs", "Exception", "Stream"];

    /// <summary>
    /// 實作這些介面的型別應加上 Dictionary 或 Collection 尾碼（Names of Common Types；Dictionary 優先於一般集合）。
    /// 只看語法、看不到繼承鏈，因此除了設計指南列出的介面，也列入本身就實作這些介面的常見 BCL 集合基底類別
    /// （例如繼承 Collection&lt;T&gt; 的型別也實作了 IList&lt;T&gt;）。Queue、Stack、HashSet 等不列入：
    /// 以它們為基底時，名稱用 Queue、Stack、Set 結尾也是慣用寫法。名稱比對不含泛型參數（IList&lt;T&gt; → IList）。
    /// </summary>
    private static readonly HashSet<string> DictionaryInterfaces = new(StringComparer.Ordinal)
    {
        "IDictionary", "IReadOnlyDictionary", "Dictionary", "SortedDictionary", "ConcurrentDictionary", "ReadOnlyDictionary", "DictionaryBase",
    };

    private static readonly HashSet<string> CollectionInterfaces = new(StringComparer.Ordinal)
    {
        "IEnumerable", "ICollection", "IList", "IReadOnlyCollection", "IReadOnlyList",
        "Collection", "ReadOnlyCollection", "ObservableCollection", "KeyedCollection", "CollectionBase", "ReadOnlyCollectionBase", "List",
    };

    /// <summary>Collection、Dictionary 尾碼的查詢，放在基底型別尾碼之後。</summary>
    private static readonly string[] InterfaceSuffixes = ["Dictionary", "Collection"];

    /// <summary>C# 語言特有的型別名稱（設計指南建議以語意或 CLR 型別命名）。</summary>
    private static readonly HashSet<string> LanguageSpecificWords = new(StringComparer.Ordinal)
    {
        "Int", "Uint", "Long", "Ulong", "Short", "Ushort", "Float", "Bool", "Sbyte",
    };

    private static readonly HashSet<string> CollectionTypeNames = new(StringComparer.Ordinal)
    {
        "List", "IList", "ICollection", "Collection", "IEnumerable", "IReadOnlyList", "IReadOnlyCollection", "HashSet", "ISet",
    };

    private static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Latest);

    public IReadOnlyList<string> BuildQueries(string code)
    {
        var root = CSharpSyntaxTree.ParseText(code, ParseOptions).GetRoot();
        var nodes = root.DescendantNodes().ToList();
        var found = new HashSet<string>(StringComparer.Ordinal);
        void AddIf(bool condition, string query)
        {
            if (condition)
            {
                found.Add(query);
            }
        }

        var methods = nodes.OfType<MethodDeclarationSyntax>().Where(m => !m.Modifiers.Any(SyntaxKind.OverrideKeyword)).ToList();
        var properties = nodes.OfType<PropertyDeclarationSyntax>().Where(p => !p.Modifiers.Any(SyntaxKind.OverrideKeyword)).ToList();
        var types = nodes.OfType<TypeDeclarationSyntax>().ToList();
        var enums = nodes.OfType<EnumDeclarationSyntax>().ToList();
        var parameters = nodes.OfType<ParameterSyntax>().Where(p => p.Parent?.Parent is BaseMethodDeclarationSyntax).ToList();
        var baseTypeNames = types.SelectMany(t => t.BaseList?.Types ?? []).Select(b => SimpleName(b.Type)).ToList();
        var identifiers = parameters.Select(p => p.Identifier.ValueText)
            .Concat(nodes.OfType<VariableDeclaratorSyntax>().Select(v => v.Identifier.ValueText));

        AddIf(SqlStrings.ContainsDynamicSql(root), ParameterizedCommands);
        var loadsRelatedDataInLoop = LoadsRelatedDataInLoop(nodes);
        AddIf(loadsRelatedDataInLoop, EagerLoading);
        AddIf(loadsRelatedDataInLoop, LazyLoading);
        var usesEfCore = UsesEfCore(nodes);
        AddIf(usesEfCore && CollectionIncludes(nodes).Count > 0, CartesianExplosion);
        // Buffering and streaming 章節的條目（避免 ToList 後再做 LINQ）以查詢句檢索不到，只查投影的規範。
        AddIf(usesEfCore && BufferedThenQueried(nodes).Count > 0, ProjectOnlyNeeded);
        AddIf(usesEfCore && FiltersOnColumnExpression(nodes), ColumnExpressionFilters);
        AddIf(usesEfCore && UsesOffsetPagination(nodes), KeysetPagination);
        // [AllowAnonymous] 讓 [Authorize] 失效的組合已由 RL4001 確定性回報，不再請模型重述。
        AddIf(types.Any(IsController) && (!HasAttribute(nodes, "Authorize") || HasAttribute(nodes, "AllowAnonymous")) &&
              !nodes.OfType<ClassDeclarationSyntax>().Any(c => AuthorizationAnalyzer.IgnoredAuthorizeAttributes(c).Any()), AuthorizeAttribute);
        AddIf(CacheInvalidation.WritesWithoutInvalidation(root).Count > 0, RemoveStaleCacheEntries);
        AddIf(DisposesInjectedService(types), ServiceDisposal);
        AddIf(InjectsServicesIntoMiddlewareConstructor(types), MiddlewareScopedServices);
        var sharedWrites = ThreadSafety.SharedWritesInParallelLoops(root);
        AddIf(sharedWrites.Count > 0, SharedMemoryInParallel);
        AddIf(sharedWrites.Count > 0, NonThreadSafeCallsInParallel);
        AddIf(sharedWrites.Any(w => w is InvocationExpressionSyntax), ConcurrentCollections);
        AddIf(ThreadSafety.SynchronizedCallsInParallelLoops(root).Count > 0, SynchronizedCallsInParallel);
        var staticMutations = ThreadSafety.StaticFieldMutations(root);
        AddIf(staticMutations.Any(m => m.IsIncrement), RaceConditionIncrement);
        AddIf(staticMutations.Any(m => m.InStaticMethod), StaticMethodsAlterStaticState);
        // 實例方法修改 static 欄位（例如對 static List 呼叫 Add）：每個實例共用同一份資料，同樣需要同步。++ 已由 RaceConditionIncrement 查詢。
        AddIf(staticMutations.Any(m => !m.InStaticMethod && !m.IsIncrement), StaticDataThreadSafe);
        AddIf(nodes.Any(n => n is ThrowStatementSyntax or ThrowExpressionSyntax), SpecificExceptions);
        AddIf(nodes.Any(n => n is CatchClauseSyntax), CatchOnlyHandled);
        AddIf(nodes.OfType<MemberAccessExpressionSyntax>().Any(m => m.Name.Identifier.ValueText is "Result" or "Wait" or "WaitAll" or "WaitAny" or "GetResult"), BlockingTasks);
        // 迴圈中逐一執行 EF Core 查詢時改送 N+1 的規範：同一個 DbContext 不能同時執行多個查詢，WhenAll 不適用。
        AddIf(!loadsRelatedDataInLoop && AwaitsEachItemInLoop(nodes), WaitForMultipleTasks);
        AddIf(methods.Any(IsAsyncMethod), AsyncSuffix);
        AddIf(DeclaresCoreTypeName(nodes), CoreTypeNameConflicts);
        AddIf(methods.Any(m => m.Identifier.ValueText.EndsWith("Ex", StringComparison.Ordinal) || char.IsDigit(m.Identifier.ValueText[^1])), NewVersionNames);
        AddIf(methods.Any(m => Words(m.Identifier.ValueText).Any(LanguageSpecificWords.Contains)), LanguageSpecificNames);
        AddIf(identifiers.Any(id => HungarianPrefix().IsMatch(id)), HungarianNotation);
        AddIf(properties.Any(p => p.Type is PredefinedTypeSyntax { Keyword.RawKind: (int)SyntaxKind.BoolKeyword }), BooleanProperties);
        AddIf(properties.Any(p => IsCollectionType(p.Type)), CollectionProperties);
        AddIf(properties.Any(p => methods.Any(m => m.Identifier.ValueText == "Get" + p.Identifier.ValueText)), PropertiesMatchingGetMethods);

        var hasEvents = nodes.Any(n => n is EventFieldDeclarationSyntax or EventDeclarationSyntax);
        AddIf(hasEvents, EventBeforeAfter);
        AddIf(hasEvents, EventNames);

        // 列舉的名稱規範在同一個章節，檢索時同一章節的片段有上限：只有名稱或值出現對應訊號時才查詢尾碼與前置詞，
        // 避免一律送出的條目佔掉單複數規範的名額。
        var hasFlags = enums.Any(e => e.AttributeLists.SelectMany(l => l.Attributes).Any(a => SimpleName(a.Name) is "Flags" or "FlagsAttribute"));
        AddIf(hasFlags, FlagsEnumNames);
        AddIf(enums.Count > 0 && !hasFlags, EnumNames);
        AddIf(enums.Any(e => e.Identifier.ValueText.EndsWith("Flag", StringComparison.Ordinal) || e.Identifier.ValueText.EndsWith("Flags", StringComparison.Ordinal)), EnumFlagsSuffix);
        AddIf(enums.Any(e => e.Identifier.ValueText.Length > 4 && e.Identifier.ValueText.EndsWith("Enum", StringComparison.Ordinal)), EnumSuffix);
        AddIf(enums.Any(HasSharedValuePrefix), EnumValuePrefix);

        AddIf(nodes.Any(n => n is TypeParameterSyntax), GenericTypeParameters);
        foreach (var baseType in SuffixBaseTypes.Where(suffix => baseTypeNames.Any(name => name.EndsWith(suffix, StringComparison.Ordinal))))
        {
            found.Add(SuffixQuery(baseType));
        }

        AddIf(baseTypeNames.Any(DictionaryInterfaces.Contains), InterfaceSuffixQuery("Dictionary"));
        AddIf(!baseTypeNames.Any(DictionaryInterfaces.Contains) && baseTypeNames.Any(CollectionInterfaces.Contains), InterfaceSuffixQuery("Collection"));

        AddIf(types.Any(t => t is ClassDeclarationSyntax { BaseList: not null }), DerivedClassNames);
        var hasClasses = types.Any(t => t is ClassDeclarationSyntax or StructDeclarationSyntax or RecordDeclarationSyntax);
        AddIf(hasClasses, ClassPrefix);
        AddIf(hasClasses, TypeNames);
        AddIf(types.Any(t => t is InterfaceDeclarationSyntax), InterfaceNames);
        AddIf(methods.Count > 0, MethodNames);
        AddIf(properties.Count > 0, PropertyNames);
        AddIf(parameters.Count > 0, ParameterNames);
        AddIf(nodes.Any(n => n is LocalDeclarationStatementSyntax), VariableNames);

        var hasDeclarations = nodes.Any(n => n is MemberDeclarationSyntax and not GlobalStatementSyntax);
        AddIf(hasDeclarations, Abbreviations);
        AddIf(hasDeclarations, Readability);
        AddIf(nodes.Any(n => n is AwaitExpressionSyntax), AsyncGuidelines);

        // 依優先順序排列；基底型別與集合介面尾碼的查詢放在 DerivedClassNames 之前。
        return [.. Priority.SelectMany(q => q == DerivedClassNames
            ? [.. SuffixBaseTypes.Select(SuffixQuery), .. InterfaceSuffixes.Select(InterfaceSuffixQuery), q]
            : new[] { q }).Where(found.Contains)];
    }

    /// <summary>基底型別尾碼的查詢，例如「DO add the suffix "Attribute" to names of types derived from System.Attribute」。</summary>
    public static string SuffixQuery(string baseType) => $"DO add the suffix \"{baseType}\" to names of types derived from {baseType}";

    /// <summary>集合介面尾碼的查詢，例如「DO add the suffix "Collection" to names of types implementing IEnumerable, ICollection, or IList」。</summary>
    public static string InterfaceSuffixQuery(string suffix) => suffix == "Dictionary"
        ? "DO add the suffix \"Dictionary\" to names of types implementing IDictionary or IDictionary<TKey,TValue>"
        : $"DO add the suffix \"{suffix}\" to names of types implementing IEnumerable, ICollection, or IList";

    /// <summary>兩個以上的列舉值有相同的開頭單字或小寫前置詞（例如 ClrRed、ClrGreen；adOpen、adClose）。</summary>
    private static bool HasSharedValuePrefix(EnumDeclarationSyntax e)
    {
        var prefixes = e.Members.Select(m => LeadingWord(m.Identifier.ValueText)).ToList();
        return prefixes.Count >= 2 && prefixes.All(p => p.Length > 0 && p.Length < 6) && prefixes.Distinct(StringComparer.Ordinal).Count() == 1;
    }

    /// <summary>名稱開頭到第二個大寫字母之前的部分（ClrRed → Clr、adOpen → ad）；沒有第二個單字時回傳空字串。</summary>
    private static string LeadingWord(string name)
    {
        for (var i = 1; i < name.Length; i++)
        {
            if (char.IsUpper(name[i]))
            {
                return name[..i];
            }
        }

        return string.Empty;
    }

    private static readonly string[] Priority =
    [
        ParameterizedCommands, AuthorizeAttribute, EagerLoading, LazyLoading, CartesianExplosion, ProjectOnlyNeeded, ColumnExpressionFilters, KeysetPagination,
        RemoveStaleCacheEntries, ServiceDisposal, MiddlewareScopedServices,
        SharedMemoryInParallel, NonThreadSafeCallsInParallel, ConcurrentCollections, SynchronizedCallsInParallel, RaceConditionIncrement, StaticMethodsAlterStaticState, StaticDataThreadSafe,
        SpecificExceptions, CatchOnlyHandled, BlockingTasks, WaitForMultipleTasks, AsyncSuffix, CoreTypeNameConflicts, DerivedClassNames, NewVersionNames, LanguageSpecificNames,
        HungarianNotation, BooleanProperties, CollectionProperties, PropertiesMatchingGetMethods, EventBeforeAfter, EventNames,
        FlagsEnumNames, EnumNames, EnumFlagsSuffix, EnumSuffix, EnumValuePrefix, GenericTypeParameters, ClassPrefix, TypeNames, InterfaceNames,
        MethodNames, PropertyNames, ParameterNames, VariableNames, Abbreviations, Readability, AsyncGuidelines,
    ];

    /// <summary>
    /// 規範檢查的重點：片段是 EF Core 的 eager／lazy loading 規範時，指出程式碼中「每個項目各讀一次資料」的迴圈與行號；
    /// 片段是執行緒的規範時，指出寫入共用狀態的行號。讓模型知道這段規範是因為哪幾行被選中；其他片段回傳 null。
    /// 只陳述程式碼的結構，是否違反仍由模型依片段判斷。
    /// </summary>
    public static string? DescribeFocus(string code, string? heading)
    {
        if (heading is null)
        {
            return null;
        }

        if (ThreadingFocus(code, heading) is { } threading)
        {
            return threading;
        }

        if (CacheFocus(code, heading) is { } cache)
        {
            return cache;
        }

        if (QueryShapeFocus(code, heading) is { } queryShape)
        {
            return queryShape;
        }

        if (SignalFocus(code, heading) is { } signal)
        {
            return signal;
        }

        if (!(heading.Contains("eagerly", StringComparison.OrdinalIgnoreCase) || heading.Contains("lazy loading", StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        var tree = CSharpSyntaxTree.ParseText(code);
        var nodes = tree.GetRoot().DescendantNodes().ToList();
        if (!UsesEfCore(nodes))
        {
            return null;
        }

        var included = IncludedNavigations(nodes);
        var loops = nodes.OfType<CommonForEachStatementSyntax>()
            .Where(loop => LoadsDataPerItem(loop, included))
            .Where(loop => !loop.Ancestors().OfType<CommonForEachStatementSyntax>().Any(outer => LoadsDataPerItem(outer, included)))
            .Select(loop =>
            {
                var span = tree.GetLineSpan(loop.Span);
                return $"lines {span.StartLinePosition.Line + 1}-{span.EndLinePosition.Line + 1} (the loop over `{loop.Expression}`)";
            })
            .ToList();
        return loops.Count == 0
            ? null
            : $"This excerpt was selected because the code reads data for each item inside a loop: {string.Join("; ", loops)}. " +
              "Check those statements against this excerpt, including how the related data is loaded before the loop.";
    }

    /// <summary>平行迴圈的規範章節（平行程式設計的潛在問題、執行緒安全的集合）與共用狀態的規範章節（管理執行緒的最佳做法）。</summary>
    private static readonly string[] ParallelHeadings = ["shared memory", "non-thread-safe", "System.Collections.Generic"];

    private static readonly string[] StaticStateHeadings = ["race condition", "class libraries"];

    /// <summary>HybridCache 的「Remove cache entries by key」：指出寫入資料、但沒有移除或更新快取的行號。</summary>
    private static string? CacheFocus(string code, string heading)
    {
        if (!heading.Contains("Remove cache entries", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var tree = CSharpSyntaxTree.ParseText(code, ParseOptions);
        var lines = CacheInvalidation.WritesWithoutInvalidation(tree.GetRoot())
            .Select(w => $"line {tree.GetLineSpan(w.Span).StartLinePosition.Line + 1} (`{w}`)")
            .Distinct(StringComparer.Ordinal)
            .ToList();
        return lines.Count == 0
            ? null
            : $"This excerpt was selected because the code writes data in a class that caches data, and the method doesn't remove or update a cache entry: {string.Join("; ", lines)}. " +
              "Check those statements against this excerpt.";
    }

    private static string? ThreadingFocus(string code, string heading)
    {
        var parallel = ParallelHeadings.Any(h => heading.Contains(h, StringComparison.OrdinalIgnoreCase));
        var staticState = StaticStateHeadings.Any(h => heading.Contains(h, StringComparison.OrdinalIgnoreCase));
        if (!parallel && !staticState)
        {
            return null;
        }

        var tree = CSharpSyntaxTree.ParseText(code, ParseOptions);
        var root = tree.GetRoot();
        var writes = parallel
            ? ThreadSafety.SharedWritesInParallelLoops(root)
            : [.. ThreadSafety.StaticFieldMutations(root).Select(m => m.Node)];
        var lines = writes
            .Select(w => $"line {tree.GetLineSpan(w.Span).StartLinePosition.Line + 1} (`{w}`)")
            .Distinct(StringComparer.Ordinal)
            .ToList();
        return lines.Count == 0
            ? null
            : (parallel
                ? "This excerpt was selected because the code writes to state shared by the iterations of a parallel loop: "
                : "This excerpt was selected because the code changes a static field outside a lock: ") +
              $"{string.Join("; ", lines)}. Check those statements against this excerpt.";
    }

    /// <summary>
    /// EF Core 查詢寫法的規範章節：同一個查詢 Include 多個集合（Avoid cartesian explosion），
    /// 或把查詢結果 ToList 之後再於記憶體中做 LINQ 運算（Project only properties you need）。
    /// </summary>
    private static string? QueryShapeFocus(string code, string heading)
    {
        var cartesian = heading.Contains("cartesian", StringComparison.OrdinalIgnoreCase);
        var inMemory = heading.Contains("Project only", StringComparison.OrdinalIgnoreCase);
        if (!cartesian && !inMemory)
        {
            return null;
        }

        var tree = CSharpSyntaxTree.ParseText(code, ParseOptions);
        var nodes = tree.GetRoot().DescendantNodes().ToList();
        if (!UsesEfCore(nodes))
        {
            return null;
        }

        string Lines(SyntaxNode node)
        {
            var span = tree.GetLineSpan(node.Span);
            return span.StartLinePosition.Line == span.EndLinePosition.Line
                ? $"line {span.StartLinePosition.Line + 1}"
                : $"lines {span.StartLinePosition.Line + 1}-{span.EndLinePosition.Line + 1}";
        }

        if (cartesian)
        {
            var queries = CollectionIncludes(nodes).Select(Lines).Distinct(StringComparer.Ordinal).ToList();
            return queries.Count == 0
                ? null
                : $"This excerpt was selected because one query includes several collection navigations: {string.Join("; ", queries)}. " +
                  "Check that query against this excerpt.";
        }

        var buffered = BufferedThenQueried(nodes)
            .Select(b => $"{Lines(b.Query)} load the results into `{b.Variable}`, then {Lines(b.Use)} runs `{b.Use}` in memory")
            .Distinct(StringComparer.Ordinal)
            .ToList();
        return buffered.Count == 0
            ? null
            : $"This excerpt was selected because the code loads query results into a list and then processes them with LINQ in memory: {string.Join("; ", buffered)}. " +
              "Check those statements against this excerpt.";
    }

    /// <summary>
    /// 同一個查詢以 Include 載入兩個以上的集合導覽屬性，且沒有 AsSplitQuery：每多一個一對多關聯，JOIN 的結果就重複更多資料。
    /// 單檔看不出導覽屬性是不是集合，以複數名稱（Lines、Payments）判斷；ThenInclude 是同一條關聯的下一層，不另外計算。
    /// 回傳整個查詢（最外層的呼叫鏈）。
    /// </summary>
    private static List<ExpressionSyntax> CollectionIncludes(IReadOnlyList<SyntaxNode> nodes) =>
        nodes.OfType<InvocationExpressionSyntax>()
            .Where(i => i.Parent is not MemberAccessExpressionSyntax)
            .Select(chain => (Chain: (ExpressionSyntax)chain, Calls: CallChain(chain)))
            .Where(q => !q.Calls.Any(c => c.Name == "AsSplitQuery") &&
                        q.Calls.Count(c => c.Name == "Include" && c.Navigation is { } n && IsPluralName(n)) >= 2)
            .Select(q => q.Chain)
            .ToList();

    /// <summary>呼叫鏈上的每個方法名稱，以及 Include 的導覽屬性名稱（<c>Include(o => o.Lines)</c> → Lines）。</summary>
    private static List<(string Name, string? Navigation)> CallChain(ExpressionSyntax expression)
    {
        var calls = new List<(string, string?)>();
        while (true)
        {
            switch (expression)
            {
                case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax member } invocation:
                    var navigation = invocation.ArgumentList.Arguments.FirstOrDefault()?.Expression switch
                    {
                        SimpleLambdaExpressionSyntax { ExpressionBody: MemberAccessExpressionSyntax body } => body.Name.Identifier.ValueText,
                        LiteralExpressionSyntax literal => literal.Token.ValueText.Split('.')[0],
                        _ => null,
                    };
                    calls.Add((member.Name.Identifier.ValueText, navigation));
                    expression = member.Expression;
                    break;
                case MemberAccessExpressionSyntax access:
                    expression = access.Expression;
                    break;
                case AwaitExpressionSyntax awaited:
                    expression = awaited.Expression;
                    break;
                default:
                    return calls;
            }
        }
    }

    private static bool IsPluralName(string name) =>
        name.Length > 2 && name.EndsWith('s') && !name.EndsWith("ss", StringComparison.Ordinal) && !name.EndsWith("us", StringComparison.Ordinal);

    /// <summary>把查詢結果讀成清單的方法；之後再做 LINQ 運算，等於在記憶體中處理所有資料。</summary>
    private static readonly HashSet<string> BufferingMethods = new(StringComparer.Ordinal) { "ToList", "ToListAsync", "ToArray", "ToArrayAsync" };

    /// <summary>清單之後在記憶體中執行的 LINQ 運算（加總、投影、篩選等）。</summary>
    private static readonly HashSet<string> InMemoryOperators = new(StringComparer.Ordinal)
    {
        "Sum", "Select", "Count", "Max", "Min", "Average", "Where", "Any", "All", "First", "FirstOrDefault", "OrderBy", "OrderByDescending", "GroupBy", "Distinct",
    };

    /// <summary>
    /// 區域變數以 ToList／ToArray（可加 await、ConfigureAwait）取得查詢結果，之後又對這個變數呼叫 LINQ 運算子（<c>orders.Sum(o => o.Total)</c>）：
    /// 運算可以在資料庫中完成（SumAsync、Select 投影），不必先把整個實體讀進記憶體。只用 foreach 逐筆處理的不算。
    /// </summary>
    private static List<(SyntaxNode Query, string Variable, InvocationExpressionSyntax Use)> BufferedThenQueried(IReadOnlyList<SyntaxNode> nodes) =>
        nodes.OfType<VariableDeclaratorSyntax>()
            .Where(v => v.Initializer?.Value is { } value && CallChain(value).Any(c => BufferingMethods.Contains(c.Name)))
            .SelectMany(v =>
            {
                var scope = v.FirstAncestorOrSelf<BlockSyntax>();
                return (scope?.DescendantNodes() ?? []).OfType<InvocationExpressionSyntax>()
                    .Where(i => i.Expression is MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax receiver } member &&
                                receiver.Identifier.ValueText == v.Identifier.ValueText &&
                                InMemoryOperators.Contains(member.Name.Identifier.ValueText))
                    .Select(i => ((SyntaxNode)v, v.Identifier.ValueText, i));
            })
            .ToList();

    /// <summary>EF Core 程式碼在迴圈中逐筆讀取相關資料（N+1）：由 eager／lazy loading 的規範處理，不再送出 Task.WhenAll 的規範。</summary>
    private static bool LoadsRelatedDataInLoop(IReadOnlyList<SyntaxNode> nodes)
    {
        var included = IncludedNavigations(nodes);
        return UsesEfCore(nodes) && nodes.OfType<CommonForEachStatementSyntax>().Any(loop => LoadsDataPerItem(loop, included));
    }

    /// <summary>EF Core 查詢的訊號：using Microsoft.EntityFrameworkCore、DbContext／DbSet 型別，或 Include、ToListAsync 等 EF Core 特有的方法。</summary>
    private static bool UsesEfCore(IReadOnlyList<SyntaxNode> nodes) =>
        nodes.OfType<UsingDirectiveSyntax>().Any(u => u.Name?.ToString() == "Microsoft.EntityFrameworkCore") ||
        nodes.OfType<IdentifierNameSyntax>().Any(i => i.Identifier.ValueText is "DbContext" or "DbSet" ||
            i.Identifier.ValueText.EndsWith("DbContext", StringComparison.Ordinal)) ||
        nodes.OfType<GenericNameSyntax>().Any(g => g.Identifier.ValueText == "DbSet") ||
        nodes.OfType<MemberAccessExpressionSyntax>().Any(m => EfCoreMethods.Contains(m.Name.Identifier.ValueText));

    private static readonly HashSet<string> EfCoreMethods = new(StringComparer.Ordinal)
    {
        "Include", "ThenInclude", "AsNoTracking", "ToListAsync", "FirstOrDefaultAsync", "SingleOrDefaultAsync", "AnyAsync", "CountAsync", "LoadAsync",
    };

    /// <summary>會實際執行查詢的方法；在迴圈中呼叫時，每個項目都會多一次資料庫往返。</summary>
    private static readonly HashSet<string> QueryExecutionMethods = new(StringComparer.Ordinal)
    {
        "ToList", "ToListAsync", "ToArray", "ToArrayAsync", "First", "FirstOrDefault", "FirstOrDefaultAsync", "Single", "SingleOrDefault",
        "SingleOrDefaultAsync", "Count", "CountAsync", "Any", "AnyAsync", "Find", "FindAsync", "Load", "LoadAsync", "Sum", "SumAsync",
    };

    /// <summary>字串、可為 null 的值與日期常見的成員；<c>invoice.Number.Length</c>、<c>order.PaidAt.Value</c> 讀的是一般屬性的值，不是導覽屬性。</summary>
    private static readonly HashSet<string> ValueMembers = new(StringComparer.Ordinal) { "Length", "Count", "Value", "HasValue", "Date", "Year", "Month", "Day" };

    /// <summary>以 Include／ThenInclude 載入的導覽屬性名稱（<c>Include(i => i.Customer)</c>、<c>Include("Customer")</c>），讀取它們不算延遲載入。</summary>
    private static HashSet<string> IncludedNavigations(IReadOnlyList<SyntaxNode> nodes) =>
        nodes.OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Include" or "ThenInclude" })
            .SelectMany(i => i.ArgumentList.Arguments.SelectMany(a => a.Expression switch
            {
                LiteralExpressionSyntax literal => literal.Token.ValueText.Split('.'),
                _ => a.Expression.DescendantNodesAndSelf().OfType<MemberAccessExpressionSyntax>().Select(m => m.Name.Identifier.ValueText),
            }))
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// 迴圈對每個項目各讀一次資料（N+1 的典型寫法）：迴圈內再走訪迴圈變數的導覽屬性（<c>foreach (var post in blog.Posts)</c>），
    /// 在迴圈內執行查詢（<c>db.Posts.Where(...).ToList()</c>、<c>await db.Posts.CountAsync(...)</c>），
    /// 或讀取迴圈變數的參考導覽屬性（<c>invoice.Customer.Name</c>；沒有以 Include 載入時會延遲載入）。
    /// 單檔看不出屬性是不是導覽屬性，只以 <c>變數.屬性.成員</c> 的形狀判斷；是否違反仍由模型依片段判斷。
    /// </summary>
    private static bool LoadsDataPerItem(CommonForEachStatementSyntax loop, IReadOnlySet<string> included)
    {
        var variable = loop is ForEachStatementSyntax f ? f.Identifier.ValueText : null;
        var body = loop.Statement.DescendantNodesAndSelf().ToList();
        var nestedOverNavigation = variable is not null && body.OfType<ForEachStatementSyntax>().Any(inner =>
            inner.Expression is MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax owner } && owner.Identifier.ValueText == variable);
        var readsReferenceNavigation = variable is not null && body.OfType<MemberAccessExpressionSyntax>().Any(outer =>
            outer.Expression is MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax owner } navigation &&
            owner.Identifier.ValueText == variable && !included.Contains(navigation.Name.Identifier.ValueText) &&
            outer.Parent is not InvocationExpressionSyntax && !ValueMembers.Contains(outer.Name.Identifier.ValueText));
        var queryPerItem = body.OfType<InvocationExpressionSyntax>().Any(i =>
            i.Expression is MemberAccessExpressionSyntax member && QueryExecutionMethods.Contains(member.Name.Identifier.ValueText) &&
            member.Expression.DescendantNodesAndSelf().OfType<MemberAccessExpressionSyntax>().Any());
        return nestedOverNavigation || queryPerItem || readsReferenceNavigation;
    }

    /// <summary>ASP.NET Core Controller：繼承 Controller／ControllerBase，或標註 [ApiController]。</summary>
    internal static bool IsController(TypeDeclarationSyntax type) =>
        type.BaseList?.Types.Any(b => SimpleName(b.Type) is "Controller" or "ControllerBase") == true ||
        type.AttributeLists.SelectMany(l => l.Attributes).Any(a => SimpleName(a.Name) is "ApiController" or "ApiControllerAttribute");

    private static bool HasAttribute(IReadOnlyList<SyntaxNode> nodes, string name) =>
        nodes.OfType<AttributeSyntax>().Any(a => SimpleName(a.Name) == name || SimpleName(a.Name) == name + "Attribute");

    private static bool IsAsyncMethod(MethodDeclarationSyntax method) =>
        method.Modifiers.Any(SyntaxKind.AsyncKeyword) ||
        SimpleName(method.ReturnType) is "Task" or "ValueTask";

    private static string SimpleName(TypeSyntax type) => type switch
    {
        GenericNameSyntax g => g.Identifier.ValueText,
        IdentifierNameSyntax i => i.Identifier.ValueText,
        QualifiedNameSyntax q => SimpleName(q.Right),
        AliasQualifiedNameSyntax a => SimpleName(a.Name),
        _ => type.ToString(),
    };

    /// <summary>常見的匈牙利命名前置詞（例如 strName、iCount、bEnabled）。</summary>
    [GeneratedRegex("^(str|int|i|n|b|f|d|s|obj|lst|arr|sz)[A-Z]")]
    private static partial Regex HungarianPrefix();

    private static bool IsCollectionType(TypeSyntax type) => type switch
    {
        ArrayTypeSyntax => true,
        GenericNameSyntax generic => CollectionTypeNames.Contains(generic.Identifier.ValueText),
        QualifiedNameSyntax { Right: GenericNameSyntax generic } => CollectionTypeNames.Contains(generic.Identifier.ValueText),
        NullableTypeSyntax nullable => IsCollectionType(nullable.ElementType),
        _ => false,
    };

    /// <summary>把 PascalCase 名稱拆成單字，例如 GetIntValue → Get、Int、Value。</summary>
    internal static IEnumerable<string> Words(string name) => PascalWord().Matches(name).Select(m => m.Value);

    [GeneratedRegex("[A-Z][a-z0-9]*")]
    private static partial Regex PascalWord();
}
