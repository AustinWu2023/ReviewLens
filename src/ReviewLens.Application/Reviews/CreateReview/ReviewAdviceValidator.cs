using System.Text.RegularExpressions;
using ReviewLens.Domain.Reviews;
using DomainEvidence = ReviewLens.Domain.Reviews.EvidenceLevel;
using DomainSeverity = ReviewLens.Domain.Reviews.FindingSeverity;

namespace ReviewLens.Application.Reviews.CreateReview;

/// <summary>
/// 驗證 LLM 回應後才放進 Review（計畫書 9 步驟 8～9）：
/// <list type="bullet">
/// <item>行號必須在程式碼範圍內，否則捨棄。</item>
/// <item>引用的文件代號必須是實際提供的片段；不存在的代號視為捏造，不採用。</item>
/// <item>引用的片段與建議內容的相似度必須達到 <see cref="CitationVerifier.RelevanceThreshold"/>，否則不採用。</item>
/// <item>有有效引用的建議為 GuidelineSupported，沒有的為 NeedsHumanReview。</item>
/// <item>AI 建議最高只到 Warning（官方建議不等於編譯錯誤）。</item>
/// <item>與 Roslyn 診斷重複的建議捨棄：行號與 Roslyn 診斷重疊（該行已由 Roslyn 確認）或訊息相同。</item>
/// <item>命名大小寫（PascalCase、camelCase 等）由 RL1001～RL1006 確定性檢查：AI 提出的大小寫問題沒有與 Roslyn 診斷重疊，
/// 代表識別碼已通過規則，視為錯誤說法而捨棄。只限大小寫；縮寫、動詞、複數、前置詞等需要語意判斷的命名問題仍由 AI 提出。</item>
/// <item>AI 對宣告名稱的說法若與名稱本身矛盾（例如名稱已經是複數，卻說 [Flags] 列舉應使用複數；名稱已經以 Async、Attribute、
/// EventArgs、Exception 結尾，卻說缺少這個尾碼；事件名稱已用過去式，卻說不是動詞；說 value 這類慣用參數名稱太通用；說 string message 依型別命名），
/// 由 Roslyn 的宣告資訊判定為錯誤說法而捨棄。</item>
/// <item>說法把名稱的種類講錯（例如說「類別名稱」，但點名的 CountWords 其實是方法），由 Roslyn 的宣告資訊判定為錯誤說法而捨棄。</item>
/// <item>說類別名稱是動詞，但名稱是同時可當名詞的單字（例如 Download、Export、Report）。</item>
/// <item>說名稱使用了縮寫，但提到的縮寫都是廣為接受的（例如 Html、Xml、Id），視為錯誤說法而捨棄（設計指南只禁止不普遍的縮寫）。</item>
/// <item>說名稱使用了縮寫，卻提不出完整拼法（例如說 'Token'、'Captcha' 是縮寫，建議中沒有依序包含這些字母的更長單字），視為錯誤說法而捨棄。</item>
/// <item>程式碼已是安全寫法卻說違規的固定誤讀（沒有同步等待 Task 卻說應改為非同步、EF Core 的 FromSql／ExecuteSql 插值字串被說成 SQL 注入、
/// 只透過 Interlocked 更新的 static 計數被說成全域狀態、平行迴圈被說成應改用 LINQ、平行迴圈只做執行緒安全的寫入卻被說成寫入共用狀態、
/// 以 lock 保護執行個體資料被說成違反「不預設執行緒安全」、同步的 void 方法被說成只有事件處理常式能回傳 void、
/// 注入的 DbContext 被說成沒有處置），由程式碼判定為錯誤說法而捨棄（見 ReviewAdviceValidator.SafeCode.cs）。</item>
/// <item>附有規範原文（<see cref="AdvisedFinding.Quote"/>）的問題，原文必須出現在引用的官方片段中（容許 Markdown 連結與標點的差異），否則捨棄。</item>
/// <item>同一個問題被不同的規範片段各回報一次時合併為一項，引用一併保留（見 ReviewAdviceValidator.Duplicates.cs）。</item>
/// </list>
/// </summary>
public static partial class ReviewAdviceValidator
{
    /// <summary>規範原文與片段比對時，原文的單字至少要有這個比例出現在片段中。</summary>
    public const double QuoteWordCoverage = 0.8;

    /// <summary>規範原文至少要有幾個單字，避免只引用一兩個字就通過。</summary>
    public const int MinQuoteWords = 4;

    public const int MaxFindings = 10;
    public const int MaxCategoryLength = 50;
    public const int MaxMessageLength = 1000;
    public const int MaxSuggestionLength = 2000;
    public const string DefaultCategory = "AI 建議";

    /// <summary>判斷 AI 問題是否在談命名大小寫的用語（比對時不分大小寫）。</summary>
    private static readonly string[] CasingTerms =
    [
        "pascalcase", "pascal case", "pascal casing", "camelcase", "camel case", "camel casing",
        "駝峰", "駝式", "駱駝式", "帕斯卡", "大小寫", "大寫開頭", "小寫開頭", "首字母大寫", "首字母小寫", "首字大寫", "首字小寫",
    ];

    /// <summary>名稱應以基底型別或 Async 作為尾碼的情況（設計指南 Names of Common Types、TAP 命名慣例）。</summary>
    private static readonly (string Suffix, DeclarationKind Kind)[] RequiredSuffixes =
    [
        ("Async", DeclarationKind.Method), ("Attribute", DeclarationKind.Type), ("EventArgs", DeclarationKind.Type), ("Exception", DeclarationKind.Type),
        ("Stream", DeclarationKind.Type), ("Collection", DeclarationKind.Type), ("Dictionary", DeclarationKind.Type),
    ];

    private static readonly string[] SuffixTerms = ["尾碼", "後綴", "字尾", "結尾", "suffix"];

    public static ValidatedAdvice Validate(
        ReviewAdvice advice,
        ReviewAdviceRequest request,
        IReadOnlyList<ReviewFinding> roslynFindings,
        IReadOnlyDictionary<(int Finding, string Label), double> citationScores,
        IReadOnlyList<CodeDeclaration>? declarations = null)
    {
        declarations ??= [];
        var codeLines = request.Code.ReplaceLineEndings("\n").Split('\n');
        var lineCount = codeLines.Length;
        var evidence = request.Evidence.ToDictionary(e => e.Label, StringComparer.OrdinalIgnoreCase);
        var diagnostics = request.Diagnostics.ToDictionary(d => d.Label, StringComparer.OrdinalIgnoreCase);

        var suggestions = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var suggestion in advice.DiagnosticSuggestions)
        {
            if (diagnostics.ContainsKey(suggestion.DiagnosticLabel.Trim()) && Clean(suggestion.Suggestion, MaxSuggestionLength) is { } text)
            {
                suggestions.TryAdd(diagnostics[suggestion.DiagnosticLabel.Trim()].Label, text);
            }
        }

        var accepted = new List<AcceptedFinding>();
        var rejectionDetails = new List<ReviewAdviceRejection>();
        int invalidLines = 0, invalidEvidence = 0, irrelevantEvidence = 0, duplicates = 0, namingCasing = 0, invalidQuotes = 0, compliantNames = 0;

        foreach (var (item, index) in advice.Findings.Take(MaxFindings).Select((f, i) => (f, i)))
        {
            var message = Clean(item.Message, MaxMessageLength);
            if (message is null)
            {
                rejectionDetails.Add(ToRejection(item, index, "InvalidMessage"));
                continue;
            }

            if (item.StartLine < 1 || item.EndLine < item.StartLine || item.EndLine > lineCount)
            {
                invalidLines++;
                rejectionDetails.Add(ToRejection(item, index, "InvalidLines"));
                continue;
            }

            var citedDocuments = item.EvidenceLabels
                .Select(l => l.Trim())
                .Where(evidence.ContainsKey)
                .Select(l => evidence[l].Hit.SourceUrl)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (DuplicatesRoslyn(item, message, roslynFindings, citedDocuments) || RestatesRoslynConvention(message))
            {
                duplicates++;
                rejectionDetails.Add(ToRejection(item, index, "DuplicateRoslyn"));
                continue;
            }

            if (IsAboutNamingCasing(item, message))
            {
                namingCasing++;
                rejectionDetails.Add(ToRejection(item, index, "NamingCasingAlreadyValidated"));
                continue;
            }

            if (ContradictsDeclaration(item, message, declarations) || MisstatesDeclarationKind(message, item, declarations) || OnlyFlagsAcceptedAcronyms(item, message) ||
                ClaimsAbbreviationWithoutExpansion(item, message) ||
                AsksForMoreSpecificThanStandardException(item, message, codeLines) || ClaimsGeneralCatchThatRethrows(item, message, codeLines) ||
                ClaimsSynchronousCodeShouldBeAsync(item, message, codeLines) || ClaimsSqlInjectionOnParameterizedEfSql(item, message, codeLines) ||
                ClaimsStaticStateThatUsesInterlocked(item, message, codeLines) || ClaimsLinqInsteadOfParallelLoop(item, message, codeLines) ||
                ClaimsSharedWriteInSafeParallelLoop(item, message, codeLines) || ClaimsLockedInstanceDataViolatesDefault(item, message, codeLines) ||
                ClaimsVoidReturnOnSynchronousMethod(item, message, codeLines) || ClaimsInjectedDbContextNotDisposed(item, message, codeLines) ||
                ClaimsStatelessOverloadAlreadyUsed(item, message, codeLines) || ClaimsUnsynchronizedStateThatIsNeverWritten(item, message, codeLines) ||
                ClaimsStampedeOnCheapCacheFactory(item, message, codeLines) || ClaimsStaticStateThatIsImmutable(item, message, codeLines) ||
                ClaimsExternalInputKeyInSizeLimitedCache(item, message, codeLines) || ClaimsSharedCacheOnOwnMemoryCache(item, message, codeLines))
            {
                compliantNames++;
                rejectionDetails.Add(ToRejection(item, index, "ContradictsDeclaration"));
                continue;
            }

            var labels = item.EvidenceLabels.Select(l => l.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var existing = labels.Where(evidence.ContainsKey).Select(l => evidence[l]).ToList();

            if (item.Quote is not null && !existing.Any(e => QuoteAppearsIn(item.Quote, e.Hit.Content)))
            {
                invalidQuotes++;
                rejectionDetails.Add(ToRejection(item, index, "InvalidQuote"));
                continue;
            }

            invalidEvidence += labels.Count - existing.Count;

            var relevant = existing
                .Where(e => citationScores.TryGetValue((index, e.Label), out var score) && score >= CitationVerifier.RelevanceThreshold)
                .ToList();
            irrelevantEvidence += existing.Count - relevant.Count;

            var references = relevant.Select(e => GuidelineReferenceFinder.ToReference(e.Hit)).ToList();

            accepted.Add(new AcceptedFinding(item, index, new ReviewFinding(
                new LineRange(item.StartLine, item.EndLine),
                ToSeverity(item.Severity),
                Clean(item.Category, MaxCategoryLength) ?? DefaultCategory,
                message,
                Clean(item.Suggestion, MaxSuggestionLength),
                diagnosticId: null,
                references.Count > 0 ? DomainEvidence.GuidelineSupported : DomainEvidence.NeedsHumanReview,
                references), SubjectsOf(item, message)));
        }

        var merged = MergeDuplicateFindings(accepted, rejectionDetails);

        return new ValidatedAdvice(suggestions,
            [.. accepted.Select(a => a.Finding)],
            new AdviceRejections(invalidLines, invalidEvidence, irrelevantEvidence, duplicates, namingCasing, invalidQuotes, compliantNames, merged),
            rejectionDetails);
    }

    private static ReviewAdviceRejection ToRejection(AdvisedFinding item, int index, string reason) => new(
        index,
        reason,
        item.StartLine,
        item.EndLine,
        Clean(item.Identifier, 200),
        Clean(item.Category, MaxCategoryLength),
        item.EvidenceLabels.Select(l => l.Trim()).Where(l => l.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList());

    /// <summary>AI 建議最高 Warning；無法辨識的嚴重程度視為 Info。</summary>
    public static DomainSeverity ToSeverity(string severity) => severity.Trim().ToLowerInvariant() switch
    {
        "error" or "warning" => DomainSeverity.Warning,
        _ => DomainSeverity.Info,
    };

    /// <summary>
    /// 視為重複 Roslyn 診斷：訊息與診斷訊息相同、互相包含；或行號與 Roslyn 診斷重疊（小模型常把診斷換句話說再提一次，該行已由 Roslyn 確認）。
    /// 例外：同一行的 Roslyn 診斷只是 Info 等級的風格問題，而 AI 引用的官方文件與它完全不同時，是另一個問題，不視為重複
    /// （例如 AI 依 Secure Data Access 指出 SQL Injection，同一行的 RL2003 只是 var 的寫法）。
    /// Warning 以上的診斷（例如 CA2100、CA1031）同一行的 AI 問題通常是在重述它；任一邊沒有引用時無法判斷，也都視為重複。
    /// </summary>
    internal static bool DuplicatesRoslyn(
        AdvisedFinding item, string message, IReadOnlyList<ReviewFinding> roslynFindings, IReadOnlySet<string> citedDocuments) =>
        roslynFindings.Any(r =>
            message.Contains(r.Message, StringComparison.OrdinalIgnoreCase) ||
            r.Message.Contains(message, StringComparison.OrdinalIgnoreCase) ||
            (r.Lines.Start <= item.EndLine && item.StartLine <= r.Lines.End && !CitesOtherDocuments(citedDocuments, r)));

    /// <summary>
    /// 說法屬於 Roslyn 規則確定性檢查的慣例：ConfigureAwait（CA2007）、var 與明確型別（RL2003、RL2004）、
    /// 註解放在單獨一行（RL2010）、語言關鍵字（RL2001）、一行只宣告一個變數（RL2009）。
    /// 這些規則是否回報已由 Roslyn 決定；Roslyn 沒有回報（例如型別無法解析而不確定）時，模型補上的說法同樣無法確認，不採用。
    /// 只看訊息本身：ConfigureAwait 的說法提到阻塞等待（.Result、.Wait()）時是另一個問題，仍會採用。
    /// </summary>
    internal static bool RestatesRoslynConvention(string message) =>
        (message.Contains("ConfigureAwait", StringComparison.OrdinalIgnoreCase) && !ContainsAny(message, BlockingTerms)) ||
        ContainsAny(message, ExplicitTypeTerms) ||
        (ContainsAny(message, "註解", "comment") && ContainsAny(message, SeparateLineTerms)) ||
        ContainsAny(message, "語言關鍵字", "language keyword") ||
        ContainsAny(message, "一行只", "每行只", "one declaration per line");

    private static readonly string[] BlockingTerms = ["阻塞", ".Result", ".Wait", "同步等待", "block"];

    private static readonly string[] ExplicitTypeTerms =
        ["明確型別", "明確的型別", "明確類型", "型別不明確", "無法從右側", "explicit type", "隱含型別", "implicitly typed", "implicit typing", "from the right side"];

    private static readonly string[] SeparateLineTerms = ["單獨", "獨立", "末尾", "行尾", "separate line", "end of a line", "end of the line"];

    private static bool CitesOtherDocuments(IReadOnlySet<string> citedDocuments, ReviewFinding roslynFinding) =>
        roslynFinding.Severity == DomainSeverity.Info && citedDocuments.Count > 0 && roslynFinding.References.Count > 0 &&
        !roslynFinding.References.Any(r => citedDocuments.Contains(r.Url));

    /// <summary>
    /// 規範原文是否出現在片段中。片段是 Markdown（連結、xref、反引號），模型引用的是讀起來的文字，
    /// 因此以單字比對：原文至少 <see cref="MinQuoteWords"/> 個單字，且 <see cref="QuoteWordCoverage"/> 以上出現在片段中。
    /// </summary>
    public static bool QuoteAppearsIn(string quote, string content)
    {
        var quoteWords = Word().Matches(quote.ToLowerInvariant()).Select(m => m.Value).ToList();
        if (quoteWords.Count < MinQuoteWords)
        {
            return false;
        }

        var contentWords = Word().Matches(content.ToLowerInvariant()).Select(m => m.Value).ToHashSet(StringComparer.Ordinal);
        return quoteWords.Count(contentWords.Contains) >= quoteWords.Count * QuoteWordCoverage;
    }

    [GeneratedRegex("[a-z0-9]+")]
    private static partial Regex Word();

    private static bool IsAboutNamingCasing(AdvisedFinding item, string message)
    {
        var text = $"{item.Category} {message} {item.Suggestion}";
        return CasingTerms.Any(term => text.Contains(term, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// AI 對同一行宣告名稱的說法與名稱本身矛盾：
    /// <list type="bullet">
    /// <item>[Flags] 列舉的名稱已經是複數，卻說應使用複數；一般列舉的名稱是單數，卻說應使用單數；
    /// 沒有 [Flags] 的列舉，卻說它是位欄位、應使用複數。</item>
    /// <item>名稱已經以 Async（方法）或 Attribute、EventArgs、Exception、Stream、Collection、Dictionary（型別）結尾，卻說要加上這個尾碼；
    /// 或名稱已經有基底型別應有的尾碼，卻說沒有以基底型別的名稱結尾。</item>
    /// <item>事件名稱已使用現在式或過去式（例如 Completed、Closing），卻說不是動詞或時態不對。</item>
    /// <item>布林屬性以肯定說法命名（例如 CanSeek、IsVisible、HasItems），卻說它是動詞、不符合「屬性用名詞或形容詞」。</item>
    /// <item>說介面名稱應該用形容詞片語（例如 IConverter 是名詞）：設計指南同樣允許名詞與名詞片語，只說名稱不是形容詞不構成違規。
    /// 說名稱是動詞的不處理；「動詞轉名詞」這類說法仍是在說名詞。</item>
    /// <item>說參數名稱太通用，但提到的參數都是 .NET 慣用名稱（例如 value、item、key、options），或與檔案中的屬性同名（例如 Number = number）。</item>
    /// <item>說參數依型別而不是意義命名，但參數名稱不像它的型別（例如 string message、byte[] buffer）。</item>
    /// <item>把非布林的屬性說成布林屬性（例如 DateTime? ExpiresAt）；名稱像布林（例如 IsActive）的不處理。</item>
    /// <item>說 Controller 或 action 應加上 [Authorize]，但它已經要求授權（Controller 或 action 有 [Authorize]、且沒有 [AllowAnonymous]）；
    /// 提到角色或授權原則（Roles、Policy）的說法不處理。</item>
    /// <item>說方法或參數的名稱不好，但名稱不是作者自己取的：lambda 參數，或 override／明確介面實作的方法與其參數。</item>
    /// <item>說衍生類別應以基底名稱結尾，但只實作介面，或基底是以 Base 開頭的分層超型別（例如 BaseEntity）。</item>
    /// <item>說名稱的語序不好讀，建議的名稱只是把同一個宣告名稱的單字換順序，但原本名稱的最後一個字不像形容詞
    /// （例如 ShipmentStatus → StatusShipment）。設計指南的例子是形容詞放在名詞前（HorizontalAlignment 而非 AlignmentHorizontal），
    /// 原本以形容詞結尾的名稱（AlignmentHorizontal）不處理。</item>
    /// </list>
    /// 只在確定時捨棄：無法判斷單複數的名稱（例如 Status、Data）不處理，交給 AI 的判斷。
    /// </summary>
    internal static bool ContradictsDeclaration(AdvisedFinding item, string message, IReadOnlyList<CodeDeclaration> declarations)
    {
        var text = $"{message} {item.Suggestion}";

        // 點名的識別碼：除了說法本身，也看規範檢查回報的 identifier（模型有時只寫「方法名稱應為動詞」而沒有寫出名稱）。
        var named = $"{text} {item.Identifier}";
        var onLines = declarations.Where(d => d.Line >= item.StartLine && d.Line <= item.EndLine).ToList();

        // 程式進入點：頂層陳述式的 Main 與 args 不出現在程式碼中，static Main 的名稱由執行環境決定。
        if (ContainsAny(text, NamingTerms) && (StandaloneWord(named, "args") || StandaloneWord(named, "Main")) &&
            !declarations.Any(d => d.Name is "args" or "Main" && !d.IsOverride))
        {
            return true;
        }

        if (onLines.Count == 0)
        {
            return false;
        }

        var claimsPlural = ContainsAny(text, "複數", "plural");
        var claimsSingular = ContainsAny(text, "單數", "singular");
        var claimsBitFields = ContainsAny(text, "位欄位", "位元欄位", "旗標", "bit field", "flags enum");
        if (onLines.Any(d => d.Kind == DeclarationKind.Enum && (
                (d.IsFlagsEnum && claimsPlural && !claimsSingular && IsPlural(d.Name)) ||
                (!d.IsFlagsEnum && claimsSingular && !claimsPlural && IsSingular(d.Name)) ||
                (!d.IsFlagsEnum && claimsPlural && !claimsSingular && claimsBitFields))))
        {
            return true;
        }

        if (ContainsAny(text, SuffixTerms) && RequiredSuffixes.Any(s =>
            StandaloneWord(text, s.Suffix) &&
            onLines.Any(d => d.Kind == s.Kind && d.Name.Length > s.Suffix.Length && d.Name.EndsWith(s.Suffix, StringComparison.Ordinal))))
        {
            return true;
        }

        // 設計指南「以基底類別名稱結尾」針對的是衍生自基底類別的角色（Stream、Reader）；只實作介面，
        // 或基底是以 Base 開頭、整個分層共用的超型別（例如 Device : BaseEntity）時，不採用「應以基底名稱結尾」。
        var bases = onLines.Where(d => d.Kind == DeclarationKind.Type && d.TypeName is not null).ToList();
        if (ContainsAny(text, SuffixTerms) && ContainsAny(text, BaseTypeTerms) && bases.Count > 0 &&
            bases.All(b => IsInterfaceName(b.TypeName!) || IsLayerSupertype(b.TypeName!)))
        {
            return true;
        }

        // 名稱不是作者自己取的：lambda 參數（例如 EF Core 設定的 x => x.Name），以及 override／明確介面實作的方法與其參數
        // （例如 OnModelCreating(ModelBuilder modelBuilder)）。點名時只看點名的宣告，沒點名時看這幾行的方法與參數。
        var nameable = onLines.Where(d => d.Kind is DeclarationKind.Method or DeclarationKind.Parameter).ToList();
        var namedDeclarations = nameable.Where(d => StandaloneWord(named, d.Name)).ToList();
        var claimedDeclarations = namedDeclarations.Count > 0 ? namedDeclarations : nameable;
        if (ContainsAny(text, NamingTerms) && claimedDeclarations.Count > 0 && claimedDeclarations.All(d => d.IsLambdaParameter || d.IsOverride || d.IsTestMethod))
        {
            return true;
        }

        // 型別名稱的最後一個字是名詞（例如 EnableAuthenticatorViewModel、DeleteCatalogItemResponse），整個名稱就是名詞片語。
        var types = onLines.Where(d => d.Kind == DeclarationKind.Type).ToList();
        var namedTypes = types.Where(d => StandaloneWord(named, d.Name)).ToList();
        var claimedTypes = namedTypes.Count > 0 ? namedTypes : types;
        if ((ContainsAny(text, VerbTerms) || ContainsAny(text, "名詞", "noun")) && ContainsAny(text, "類別", "型別", "類型", "class", "type") &&
            claimedTypes.Count > 0 && claimedTypes.All(d => NounHeads.Contains(LastWord(d.Name)) || NounVerbHomographs.Contains(d.Name)))
        {
            return true;
        }

        // 說型別沒有以基底型別的名稱結尾，但名稱已經有每個基底型別應有的尾碼（例如 EncryptedDataStream : MemoryStream）。
        var baseSuffixes = onLines
            .Where(d => d.Kind == DeclarationKind.Type && d.TypeName is not null)
            .Select(d => (d.Name, Base: d.TypeName!, Suffix: ExpectedSuffix(d.TypeName!)))
            .Where(b => b.Suffix is not null)
            .ToList();
        if (ContainsAny(text, SuffixTerms) && baseSuffixes.Count > 0 &&
            baseSuffixes.All(b => b.Name.Length > b.Suffix!.Length &&
                (b.Name.EndsWith(b.Suffix, StringComparison.Ordinal) || b.Name.EndsWith(b.Suffix + "s", StringComparison.Ordinal) ||
                 (AlternativeSuffixes.TryGetValue(b.Base, out var alternative) && b.Name.EndsWith(alternative, StringComparison.Ordinal)))))
        {
            return true;
        }

        if (ContainsAny(text, VerbTenseTerms) &&
            onLines.Any(d => d.Kind == DeclarationKind.Event && IsTensedEventName(d.Name) && StandaloneWord(named, d.Name)))
        {
            return true;
        }

        // 設計指南：布林屬性用肯定說法（例如 CanSeek），不適用一般屬性「名詞或形容詞」的要求。
        // 說它是動詞、或說它不是名詞／形容詞（例如「IsVisible 是肯定句式的片語，而非名詞」）都不採用；提到「否定」的說法交給 AI 判斷。
        if ((ContainsAny(text, VerbTenseTerms) || ContainsAny(text, PartOfSpeechTerms)) && !ContainsAny(text, NegationTerms) &&
            onLines.Any(d => d.Kind == DeclarationKind.Property && d.TypeName is ("bool" or "Boolean") &&
                IsAffirmativePhrase(d.Name) && StandaloneWord(named, d.Name)))
        {
            return true;
        }

        // ASP.NET Core：Controller 的 action 名稱對應路由與 View，官方文件與範本以 Index、Details、Edit 命名；不採用「方法應為動詞」的說法。
        if (ContainsAny(text, VerbTerms) &&
            onLines.Any(d => d.Kind == DeclarationKind.Method && d.IsControllerAction && StandaloneWord(named, d.Name)))
        {
            return true;
        }

        // 測試類別中的非 public 輔助方法（例如建立測試資料的 User(...)、At("08:00")）只給同一個測試類別使用，
        // 以名詞命名讓測試讀起來像描述情境；不採用「方法應為動詞」的說法（同 PR #60 對測試方法的處理）。
        var methods = onLines.Where(d => d.Kind == DeclarationKind.Method).ToList();
        var namedMethods = methods.Where(d => StandaloneWord(named, d.Name)).ToList();
        var claimedMethods = namedMethods.Count > 0 ? namedMethods : methods;
        // 事件處理常式（object sender, XxxEventArgs e）依事件命名（OnImportClicked、SaveButton_Click），同樣不採用。
        if (ContainsAny(text, VerbTerms) && claimedMethods.Count > 0 && claimedMethods.All(d => d.IsTestHelper || d.IsEventHandler))
        {
            return true;
        }

        // 說「布林屬性」，但點名的屬性（沒有點名時為這幾行的屬性）都不是 bool。
        var properties = onLines.Where(d => d.Kind == DeclarationKind.Property).ToList();
        var namedProperties = properties.Where(d => StandaloneWord(named, d.Name)).ToList();
        var claimedProperties = namedProperties.Count > 0 ? namedProperties : properties;
        if (ContainsAny(text, BooleanPropertyTerms) && claimedProperties.Count > 0 &&
            claimedProperties.All(d => d.TypeName is not ("bool" or "Boolean") && !IsAffirmativePhrase(d.Name)))
        {
            return true;
        }

        // 說要加上 [Authorize]，但點名的 Controller／action（沒有點名時為這幾行的）都已經要求授權。
        var secured = onLines.Where(d => d.IsControllerAction || d.RequiresAuthorization).ToList();
        var namedSecured = secured.Where(d => StandaloneWord(named, d.Name)).ToList();
        var claimedSecured = namedSecured.Count > 0 ? namedSecured : secured;
        if (StandaloneWord(text, "Authorize") && !ContainsAny(text, AuthorizationPolicyTerms) && claimedSecured.Count > 0 &&
            claimedSecured.All(d => d.RequiresAuthorization))
        {
            return true;
        }

        // 設計指南：介面用形容詞片語，「或偶爾用名詞或名詞片語」；名詞形式的介面名稱（例如 IConverter）沒有違反規範。
        if (ContainsAny(text, AdjectiveTerms) && !ContainsAny(WithoutNominalizedVerbs(text), VerbTerms) &&
            onLines.Any(d => d.Kind == DeclarationKind.Interface && StandaloneWord(named, d.Name)))
        {
            return true;
        }

        // 設計指南：易讀性優先，形容詞放在名詞前（HorizontalAlignment）；名詞接名詞（ShipmentStatus）換順序不會更好讀。
        if (ContainsAny(text, WordOrderTerms) &&
            onLines.Any(d => SuggestsReorderedName(text, d.Name) && !IsAdjectiveLike(LastWord(d.Name))))
        {
            return true;
        }

        var parameters = onLines.Where(d => d.Kind == DeclarationKind.Parameter && StandaloneWord(named, d.Name)).ToList();
        // 設計指南 Constructor Design：建構子參數只用來設定屬性時，參數與屬性使用相同的名稱（例如 Number = number）。
        // 名稱就是有意義的型別名稱（例如 CreateUserRequest request），型別已說明用途，也不算「太通用」。
        if (ContainsAny(text, GenericNameTerms) && parameters.Count > 0 &&
            parameters.All(d => ConventionalParameterNames.Contains(d.Name) || NamesProperty(d.Name, declarations) ||
                (d.TypeName is { } parameterType && IsNamedAfterDomainType(d.Name, parameterType))))
        {
            return true;
        }

        // 說欄位「以型別命名」，但這幾行的欄位名稱（去掉 _、s_、m_ 前置詞）就是有意義的型別名稱，
        // 例如 primary constructor 注入的 private readonly IRedisCacheClient _redisCacheClient。
        var fields = onLines.Where(d => d.Kind == DeclarationKind.Field).ToList();
        if (ContainsAny(text, FieldTerms) && ContainsAny(text, MeaningTerms) && ContainsAny(text, TypeTerms) && fields.Count > 0 &&
            fields.All(d => d.TypeName is { } fieldType && IsNamedAfterDomainType(WithoutFieldPrefix(d.Name), fieldType)))
        {
            return true;
        }

        // 說參數「以型別命名」：提到名稱時只看提到的參數，沒提到時看這幾行的所有參數；
        // 都不像型別名稱，或名稱就是有意義的型別名稱（例如 CancellationToken cancellationToken）才捨棄。
        var typed = parameters.Count > 0 ? parameters : onLines.Where(d => d.Kind == DeclarationKind.Parameter).ToList();
        return ContainsAny(text, ParameterTerms) && ContainsAny(text, MeaningTerms) && ContainsAny(text, TypeTerms) && typed.Count > 0 &&
            typed.All(d => d.TypeName is { } typeName && (!ResemblesTypeName(d.Name, typeName) || IsNamedAfterDomainType(d.Name, typeName)));
    }

    /// <summary>
    /// 參數名稱就是型別名稱的 camelCase（介面去掉開頭的 I），或型別名稱的最後一個單字（MesCatalogBuilder builder）：
    /// 型別本身描述了參數的意義，.NET 官方 API 也這樣命名（CancellationToken cancellationToken、Type type、ILogger logger、
    /// Exception exception）。C# 內建型別與通用容器（string str、object obj、List list）不算，名稱沒有說出意義。
    /// </summary>
    internal static bool IsNamedAfterDomainType(string name, string typeName)
    {
        if (TypeAliases.ContainsKey(typeName) || TypeAliases.ContainsValue(typeName) || GeneralPurposeTypes.Contains(typeName))
        {
            return false;
        }

        var type = typeName.Length > 2 && typeName[0] == 'I' && char.IsUpper(typeName[1]) ? typeName[1..] : typeName;
        return string.Equals(name, type, StringComparison.OrdinalIgnoreCase) ||
               (name.Length > 3 && string.Equals(name, LastWord(type), StringComparison.OrdinalIgnoreCase)) ||
               NamesCollectionItems(name, type);
    }

    /// <summary>
    /// 集合型別以元素的複數命名：IServiceCollection services、HeaderCollection headers（官方擴充方法與範本都以 services 命名）。
    /// </summary>
    private static bool NamesCollectionItems(string name, string type) =>
        type.Length > "Collection".Length && type.EndsWith("Collection", StringComparison.Ordinal) &&
        string.Equals(name, type[..^"Collection".Length] + "s", StringComparison.OrdinalIgnoreCase);

    private static readonly string[] FieldTerms = ["欄位", "field"];

    /// <summary>去掉欄位的命名前置詞：_name、s_name、t_name、m_name → name。</summary>
    private static string WithoutFieldPrefix(string name) =>
        name.Length > 2 && name[1] == '_' && name[0] is 's' or 't' or 'm' ? name[2..] : name.TrimStart('_');

    /// <summary>不描述意義的通用型別：以它們命名參數（list、dictionary、task）等於沒說用途。</summary>
    private static readonly HashSet<string> GeneralPurposeTypes = new(StringComparer.Ordinal)
    {
        "Object", "String", "Array", "List", "IList", "IEnumerable", "ICollection", "IReadOnlyList", "IReadOnlyCollection",
        "Collection", "Dictionary", "IDictionary", "IReadOnlyDictionary", "HashSet", "ISet", "Task", "ValueTask",
        "Func", "Action", "Span", "ReadOnlySpan", "Memory", "ReadOnlyMemory", "Tuple", "ValueTuple", "Nullable",
    };

    /// <summary>說法開頭的「X名稱」對應的宣告種類；型別參數（型別參數名稱）與列舉值不在宣告資訊中，不列入。</summary>
    private static readonly (string Term, DeclarationKind[] Kinds)[] KindTerms =
    [
        ("類別", [DeclarationKind.Type, DeclarationKind.Interface]), ("結構", [DeclarationKind.Type]),
        ("介面", [DeclarationKind.Interface]), ("列舉", [DeclarationKind.Enum]),
        ("方法", [DeclarationKind.Method]), ("屬性", [DeclarationKind.Property]),
        ("事件", [DeclarationKind.Event]), ("參數", [DeclarationKind.Parameter]),
    ];

    /// <summary>
    /// 說法把名稱的種類講錯：例如說「類別名稱應使用名詞」，但點名的 CountWords 在這幾行其實是方法。
    /// 種類取說法中第一個「X名稱」（類別、介面、方法、屬性等）；型別參數名稱、列舉值名稱不處理。
    /// 說法點名識別碼時，點名的宣告都不是該種類才捨棄；沒有點名時，這幾行沒有該種類的宣告才捨棄。
    /// </summary>
    internal static bool MisstatesDeclarationKind(string message, AdvisedFinding item, IReadOnlyList<CodeDeclaration> declarations)
    {
        var claim = KindClaim().Match(message);
        if (!claim.Success)
        {
            return false;
        }

        var kinds = KindTerms.First(k => k.Term == claim.Groups[1].Value).Kinds;
        var onLines = declarations.Where(d => d.Line >= item.StartLine && d.Line <= item.EndLine).ToList();
        if (onLines.Count == 0)
        {
            return false;
        }

        var named = onLines.Where(d => StandaloneWord(message, d.Name)).ToList();
        return named.Count > 0
            ? !named.Any(d => kinds.Contains(d.Kind))
            : !onLines.Any(d => kinds.Contains(d.Kind));
    }

    /// <summary>第一個「X名稱」；前面是「型別／類型」（型別參數名稱）或後面接「值」（列舉值名稱）的不算。</summary>
    [GeneratedRegex("(?<!型別|類型)(類別|結構|介面|列舉|方法|屬性|事件|參數)(?!值|成員)(?:的)?名稱")]
    private static partial Regex KindClaim();

    private static readonly string[] AbbreviationTerms = ["縮寫", "簡寫", "縮略", "abbreviat", "acronym"];

    /// <summary>
    /// 廣為接受、設計指南允許在識別碼中使用的縮寫（General Naming Conventions：不使用不普遍的縮寫；Capitalization Conventions 的 Html、Xml、Id、Ok 等）。
    /// 只收錄 .NET API 本身就在使用的縮寫。
    /// </summary>
    private static readonly HashSet<string> AcceptedAcronyms = new(StringComparer.OrdinalIgnoreCase)
    {
        "Html", "Xml", "Json", "Http", "Https", "Url", "Uri", "Id", "Ok", "Io", "Ui", "Sql", "Sms", "Api", "Csv", "Pdf",
        "Tcp", "Udp", "Ip", "Dns", "Smtp", "Ftp", "Guid", "Utf8", "Ascii", "Xaml", "Css", "Db",
    };

    /// <summary>
    /// 說名稱使用了縮寫，但說法中提到的單一單字（例如 'Html'、'Sms'）都是 <see cref="AcceptedAcronyms"/>：視為錯誤說法。
    /// 說法中另外提到其他單一單字（例如 'Cust'、'Addr'）時不處理；複合名稱（例如 HtmlEncoder、新名稱的建議）不影響判斷。
    /// 被指為縮寫的單字以說法為準：建議裡的單一單字通常是替代名稱（例如 'Markup'），只有說法沒有點名單字時才看建議。
    /// </summary>
    internal static bool OnlyFlagsAcceptedAcronyms(AdvisedFinding item, string message)
    {
        if (!ContainsAny($"{message} {item.Suggestion}", AbbreviationTerms))
        {
            return false;
        }

        var singleWords = SingleWords(message);
        if (singleWords.Count == 0)
        {
            singleWords = SingleWords(item.Suggestion);
        }

        return singleWords.Count > 0 && singleWords.All(AcceptedAcronyms.Contains);
    }

    /// <summary>
    /// 說名稱使用了縮寫，卻提不出完整拼法：說法點名的縮寫（例如 'Token'、'Captcha'、'Cors'），在說法與建議中都找不到
    /// 第一個字母相同、更長、且依序包含縮寫每個字母的單字（Ttl → Total、Pwd → Password、Auth → Authentication）。
    /// 這表示點名的是完整的單字或公認的縮寫，不是縮寫。點名的是複合名稱時（例如 'GetCustAddr'），改比對建議中的完整名稱
    /// （GetCustomerAddress）。沒有建議或沒有點名時不處理。
    /// C# 型別名稱（string、object、Int32 等）也算完整拼法：'str'、'obj' 是型別名稱的縮寫（匈牙利命名），建議通常只寫新名稱。
    /// </summary>
    internal static bool ClaimsAbbreviationWithoutExpansion(AdvisedFinding item, string message)
    {
        if (string.IsNullOrWhiteSpace(item.Suggestion) || !ContainsAny($"{message} {item.Suggestion}", AbbreviationTerms))
        {
            return false;
        }

        var position = AbbreviationTerms.Select(t => message.IndexOf(t, StringComparison.OrdinalIgnoreCase)).Where(i => i >= 0).DefaultIfEmpty(0).Min();
        var claimed = QuotedTokens(message[position..]);
        if (claimed.Count == 0)
        {
            claimed = QuotedTokens(message);
        }

        if (claimed.Count == 0)
        {
            return false;
        }

        var text = $"{message} {item.Suggestion}";
        var names = AsciiToken().Matches(text).Select(m => m.Value).ToList();
        // C# 型別名稱也算完整拼法：str、int、obj 是 string、integer、object 的縮寫（常見於匈牙利命名），建議不一定會寫出型別名稱。
        var words = names.SelectMany(SplitWords).Concat(TypeAliases.Keys).Concat(TypeAliases.Values).ToList();
        return !claimed.Any(abbreviation => (IsCompound(abbreviation) ? names : words).Any(word => IsExpansionOf(abbreviation, word)));
    }

    /// <summary>單字比縮寫長、第一個字母相同，且依序包含縮寫的每個字母（不分大小寫）。</summary>
    internal static bool IsExpansionOf(string abbreviation, string word)
    {
        if (word.Length <= abbreviation.Length || char.ToLowerInvariant(word[0]) != char.ToLowerInvariant(abbreviation[0]))
        {
            return false;
        }

        var next = 0;
        foreach (var c in word)
        {
            if (next < abbreviation.Length && char.ToLowerInvariant(c) == char.ToLowerInvariant(abbreviation[next]))
            {
                next++;
            }
        }

        return next == abbreviation.Length;
    }

    private static List<string> QuotedTokens(string text) =>
        QuotedToken().Matches(text).Select(m => m.Groups[1].Value).ToList();

    [GeneratedRegex("['\"「`]([A-Za-z][A-Za-z0-9]*)['\"」`]")]
    private static partial Regex QuotedToken();

    /// <summary>把名稱拆成單字（GetCustomerAddress → Get、Customer、Address；HTMLParser → HTML、Parser）。</summary>
    private static IEnumerable<string> SplitWords(string name) =>
        WordPart().Matches(name).Select(m => m.Value);

    [GeneratedRegex("[A-Z]?[a-z]+|[A-Z]+(?![a-z])|[0-9]+")]
    private static partial Regex WordPart();

    private static List<string> SingleWords(string? text) =>
        text is null ? [] : AsciiToken().Matches(text).Select(m => m.Value).Where(t => !IsCompound(t)).ToList();

    /// <summary>由兩個以上單字組成的名稱（HtmlEncoder、GetCustAddr）；全大寫（HTML）視為一個單字。</summary>
    private static bool IsCompound(string token) =>
        token.Skip(1).Any(char.IsUpper) && token.Any(char.IsLower);

    [GeneratedRegex("[A-Za-z][A-Za-z0-9]*")]
    private static partial Regex AsciiToken();

    /// <summary>
    /// 基底型別尾碼的慣用替代：BackgroundService 的衍生類別以 Worker 結尾（官方 Worker Service 範本的類別就叫 Worker）。
    /// 衍生類別以基底名稱結尾在設計指南中只是 CONSIDER。
    /// </summary>
    private static readonly Dictionary<string, string> AlternativeSuffixes = new(StringComparer.Ordinal) { ["BackgroundService"] = "Worker" };

    /// <summary>
    /// 衍生型別名稱應有的尾碼（設計指南 Names of Common Types 與「以基底類別名稱結尾」）：
    /// 常見基底型別用固定的尾碼（MemoryStream → Stream、ArgumentException → Exception），集合介面用 Collection 或 Dictionary，
    /// 其他類別用基底名稱的最後一個單字（TextReader → Reader）；其他介面沒有尾碼規範，回傳 null。
    /// </summary>
    internal static string? ExpectedSuffix(string baseType)
    {
        foreach (var (suffix, kind) in RequiredSuffixes)
        {
            if (kind == DeclarationKind.Type && baseType.EndsWith(suffix, StringComparison.Ordinal))
            {
                return suffix;
            }
        }

        return baseType switch
        {
            "IDictionary" => "Dictionary",
            "IEnumerable" or "ICollection" or "IList" => "Collection",
            _ when baseType.Length > 1 && baseType[0] == 'I' && char.IsUpper(baseType[1]) => null,

            // XxxBase 是抽象基底類別的慣例，衍生類別以 Xxx 結尾（ControllerBase → Controller）。
            _ when baseType.Length > "Base".Length && baseType.EndsWith("Base", StringComparison.Ordinal) => LastWord(baseType[..^"Base".Length]),
            _ => LastWord(baseType),
        };
    }

    private static readonly string[] AffirmativePrefixes = ["Is", "Can", "Has", "Should", "Supports", "Allows"];

    /// <summary>否定的說法緊接在前置詞後面（IsNotActive、HasNoItems、CanNeverClose），不是肯定說法。</summary>
    private static readonly string[] NegatingWords = ["Not", "No", "Never"];

    /// <summary>
    /// 布林屬性的肯定說法：以 Is、Can、Has 等開頭，後面接另一個單字（IsVisible、CanSeek；Island、Hash 不算），
    /// 而且那個單字不是 Not／No／Never（IsNotVisible 是規範要避免的否定說法）。
    /// </summary>
    private static readonly string[] BaseTypeTerms = ["基底", "繼承", "base"];

    /// <summary>型別名稱常見的名詞結尾（角色或資料的種類）：以這些字結尾的名稱是名詞片語，即使前面是動詞（DeleteItemResponse、SetQuantitiesTests）。</summary>
    private static readonly HashSet<string> NounHeads = new(StringComparer.Ordinal)
    {
        "Response", "Request", "Model", "Dto", "Command", "Query", "Handler", "Tests", "Test", "Result", "Options", "Settings", "Event",
        "Service", "Controller", "Page", "Configuration", "Validator", "Specification", "Builder", "Factory", "Provider", "Repository",
        "Context", "Endpoint", "Filter", "Middleware", "Mapper", "Extensions", "Helper", "Fixture", "Message", "Notification", "Info", "Data",
    };

    /// <summary>
    /// 同時是名詞與動詞的單字（a download、an export、a report）：整個型別名稱只有這一個字時，名稱本身就是名詞，
    /// 不採用「類別名稱是動詞」的說法。由多個單字組成的名稱（DownloadFile）不適用，交給 AI 判斷。
    /// </summary>
    private static readonly HashSet<string> NounVerbHomographs = new(StringComparer.Ordinal)
    {
        "Download", "Upload", "Export", "Import", "Report", "Order", "Request", "Update", "Change", "Search", "Transfer",
        "Record", "Review", "Return", "Refund", "Schedule", "Release", "Deposit", "Charge", "Purchase", "Backup", "Reply",
        "Comment", "Vote", "Visit", "Answer", "Invoice", "Login", "Logout",
    };

    /// <summary>
    /// 說不應攔截一般例外，但這幾行的 catch 區塊會重新丟出（throw;），或包裝成其他例外丟出、並把原本的例外當作 inner exception
    /// （throw new XxxException("...", exception);）：這兩種寫法都沒有吞掉例外（設計指南允許包裝較低層的例外），CA1031 也不回報。
    /// </summary>
    internal static bool ClaimsGeneralCatchThatRethrows(AdvisedFinding item, string message, IReadOnlyList<string> codeLines)
    {
        if (!ContainsAny($"{message} {item.Suggestion}", "捕獲", "攔截", "捕捉", "catch") ||
            !ContainsAny($"{message} {item.Suggestion}", "一般", "通用", "general", "System.Exception"))
        {
            return false;
        }

        var catchLines = Enumerable.Range(Math.Max(item.StartLine, 1) - 1, Math.Max(Math.Min(item.EndLine, codeLines.Count) - item.StartLine + 1, 0))
            .Where(i => CatchClause().IsMatch(codeLines[i]))
            .ToList();
        return catchLines.Count > 0 && catchLines.All(i => CatchBlockRethrows(codeLines, i));
    }

    /// <summary>從 catch 那一行開始，依大括號取出區塊的內容，區塊中有 throw;，或 throw new 時傳入 catch 的例外變數。</summary>
    private static bool CatchBlockRethrows(IReadOnlyList<string> codeLines, int catchLine)
    {
        var text = string.Join('\n', codeLines.Skip(catchLine))[CatchClause().Match(codeLines[catchLine]).Index..];
        var start = text.IndexOf('{');
        if (start < 0)
        {
            return false;
        }

        var variable = CaughtVariable().Match(text[..start]) is { Success: true } caught ? caught.Groups[1].Value : null;

        var depth = 0;
        for (var i = start; i < text.Length; i++)
        {
            depth += text[i] switch { '{' => 1, '}' => -1, _ => 0 };
            if (depth == 0)
            {
                var block = text[start..i];
                return Rethrow().IsMatch(block) || (variable is not null &&
                    WrappingThrows().Matches(block).Any(m => Regex.IsMatch(m.Groups[1].Value, $@"\b{Regex.Escape(variable)}\b")));
            }
        }

        return false;
    }

    [GeneratedRegex(@"\bcatch\b")]
    private static partial Regex CatchClause();

    [GeneratedRegex(@"\bthrow\s*;")]
    private static partial Regex Rethrow();

    /// <summary>catch (Exception exception) 的例外變數名稱。</summary>
    [GeneratedRegex(@"catch\s*\(\s*[\w.]+\s+(\w+)\s*\)")]
    private static partial Regex CaughtVariable();

    /// <summary>throw new 運算式的引數部分（可跨行，到分號為止）。</summary>
    [GeneratedRegex(@"\bthrow\s+new\b([^;]*);")]
    private static partial Regex WrappingThrows();

    private static readonly string[] NamingTerms = ["名稱", "命名", "name"];

    private static bool IsInterfaceName(string name) => name.Length > 1 && name[0] == 'I' && char.IsUpper(name[1]);

    /// <summary>以 Base 開頭的超型別（BaseEntity、BaseModel），整個分層的類別都衍生自它，名稱不代表角色。</summary>
    private static bool IsLayerSupertype(string name) =>
        name.Length > "Base".Length && name.StartsWith("Base", StringComparison.Ordinal) && char.IsUpper(name["Base".Length]);

    /// <summary>
    /// C# 程式碼慣例「Use specific exception types」針對的是丟出 Exception、SystemException、ApplicationException 等一般例外；
    /// 這幾行丟出的已經是特定的例外（例如狀態不對時的 InvalidOperationException、參數錯誤的 ArgumentException），卻說應改用更具體的例外時不採用。
    /// </summary>
    internal static bool AsksForMoreSpecificThanStandardException(AdvisedFinding item, string message, IReadOnlyList<string> codeLines)
    {
        var text = $"{message} {item.Suggestion}";
        if (!ContainsAny(text, "例外", "exception") || !ContainsAny(text, "具體", "特定", "specific"))
        {
            return false;
        }

        var start = Math.Max(item.StartLine, 1) - 1;
        var end = Math.Min(item.EndLine, codeLines.Count);
        var thrown = Enumerable.Range(start, Math.Max(end - start, 0))
            .SelectMany(i => ThrownException().Matches(codeLines[i]).Select(m => m.Groups[1].Value.Split('.')[^1]))
            .ToList();
        return thrown.Count > 0 && thrown.All(t => !GeneralExceptions.Contains(t));
    }

    private static readonly HashSet<string> GeneralExceptions = new(StringComparer.Ordinal) { "Exception", "SystemException", "ApplicationException" };

    [GeneratedRegex(@"throw\s+new\s+([A-Za-z_][A-Za-z0-9_.]*Exception)\b")]
    private static partial Regex ThrownException();

    internal static bool IsAffirmativePhrase(string name) =>
        AffirmativePrefixes.Any(p => name.Length > p.Length && name.StartsWith(p, StringComparison.Ordinal) && char.IsUpper(name[p.Length]) &&
            !NegatingWords.Contains(FirstWord(name[p.Length..])));

    private static string FirstWord(string name)
    {
        var end = 1;
        while (end < name.Length && !char.IsUpper(name[end]))
        {
            end++;
        }

        return name[..end];
    }

    private static readonly string[] PartOfSpeechTerms = ["名詞", "形容詞", "noun", "adjective"];

    private static readonly string[] NegationTerms = ["否定", "negative", "negat"];

    /// <summary>只處理明確在說參數的說法，避免同一行的型別名稱問題（例如主要建構函式的類別）被誤擋。</summary>
    private static readonly string[] BooleanPropertyTerms = ["布林屬性", "布林值屬性", "Boolean propert", "bool propert"];

    private static readonly string[] AuthorizationPolicyTerms = ["Roles", "Policy", "角色", "原則", "政策"];

    private static readonly string[] ParameterTerms = ["參數", "parameter"];

    private static readonly string[] MeaningTerms = ["含義", "意義", "涵義", "語義", "meaning"];

    private static readonly string[] TypeTerms = ["類型", "型別", "type"];

    /// <summary>C# 關鍵字與對應的 .NET 型別名稱。</summary>
    private static readonly Dictionary<string, string> TypeAliases = new(StringComparer.Ordinal)
    {
        ["string"] = "String", ["int"] = "Int32", ["long"] = "Int64", ["short"] = "Int16", ["byte"] = "Byte",
        ["bool"] = "Boolean", ["double"] = "Double", ["float"] = "Single", ["decimal"] = "Decimal", ["char"] = "Char",
        ["object"] = "Object", ["uint"] = "UInt32", ["ulong"] = "UInt64", ["ushort"] = "UInt16", ["sbyte"] = "SByte",
    };

    /// <summary>
    /// 參數名稱像它的型別名稱（設計指南 Naming Parameters：依意義而不是型別命名）：
    /// 名稱與型別名稱（含 C# 關鍵字與 .NET 名稱）其中一個是另一個的開頭（str／string、integer／int），
    /// 或名稱以型別開頭的小寫前置詞接大寫單字（匈牙利命名法，例如 iWeight／int、bExpress／bool）。
    /// </summary>
    internal static bool ResemblesTypeName(string name, string typeName)
    {
        string[] candidates = TypeAliases.TryGetValue(typeName, out var clrName) ? [typeName, clrName] : [typeName];
        var firstUpper = name.Length > 1 ? name.AsSpan(1).IndexOfAnyInRange('A', 'Z') : -1;
        var prefix = firstUpper >= 0 ? name[..(firstUpper + 1)] : null;

        return candidates.Any(type =>
            name.StartsWith(type, StringComparison.OrdinalIgnoreCase) ||
            type.StartsWith(name, StringComparison.OrdinalIgnoreCase) ||
            (prefix is not null && type.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)));
    }

    private static readonly string[] AdjectiveTerms = ["形容詞", "adjective"];

    private static readonly string[] VerbTerms = ["動詞", "verb"];

    /// <summary>說名稱是由動詞變成的名詞（例如「IConverter 是名詞（動詞轉名詞）」），仍是在說名詞，不是說名稱是動詞。</summary>
    private static readonly string[] NominalizedVerbTerms =
        ["動詞轉名詞", "動詞轉成的名詞", "動詞衍生的名詞", "由動詞衍生", "動名詞", "verbal noun", "deverbal", "noun derived from a verb"];

    private static string WithoutNominalizedVerbs(string text) =>
        NominalizedVerbTerms.Aggregate(text, (current, term) => current.Replace(term, string.Empty, StringComparison.OrdinalIgnoreCase));

    private static readonly string[] WordOrderTerms = ["語序", "詞序", "順序", "可讀", "易讀", "修飾詞", "word order", "readab"];

    /// <summary>說法裡有另一個名稱，是把宣告名稱的單字（至少兩個）換順序而成（ShipmentStatus → StatusShipment）。</summary>
    private static bool SuggestsReorderedName(string text, string name)
    {
        var words = PascalWords(name);
        if (words.Count < 2)
        {
            return false;
        }

        var sorted = words.Order(StringComparer.Ordinal).ToList();
        return AsciiToken().Matches(text).Select(m => m.Value).Any(token =>
            token != name && token.Length == name.Length && PascalWords(token).Order(StringComparer.Ordinal).SequenceEqual(sorted));
    }

    private static List<string> PascalWords(string name) => PascalWord().Matches(name).Select(m => m.Value).ToList();

    [GeneratedRegex("[A-Z][a-z0-9]*")]
    private static partial Regex PascalWord();

    private static readonly string[] AdjectiveSuffixes = ["al", "ive", "ous", "able", "ible", "ic", "ful", "less", "ary"];

    /// <summary>單字看起來是形容詞（Horizontal、Active、Readable）；Status、Shipment 這類名詞不算。</summary>
    private static bool IsAdjectiveLike(string word) =>
        AdjectiveSuffixes.Any(s => word.Length > s.Length + 2 && word.EndsWith(s, StringComparison.OrdinalIgnoreCase));

    private static readonly string[] VerbTenseTerms = ["動詞", "時態", "過去", "分詞", "verb", "tense", "participle"];

    private static readonly string[] GenericNameTerms = ["通用", "泛用", "籠統", "具體", "描述", "含義", "意義", "generic", "descriptive", "meaningful", "vague"];

    /// <summary>
    /// .NET 官方 API 慣用、本身就有明確意義的參數名稱：Math.Clamp(value, min, max)、運算子的 left／right、事件處理常式的 sender／e、
    /// ASP.NET Core 官方文件中 Controller 動作的 Details(int? id)、Exception(string message, Exception innerException)、
    /// Stream.Read(byte[] buffer, ...)、File.ReadAllText(string path)、MailMessage(string from, string to)、MessageBox.Show(string text)、
    /// DbContext(DbContextOptions options)、JsonSerializer.Serialize(value, options)、String.Join(separator, values)。
    /// </summary>
    private static readonly HashSet<string> ConventionalParameterNames = new(StringComparer.Ordinal)
    {
        "value", "item", "key", "index", "i", "count", "left", "right", "sender", "e", "input", "id",
        "message", "innerException", "buffer", "path", "from", "to", "text", "name", "min", "max", "options", "values",
    };

    /// <summary>檔案中有同名（不分大小寫）的屬性：參數用來設定這個屬性，名稱跟著屬性。</summary>
    private static bool NamesProperty(string parameterName, IReadOnlyList<CodeDeclaration> declarations) =>
        declarations.Any(d => d.Kind == DeclarationKind.Property && string.Equals(d.Name, parameterName, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// 事件名稱已使用現在式或過去式表示前後（設計指南 Names of Events：Closing／Closed）：最後一個單字以 -ing 或 -ed 結尾，
    /// 且沒有 Before／After 前置詞與尾碼（那是規範禁止的寫法，交給 AI 判斷）。
    /// </summary>
    internal static bool IsTensedEventName(string name)
    {
        if (name.StartsWith("Before", StringComparison.Ordinal) || name.StartsWith("After", StringComparison.Ordinal) ||
            name.EndsWith("Before", StringComparison.Ordinal) || name.EndsWith("After", StringComparison.Ordinal))
        {
            return false;
        }

        var word = LastWord(name);
        return word.Length > 4 && (word.EndsWith("ed", StringComparison.Ordinal) || word.EndsWith("ing", StringComparison.Ordinal));
    }

    /// <summary>名稱的最後一個單字是規則的英文複數（-s，排除 -ss、-us、-is 這類單數字尾，以及 Flags 尾碼）。</summary>
    internal static bool IsPlural(string name)
    {
        var word = LastWord(name);
        return word.Length > 2 && word.EndsWith('s') && word != "Flags" &&
            !word.EndsWith("ss", StringComparison.Ordinal) && !word.EndsWith("us", StringComparison.Ordinal) && !word.EndsWith("is", StringComparison.Ordinal);
    }

    /// <summary>名稱的最後一個單字不以 s 結尾（例如 Color、Status 以外的一般單數名詞）。</summary>
    internal static bool IsSingular(string name)
    {
        var word = LastWord(name);
        return word.Length > 0 && !word.EndsWith('s');
    }

    private static string LastWord(string name)
    {
        var start = name.Length - 1;
        while (start > 0 && !char.IsUpper(name[start]))
        {
            start--;
        }

        return name[start..];
    }

    private static bool ContainsAny(string text, params string[] terms) =>
        terms.Any(term => text.Contains(term, StringComparison.OrdinalIgnoreCase));

    /// <summary>單字單獨出現（前後不是英文字母），例如「'Async' 結尾」，而不是 SaveAsync 名稱的一部分。</summary>
    private static bool StandaloneWord(string text, string word) =>
        Regex.IsMatch(text, $"(?<![A-Za-z]){word}(?![A-Za-z])");

    private static string? Clean(string? text, int maxLength)
    {
        var trimmed = text?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }
}

/// <summary>驗證後的建議。</summary>
/// <param name="SuggestionsByDiagnosticLabel">診斷代號 → 改善建議。</param>
/// <param name="Findings">通過驗證的 AI 建議。</param>
/// <param name="Rejections">被捨棄的數量。</param>
public sealed record ValidatedAdvice(
    IReadOnlyDictionary<string, string> SuggestionsByDiagnosticLabel,
    IReadOnlyList<ReviewFinding> Findings,
    AdviceRejections Rejections,
    IReadOnlyList<ReviewAdviceRejection> RejectionDetails);

/// <param name="InvalidLines">行號超出範圍的建議。</param>
/// <param name="InvalidEvidence">引用了不存在的文件代號。</param>
/// <param name="IrrelevantEvidence">引用的片段與建議內容無關（相似度不足）。</param>
/// <param name="Duplicates">與 Roslyn 診斷重複的建議。</param>
/// <param name="NamingCasing">命名大小寫的問題（已由 Roslyn 命名規則確認識別碼沒有問題）。</param>
/// <param name="InvalidQuotes">引用的規範原文不在官方片段中。</param>
/// <param name="CompliantNames">對名稱、宣告或程式碼的說法與實際矛盾（例如名稱已經符合規範、action 已經要求授權、丟出的已是特定的例外）。</param>
/// <param name="MergedFindings">與其他 AI 建議重複而合併的建議（不算捨棄：內容與引用併入保留的建議）。</param>
public sealed record AdviceRejections(
    int InvalidLines, int InvalidEvidence, int IrrelevantEvidence, int Duplicates, int NamingCasing = 0, int InvalidQuotes = 0, int CompliantNames = 0,
    int MergedFindings = 0)
{
    public int RejectedFindings => InvalidLines + Duplicates + NamingCasing + InvalidQuotes + CompliantNames;
}
