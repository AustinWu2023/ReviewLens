using System.Collections.Immutable;
using System.Globalization;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using ReviewLens.Application.Reviews;
using DomainSeverity = ReviewLens.Domain.Reviews.FindingSeverity;

namespace ReviewLens.Infrastructure.Reviews.Analysis;

/// <summary>
/// 以 Roslyn 分析單一 C# 檔案：語法與編譯器診斷、官方 CA 規則（Microsoft.CodeAnalysis.NetAnalyzers）與 ReviewLens 自訂規則。
/// 只建立 Compilation 做分析，不 Emit、不執行使用者的程式碼。
/// </summary>
public sealed class RoslynCodeAnalyzer : ICodeAnalyzer
{
    /// <summary>知識庫有對應官方文件、但預設未啟用的 CA 規則，在這裡明確啟用。</summary>
    public static readonly IReadOnlyDictionary<string, ReportDiagnostic> EnabledRules = new Dictionary<string, ReportDiagnostic>
    {
        ["CA1001"] = ReportDiagnostic.Warn,

        // C# 程式碼慣例：只 catch 能處理的例外，不 catch Exception 等一般例外。
        ["CA1031"] = ReportDiagnostic.Warn,
        ["CA1816"] = ReportDiagnostic.Warn,
        ["CA1849"] = ReportDiagnostic.Warn,
        ["CA2000"] = ReportDiagnostic.Warn,

        // 執行緒：不要鎖定識別不明確的物件（this、字串、Type 等），其他程式碼可能鎖定同一個物件而造成死結。
        ["CA2002"] = ReportDiagnostic.Warn,

        // ConfigureAwait 主要針對類別庫；應用程式碼通常不需要，所以只列為 Info。
        ["CA2007"] = ReportDiagnostic.Info,

        // 注入類漏洞。CA2100 依語法檢查 SQL 命令字串是否包含非常數的值；
        // CA3001／CA3003／CA3006 以資料流追蹤外部輸入（例如 Controller 的參數）是否流入 SQL、檔案路徑或命令。
        ["CA2100"] = ReportDiagnostic.Warn,
        ["CA3001"] = ReportDiagnostic.Warn,
        ["CA3003"] = ReportDiagnostic.Warn,
        ["CA3006"] = ReportDiagnostic.Warn,
    };

    /// <summary>注入類漏洞的規則（外部輸入流入 SQL、檔案路徑或命令）。</summary>
    public static readonly IReadOnlySet<string> InjectionRules = new HashSet<string>(StringComparer.Ordinal) { "CA2100", "CA3001", "CA3003", "CA3006" };

    /// <summary>單檔分析時，因為缺少其他檔案或套件而必然出現的錯誤；略過並計數，不當成程式碼的問題。</summary>
    public static readonly IReadOnlySet<string> MissingReferenceDiagnostics = new HashSet<string>(StringComparer.Ordinal)
    {
        "CS0012", // 型別定義在未參考的元件
        "CS0103", // 名稱不存在於目前內容
        "CS0118", // 名稱是 namespace 卻當成型別使用
        "CS0234", // 命名空間中找不到型別或命名空間
        "CS0246", // 找不到型別或命名空間
        "CS0400", // 全域命名空間中找不到型別
        "CS1061", // 型別沒有這個成員（通常是型別本身無法解析）
        "CS1069", // 型別已轉移到未參考的元件
        "CS7036", // 呼叫的建構子需要的參數（基底型別無法解析時常見）
        "CS8019", // 不需要的 using（隱含的全域 using 造成）
        "CS0105", // 重複的 using（與隱含的全域 using 重複）
        "CS8933", // using 已以全域 using 宣告
    };

    /// <summary>
    /// 由 Source Generator 產生實作的 partial 方法／屬性所使用的屬性。單檔分析不執行 Source Generator，
    /// 這些宣告必然出現「缺少實作」的錯誤（CS8795、CS9248），略過並計數。
    /// </summary>
    public static readonly IReadOnlySet<string> SourceGeneratorAttributes = new HashSet<string>(StringComparer.Ordinal)
    {
        "GeneratedRegex", // System.Text.RegularExpressions
        "LibraryImport",  // System.Runtime.InteropServices
        "LoggerMessage",  // Microsoft.Extensions.Logging
        "JSImport",       // System.Runtime.InteropServices.JavaScript
    };

    private static readonly IReadOnlySet<string> MissingPartialImplementation = new HashSet<string>(StringComparer.Ordinal) { "CS8795", "CS9248" };

    private readonly Lazy<ImmutableArray<MetadataReference>> _references = new(LoadReferences);
    private readonly Lazy<ImmutableArray<DiagnosticAnalyzer>> _analyzers;

    public RoslynCodeAnalyzer()
        : this(Path.Combine(AppContext.BaseDirectory, "Analyzers"))
    {
    }

    public RoslynCodeAnalyzer(string analyzerDirectory) =>
        _analyzers = new Lazy<ImmutableArray<DiagnosticAnalyzer>>(() => [.. LoadNetAnalyzers(analyzerDirectory), .. ReviewLensRules.Analyzers]);

    /// <summary>已載入的分析器數量（含自訂規則），用於確認官方分析器確實載入。</summary>
    public int AnalyzerCount => _analyzers.Value.Length;

    public async Task<CodeAnalysisResult> AnalyzeAsync(string fileName, string code, CancellationToken cancellationToken) =>
        (await AnalyzeAsync([new SourceFile(fileName, code)], settings: null, cancellationToken).ConfigureAwait(false))[0];

    public async Task<IReadOnlyList<CodeAnalysisResult>> AnalyzeAsync(
        IReadOnlyList<SourceFile> files, ProjectSettings? settings, CancellationToken cancellationToken)
    {
        // 同時提交的檔案放進同一個 Compilation：彼此的型別（包含 partial 類別的其他部分）都能解析。
        var project = settings?.ProjectFile;
        var parseOptions = ProjectCompilation.ParseOptions(project);
        var trees = files
            .Select(file => CSharpSyntaxTree.ParseText(file.Code, parseOptions, path: ProjectCompilation.TreePath(file.FileName), cancellationToken: cancellationToken))
            .ToList();
        var globalUsings = CSharpSyntaxTree.ParseText(
            ProjectCompilation.GlobalUsings(project), parseOptions, path: ProjectCompilation.TreePath("ImplicitUsings.g.cs"), cancellationToken: cancellationToken);

        // Nullable 沒有設定時只開啟註記（見 ProjectCompilation.Nullable）；.csproj 開啟 Nullable 時才回報 null 警告（例如 CS8602）。
        // 有頂層陳述式（Program.cs）時以可執行檔編譯，否則必然出現 CS8805。
        var outputKind = trees.Any(tree => tree.GetRoot(cancellationToken).ChildNodes().OfType<GlobalStatementSyntax>().Any())
            ? OutputKind.ConsoleApplication
            : OutputKind.DynamicallyLinkedLibrary;
        var options = new CSharpCompilationOptions(outputKind).WithNullableContextOptions(ProjectCompilation.Nullable(project));
        var analyzerOptions = new AnalyzerOptions([]);
        if (settings?.EditorConfig is { } editorConfig)
        {
            // 預設啟用的規則改由每個檔案的設定提供，.editorconfig 才能調整（例如把 CA2007 改為 warning）；NoWarn 仍然優先。
            var (treeOptions, analyzerConfigOptions) = ProjectCompilation.EditorConfig(editorConfig, trees, EnabledRules);
            options = options
                .WithSpecificDiagnosticOptions(ProjectCompilation.DiagnosticOptions(new Dictionary<string, ReportDiagnostic>(), project))
                .WithSyntaxTreeOptionsProvider(treeOptions);
            analyzerOptions = new AnalyzerOptions([], analyzerConfigOptions);
        }
        else
        {
            options = options.WithSpecificDiagnosticOptions(ProjectCompilation.DiagnosticOptions(EnabledRules, project));
        }

        var compilation = CSharpCompilation.Create("ReviewLensSubmission", [globalUsings, .. trees], _references.Value, options);
        var withAnalyzers = compilation.WithAnalyzers(_analyzers.Value, analyzerOptions);
        var all = await withAnalyzers.GetAllDiagnosticsAsync(cancellationToken);

        return trees.Select(tree => AnalyzeTree(compilation, tree, all, cancellationToken)).ToList();
    }

    /// <summary>只取這個檔案的診斷，略過缺少參考造成的診斷，並找出檔案中的宣告。</summary>
    private static CodeAnalysisResult AnalyzeTree(
        CSharpCompilation compilation, SyntaxTree tree, ImmutableArray<Diagnostic> all, CancellationToken cancellationToken)
    {
        var diagnostics = new List<CodeDiagnostic>();
        var skipped = 0;
        var model = compilation.GetSemanticModel(tree);

        foreach (var diagnostic in all.Where(d => d.Location.IsInSource && d.Location.SourceTree == tree))
        {
            if (diagnostic.Id.StartsWith("AD", StringComparison.Ordinal) || !IsReported(diagnostic))
            {
                continue;
            }

            if (MissingReferenceDiagnostics.Contains(diagnostic.Id) || IsGeneratedPartialMember(diagnostic) ||
                IsCausedByUnresolvedType(diagnostic, model, cancellationToken))
            {
                skipped++;
                continue;
            }

            var span = diagnostic.Location.GetLineSpan();
            diagnostics.Add(new CodeDiagnostic(
                diagnostic.Id,
                diagnostic.Descriptor.Title.ToString(CultureInfo.InvariantCulture),
                diagnostic.GetMessage(CultureInfo.InvariantCulture),
                ToSeverity(diagnostic.Severity),
                span.StartLinePosition.Line + 1,
                span.EndLinePosition.Line + 1,
                diagnostic.Id.StartsWith("CS", StringComparison.Ordinal) ? "Compiler" : diagnostic.Descriptor.Category,
                ReviewLensRules.GuidelinePaths.GetValueOrDefault(diagnostic.Id, []),
                diagnostic.Properties.GetValueOrDefault(ReviewLensRules.SuggestionProperty)));
        }

        // 測試類別中不回報 CA2007：ConfigureAwait 主要針對類別庫，測試由測試框架執行，
        // xUnit 也建議測試方法不要呼叫 ConfigureAwait(false)（xUnit1030）。
        var testLines = TestClassLines(tree.GetRoot(cancellationToken));
        diagnostics.RemoveAll(d => d.Id == "CA2007" && testLines.Any(range => range.Start <= d.StartLine && d.EndLine <= range.End));

        // 注入類漏洞的那一行不建議改用字串插值（RL2007）：插值一樣會把外部輸入直接放進 SQL、路徑或命令，應改用參數化或驗證輸入。
        diagnostics.RemoveAll(d => d.Id == ReviewLensRules.StringInterpolation.Id &&
            diagnostics.Any(i => InjectionRules.Contains(i.Id) && i.StartLine <= d.EndLine && d.StartLine <= i.EndLine));

        return new CodeAnalysisResult(
            diagnostics.OrderBy(d => d.StartLine).ThenBy(d => d.Id, StringComparer.Ordinal).ToList(),
            skipped,
            FindDeclarations(tree.GetRoot(cancellationToken)));
    }

    /// <summary>型別、介面、列舉、方法、事件、屬性、欄位與參數的宣告（名稱與所在行），供驗證 AI 對名稱的說法。</summary>
    internal static IReadOnlyList<CodeDeclaration> FindDeclarations(SyntaxNode root) =>
        root.DescendantNodes()
            .SelectMany(node => node switch
            {
                EnumDeclarationSyntax e => [new CodeDeclaration(
                    e.Identifier.ValueText, DeclarationKind.Enum, LineOf(e.Identifier),
                    e.AttributeLists.SelectMany(l => l.Attributes).Any(a => AttributeName(a.Name) == "Flags"))],
                BaseTypeDeclarationSyntax t => TypeDeclarations(t, t is InterfaceDeclarationSyntax ? DeclarationKind.Interface : DeclarationKind.Type),
                DelegateDeclarationSyntax d => [new CodeDeclaration(d.Identifier.ValueText, DeclarationKind.Type, LineOf(d.Identifier))],
                MethodDeclarationSyntax m => [new CodeDeclaration(
                    m.Identifier.ValueText, DeclarationKind.Method, LineOf(m.Identifier), IsControllerAction: IsControllerAction(m),
                    RequiresAuthorization: IsControllerAction(m) && AuthorizationAnalyzer.RequiresAuthorization(m), IsOverride: IsInheritedName(m),
                    IsTestMethod: TestMethods.IsTestMethod(m), IsTestHelper: IsTestHelper(m), IsEventHandler: IsEventHandler(m))],
                LocalFunctionStatementSyntax f => [new CodeDeclaration(f.Identifier.ValueText, DeclarationKind.Method, LineOf(f.Identifier))],
                FieldDeclarationSyntax fd => fd.Declaration.Variables
                    .Select(v => new CodeDeclaration(v.Identifier.ValueText, DeclarationKind.Field, LineOf(v.Identifier), TypeName: TypeNameOf(fd.Declaration.Type))).ToArray(),
                EventFieldDeclarationSyntax ef => ef.Declaration.Variables
                    .Select(v => new CodeDeclaration(v.Identifier.ValueText, DeclarationKind.Event, LineOf(v.Identifier))).ToArray(),
                EventDeclarationSyntax ev => [new CodeDeclaration(ev.Identifier.ValueText, DeclarationKind.Event, LineOf(ev.Identifier))],
                PropertyDeclarationSyntax pr => [new CodeDeclaration(
                    pr.Identifier.ValueText, DeclarationKind.Property, LineOf(pr.Identifier), TypeName: TypeNameOf(pr.Type))],
                ParameterSyntax p when !p.Identifier.IsMissing => [new CodeDeclaration(
                    p.Identifier.ValueText, DeclarationKind.Parameter, LineOf(p.Identifier), TypeName: TypeNameOf(p.Type),
                    IsOverride: p.Parent?.Parent is MethodDeclarationSyntax owner && IsInheritedName(owner),
                    IsLambdaParameter: p.Parent is SimpleLambdaExpressionSyntax || p.Parent?.Parent is AnonymousFunctionExpressionSyntax)],
                _ => Array.Empty<CodeDeclaration>(),
            })
            .ToList();

    /// <summary>含有測試方法（見 <see cref="TestMethods"/>）的類別所在的行範圍。</summary>
    private static List<(int Start, int End)> TestClassLines(SyntaxNode root) =>
        [.. root.DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Where(c => c.Members.OfType<MethodDeclarationSyntax>().Any(TestMethods.IsTestMethod))
            .Select(c => c.GetLocation().GetLineSpan())
            .Select(span => (span.StartLinePosition.Line + 1, span.EndLinePosition.Line + 1))];

    /// <summary>測試類別（含有測試方法的類別，或位於其中的巢狀類別）中非 public、本身不是測試方法的方法。</summary>
    private static bool IsTestHelper(MethodDeclarationSyntax method) =>
        !method.Modifiers.Any(SyntaxKind.PublicKeyword) && !TestMethods.IsTestMethod(method) &&
        method.Ancestors().OfType<ClassDeclarationSyntax>().Any(c => c.Members.OfType<MethodDeclarationSyntax>().Any(TestMethods.IsTestMethod));

    /// <summary>
    /// 事件處理常式：兩個參數，第一個是 object（sender），第二個的型別以 EventArgs 結尾。
    /// 名稱依事件處理常式的慣例（OnImportClicked、SaveButton_Click），由事件決定，不是描述動作的動詞片語。
    /// </summary>
    private static bool IsEventHandler(MethodDeclarationSyntax method) =>
        method.ParameterList.Parameters is [var sender, var args] &&
        sender.Type is PredefinedTypeSyntax { Keyword.RawKind: (int)SyntaxKind.ObjectKeyword } or NullableTypeSyntax { ElementType: PredefinedTypeSyntax { Keyword.RawKind: (int)SyntaxKind.ObjectKeyword } } &&
        args.Type is { } argsType && TypeNameOf(argsType) is { } argsName && argsName.EndsWith("EventArgs", StringComparison.Ordinal);

    /// <summary>名稱由基底型別或框架決定的方法：override、明確介面實作，以及程式進入點 static Main。</summary>
    private static bool IsInheritedName(MethodDeclarationSyntax method) =>
        method.Modifiers.Any(SyntaxKind.OverrideKeyword) || method.ExplicitInterfaceSpecifier is not null ||
        (method.Identifier.ValueText == "Main" && method.Modifiers.Any(SyntaxKind.StaticKeyword));

    /// <summary>Controller 的 action：所在類別是 Controller，方法為 public、非 static，且沒有 [NonAction]。</summary>
    private static bool IsControllerAction(MethodDeclarationSyntax method) =>
        method.Parent is ClassDeclarationSyntax type && RoslynGuidelineQueryBuilder.IsController(type) &&
        method.Modifiers.Any(SyntaxKind.PublicKeyword) && !method.Modifiers.Any(SyntaxKind.StaticKeyword) &&
        !method.AttributeLists.SelectMany(l => l.Attributes).Any(a => AttributeName(a.Name) == "NonAction");

    /// <summary>型別或介面的宣告：每個基底各一筆，沒有基底時一筆（TypeName 為 null）。</summary>
    private static CodeDeclaration[] TypeDeclarations(BaseTypeDeclarationSyntax t, DeclarationKind kind)
    {
        var requiresAuthorization = t is ClassDeclarationSyntax c && RoslynGuidelineQueryBuilder.IsController(c) && AuthorizationAnalyzer.RequiresAuthorization(c);
        return t.BaseList is { Types.Count: > 0 } baseList
            ? baseList.Types.Select(b => new CodeDeclaration(
                t.Identifier.ValueText, kind, LineOf(t.Identifier), TypeName: TypeNameOf(b.Type), RequiresAuthorization: requiresAuthorization)).ToArray()
            : [new CodeDeclaration(t.Identifier.ValueText, kind, LineOf(t.Identifier), RequiresAuthorization: requiresAuthorization)];
    }

    /// <summary>型別的簡單名稱：去掉陣列、可為 null、命名空間與泛型參數（byte[] → byte、List&lt;int&gt; → List）。</summary>
    private static string? TypeNameOf(TypeSyntax? type) => type switch
    {
        ArrayTypeSyntax a => TypeNameOf(a.ElementType),
        NullableTypeSyntax n => TypeNameOf(n.ElementType),
        QualifiedNameSyntax q => TypeNameOf(q.Right),
        AliasQualifiedNameSyntax a => TypeNameOf(a.Name),
        SimpleNameSyntax s => s.Identifier.ValueText,
        PredefinedTypeSyntax p => p.Keyword.ValueText,
        _ => null,
    };

    private static int LineOf(SyntaxToken token) => token.GetLocation().GetLineSpan().StartLinePosition.Line + 1;

    /// <summary>
    /// 編譯器錯誤是型別無法解析的連帶結果：錯誤位置的運算式、宣告或其所在型別，用到了無法解析的型別
    /// （例如繼承自其他檔案的 BaseEntity 後存取 Id、EF Core 的 HasConversion 因為型別不明而無法選擇多載）。
    /// 單檔分析看不到其他檔案，這些錯誤在完整專案中不會出現，略過並計數。
    /// </summary>
    private static bool IsCausedByUnresolvedType(Diagnostic diagnostic, SemanticModel model, CancellationToken cancellationToken)
    {
        if (diagnostic.Severity != DiagnosticSeverity.Error || !diagnostic.Id.StartsWith("CS", StringComparison.Ordinal) ||
            diagnostic.Location.SourceTree is not { } tree)
        {
            return false;
        }

        var node = tree.GetRoot(cancellationToken).FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);
        if (diagnostic.Id == "CS0122" && IsInaccessibleFrameworkType(node, model, cancellationToken))
        {
            return true;
        }

        // 只看錯誤所在的陳述式或成員（不擴大到整個型別，否則繼承未知基底的類別中所有錯誤都會被略過）。
        var scope = node.AncestorsAndSelf().FirstOrDefault(n =>
            n is StatementSyntax or ArgumentSyntax or ConstructorInitializerSyntax or (MemberDeclarationSyntax and not BaseTypeDeclarationSyntax)) ?? node;
        List<SyntaxNode> scopes = [scope];

        // 引數無法轉換：其他引數或被呼叫的對象型別不明時，編譯器會改選其他多載（例如 new Claim(未知.Subject, "x")
        // 選到 Claim(BinaryReader, ClaimsIdentity?)），錯誤落在型別已知的引數上。改看整個呼叫。
        if (ArgumentConversionErrors.Contains(diagnostic.Id) && scope is ArgumentSyntax { Parent: BaseArgumentListSyntax { Parent: { } call } })
        {
            scopes.Add(call);
        }

        // 使用未指派的區域變數：變數在條件中宣告（out var、模式比對），條件用到不明型別時，編譯器無法判斷是否已指派。
        if (diagnostic.Id == "CS0165" && model.GetSymbolInfo(node, cancellationToken).Symbol is ILocalSymbol local)
        {
            scopes.AddRange(local.DeclaringSyntaxReferences
                .Select(r => r.GetSyntax(cancellationToken))
                .Select(declaration => declaration.AncestorsAndSelf().FirstOrDefault(n => n is StatementSyntax) ?? declaration));
        }

        return scopes.SelectMany(s => s.DescendantNodesAndSelf()).OfType<ExpressionSyntax>().Any(expression =>
            IsUnresolved(model.GetTypeInfo(expression, cancellationToken).Type) ||
            IsUnresolved(model.GetSymbolInfo(expression, cancellationToken).Symbol?.ContainingType) ||
            model.GetSymbolInfo(expression, cancellationToken).CandidateSymbols.Any(c => IsUnresolved(c.ContainingType)));
    }

    /// <summary>引數型別與參數不符的錯誤（CS1503 無法轉換、CS1620 ref/out 不符）。</summary>
    private static readonly IReadOnlySet<string> ArgumentConversionErrors = new HashSet<string>(StringComparer.Ordinal) { "CS1503", "CS1620" };

    /// <summary>
    /// 無法存取的是參考元件中的 internal 型別：專案在其他檔案（或套件）有同名的型別，單檔分析看不到，
    /// 名稱因此解析到框架內部的型別（例如 TokenType）。完整專案中不會出現。
    /// </summary>
    private static bool IsInaccessibleFrameworkType(SyntaxNode node, SemanticModel model, CancellationToken cancellationToken) =>
        node.DescendantNodesAndSelf().OfType<SimpleNameSyntax>().Any(name =>
            model.GetSymbolInfo(name, cancellationToken) is { CandidateReason: CandidateReason.Inaccessible } info &&
            info.CandidateSymbols.Any(c => c is INamedTypeSymbol && c.Locations.All(l => l.IsInMetadata)));

    /// <summary>型別本身、型別參數、陣列元素或基底型別鏈中，有無法解析的型別。</summary>
    private static bool IsUnresolved(ITypeSymbol? type, int depth = 0)
    {
        if (type is null || depth > 8)
        {
            return false;
        }

        return type.TypeKind == TypeKind.Error ||
               type is IArrayTypeSymbol array && IsUnresolved(array.ElementType, depth + 1) ||
               type is INamedTypeSymbol named && (named.TypeArguments.Any(t => IsUnresolved(t, depth + 1)) ||
                                                 named.Interfaces.Any(i => i.TypeKind == TypeKind.Error)) ||
               IsUnresolved(type.BaseType, depth + 1);
    }

    /// <summary>缺少實作的 partial 方法／屬性帶有 Source Generator 的屬性（例如 [GeneratedRegex]）。</summary>
    private static bool IsGeneratedPartialMember(Diagnostic diagnostic)
    {
        if (!MissingPartialImplementation.Contains(diagnostic.Id) || diagnostic.Location.SourceTree is not { } tree)
        {
            return false;
        }

        var member = tree.GetRoot().FindNode(diagnostic.Location.SourceSpan).FirstAncestorOrSelf<MemberDeclarationSyntax>();
        return member?.AttributeLists.SelectMany(l => l.Attributes).Any(a => SourceGeneratorAttributes.Contains(AttributeName(a.Name))) == true;
    }

    private static string AttributeName(NameSyntax name)
    {
        var simple = name switch
        {
            QualifiedNameSyntax q => q.Right.Identifier.ValueText,
            AliasQualifiedNameSyntax a => a.Name.Identifier.ValueText,
            SimpleNameSyntax s => s.Identifier.ValueText,
            _ => name.ToString(),
        };

        return simple.EndsWith("Attribute", StringComparison.Ordinal) ? simple[..^"Attribute".Length] : simple;
    }

    /// <summary>
    /// 回報 Warning 以上的診斷、明確啟用的規則（例如列為 Info 的 CA2007），以及所有 ReviewLens 自訂規則（RL1006 為 Info）。
    /// Hidden 一律不回報（.editorconfig 設為 silent 的規則）。
    /// </summary>
    private static bool IsReported(Diagnostic diagnostic) =>
        diagnostic.Severity != DiagnosticSeverity.Hidden &&
        (diagnostic.Severity >= DiagnosticSeverity.Warning || EnabledRules.ContainsKey(diagnostic.Id) || ReviewLensRules.GuidelinePaths.ContainsKey(diagnostic.Id));

    private static DomainSeverity ToSeverity(DiagnosticSeverity severity) => severity switch
    {
        DiagnosticSeverity.Error => DomainSeverity.Error,
        DiagnosticSeverity.Warning => DomainSeverity.Warning,
        _ => DomainSeverity.Info,
    };

    /// <summary>使用目前執行環境的 .NET 參考元件（含 ASP.NET Core 共用架構），讓常見的 BCL 型別可以解析。</summary>
    private static ImmutableArray<MetadataReference> LoadReferences() =>
        [
            .. ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? string.Empty)
                .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
                .Where(path => Path.GetFileName(path) is var name &&
                               (name.StartsWith("System.", StringComparison.Ordinal) ||
                                name.StartsWith("Microsoft.", StringComparison.Ordinal) ||
                                name is "netstandard.dll" or "mscorlib.dll"))
                .Select(path => MetadataReference.CreateFromFile(path)),
        ];

    private static IEnumerable<DiagnosticAnalyzer> LoadNetAnalyzers(string directory)
    {
        if (!Directory.Exists(directory))
        {
            throw new DirectoryNotFoundException($"找不到分析器目錄：{directory}");
        }

        // 先載入共用的 Microsoft.CodeAnalysis.NetAnalyzers.dll，C# 專用的分析器相依於它。
        foreach (var path in Directory.GetFiles(directory, "*.dll").OrderBy(p => p.Contains("CSharp", StringComparison.Ordinal)))
        {
            foreach (var type in LoadableTypes(Assembly.LoadFrom(path)))
            {
                if (!type.IsAbstract && typeof(DiagnosticAnalyzer).IsAssignableFrom(type) &&
                    type.GetCustomAttribute<DiagnosticAnalyzerAttribute>() is { } attribute &&
                    attribute.Languages.Contains(LanguageNames.CSharp))
                {
                    yield return (DiagnosticAnalyzer)Activator.CreateInstance(type)!;
                }
            }
        }
    }

    /// <summary>分析器元件也包含 Code Fix（相依於未參考的 Workspaces），只取可以載入的型別。</summary>
    private static IEnumerable<Type> LoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.OfType<Type>();
        }
    }
}
