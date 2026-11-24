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
    // 依優先順序排列：越具體的訊號越前面，一般性的命名規範放在最後。
    public const string SpecificExceptions = "Use specific exception types to provide meaningful error messages";
    public const string CatchOnlyHandled = "Only catch exceptions that can be properly handled; avoid catching general exceptions";
    public const string LanguageSpecificNames = "DO use semantically interesting names rather than language-specific keywords for type names, for example GetLength rather than GetInt";
    public const string BooleanProperties = "DO name Boolean properties with an affirmative phrase (CanSeek instead of CantSeek)";
    public const string CollectionProperties = "DO name collection properties with a plural phrase describing the items in the collection instead of using a singular phrase followed by List or Collection";
    public const string EventNames = "DO name events with a verb; use present and past tenses for before and after events, do not use Before or After prefixes";
    public const string GenericTypeParameters = "DO name generic type parameters with descriptive names and prefix them with T";
    public const string EnumNames = "Naming enumerations: use a singular type name, do not use an Enum suffix";
    public const string AsyncGuidelines = "Use asynchronous programming with async and await for I/O-bound operations; avoid blocking on tasks";
    public const string TypeNames = "DO name classes and structs with nouns or noun phrases; DO NOT give class names a prefix";
    public const string InterfaceNames = "DO name interfaces with adjective phrases, or occasionally with nouns or noun phrases";
    public const string MethodNames = "DO give methods names that are verbs or verb phrases";
    public const string PropertyNames = "DO name properties using a noun, noun phrase, or adjective";
    public const string ParameterNames = "DO use descriptive parameter names; consider names based on a parameter's meaning rather than the parameter's type";
    public const string VariableNames = "Don't use variable names to specify the type of the variable";
    public const string Abbreviations = "DO NOT use abbreviations or contractions as part of identifier names";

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

        if (nodes.Any(n => n is ThrowStatementSyntax or ThrowExpressionSyntax))
        {
            found.Add(SpecificExceptions);
        }

        if (nodes.Any(n => n is CatchClauseSyntax))
        {
            found.Add(CatchOnlyHandled);
        }

        var methods = nodes.OfType<MethodDeclarationSyntax>().Where(m => !m.Modifiers.Any(SyntaxKind.OverrideKeyword)).ToList();
        if (methods.Any(m => Words(m.Identifier.ValueText).Any(LanguageSpecificWords.Contains)))
        {
            found.Add(LanguageSpecificNames);
        }

        var properties = nodes.OfType<PropertyDeclarationSyntax>().Where(p => !p.Modifiers.Any(SyntaxKind.OverrideKeyword)).ToList();
        if (properties.Any(p => p.Type is PredefinedTypeSyntax { Keyword.RawKind: (int)SyntaxKind.BoolKeyword }))
        {
            found.Add(BooleanProperties);
        }

        if (properties.Any(p => IsCollectionType(p.Type)))
        {
            found.Add(CollectionProperties);
        }

        if (nodes.Any(n => n is EventFieldDeclarationSyntax or EventDeclarationSyntax))
        {
            found.Add(EventNames);
        }

        if (nodes.Any(n => n is TypeParameterSyntax))
        {
            found.Add(GenericTypeParameters);
        }

        if (nodes.Any(n => n is EnumDeclarationSyntax))
        {
            found.Add(EnumNames);
        }

        if (nodes.Any(n => n is AwaitExpressionSyntax) || methods.Any(m => m.Modifiers.Any(SyntaxKind.AsyncKeyword)))
        {
            found.Add(AsyncGuidelines);
        }

        if (nodes.Any(n => n is ClassDeclarationSyntax or StructDeclarationSyntax or RecordDeclarationSyntax))
        {
            found.Add(TypeNames);
        }

        if (nodes.Any(n => n is InterfaceDeclarationSyntax))
        {
            found.Add(InterfaceNames);
        }

        if (methods.Count > 0)
        {
            found.Add(MethodNames);
        }

        if (properties.Count > 0)
        {
            found.Add(PropertyNames);
        }

        if (nodes.OfType<ParameterSyntax>().Any(p => p.Parent?.Parent is BaseMethodDeclarationSyntax))
        {
            found.Add(ParameterNames);
        }

        if (nodes.Any(n => n is LocalDeclarationStatementSyntax))
        {
            found.Add(VariableNames);
        }

        if (nodes.Any(n => n is MemberDeclarationSyntax and not GlobalStatementSyntax))
        {
            found.Add(Abbreviations);
        }

        // 依常數宣告的順序（優先順序）排列。
        return [.. Priority.Where(found.Contains)];
    }

    private static readonly string[] Priority =
    [
        SpecificExceptions, CatchOnlyHandled, LanguageSpecificNames, BooleanProperties, CollectionProperties, EventNames,
        GenericTypeParameters, EnumNames, AsyncGuidelines, TypeNames, InterfaceNames, MethodNames, PropertyNames,
        ParameterNames, VariableNames, Abbreviations,
    ];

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
