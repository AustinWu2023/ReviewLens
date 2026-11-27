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

    /// <summary>實作這些介面的型別應加上 Dictionary 或 Collection 尾碼（Names of Common Types；IDictionary 優先於一般集合）。</summary>
    private static readonly HashSet<string> DictionaryInterfaces = new(StringComparer.Ordinal) { "IDictionary" };

    private static readonly HashSet<string> CollectionInterfaces = new(StringComparer.Ordinal) { "IEnumerable", "ICollection", "IList" };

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
        AddIf(nodes.Any(n => n is ThrowStatementSyntax or ThrowExpressionSyntax), SpecificExceptions);
        AddIf(nodes.Any(n => n is CatchClauseSyntax), CatchOnlyHandled);
        AddIf(nodes.OfType<MemberAccessExpressionSyntax>().Any(m => m.Name.Identifier.ValueText is "Result" or "Wait" or "GetResult"), BlockingTasks);
        AddIf(methods.Any(IsAsyncMethod), AsyncSuffix);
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
        ParameterizedCommands, SpecificExceptions, CatchOnlyHandled, BlockingTasks, AsyncSuffix, DerivedClassNames, NewVersionNames, LanguageSpecificNames,
        HungarianNotation, BooleanProperties, CollectionProperties, PropertiesMatchingGetMethods, EventBeforeAfter, EventNames,
        FlagsEnumNames, EnumNames, EnumFlagsSuffix, EnumSuffix, EnumValuePrefix, GenericTypeParameters, ClassPrefix, TypeNames, InterfaceNames,
        MethodNames, PropertyNames, ParameterNames, VariableNames, Abbreviations, Readability, AsyncGuidelines,
    ];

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
