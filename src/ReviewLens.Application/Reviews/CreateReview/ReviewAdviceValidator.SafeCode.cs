using System.Text.RegularExpressions;

namespace ReviewLens.Application.Reviews.CreateReview;

/// <summary>
/// 程式碼已經是安全或規範允許的寫法，AI 卻說違反規範的情況（由 LLM 挑選規範後常見的誤讀）。
/// 只看程式碼本身就能判定，不需要模型再判斷一次：原型中讓同一個模型驗證，反而保留這幾類誤讀、刪掉真的違規。
/// </summary>
public static partial class ReviewAdviceValidator
{
    private static readonly string[] AsyncTerms = ["非同步", "異步", "async"];

    /// <summary>
    /// 說方法是同步實作、應改為非同步，但整段程式碼沒有同步等待 Task（.Result、.Wait()、GetAwaiter().GetResult()、Task.WaitAll）。
    /// 規範反對的是在同步方法中等待非同步作業（sync-over-async）；單純使用同步 I/O API、或直接回傳 Task 而不加 async，都不算違規。
    /// 標示的行本身是 async 方法時不適用（async 方法中呼叫同步 I/O 仍可能是問題）。
    /// </summary>
    internal static bool ClaimsSynchronousCodeShouldBeAsync(AdvisedFinding item, string message, IReadOnlyList<string> codeLines)
    {
        var text = $"{message} {item.Suggestion}";
        if (!ContainsAny(text, AsyncTerms) || !SynchronousClaim().IsMatch(text) || ContainsAny(text, "async void", "尾碼", "後綴", "字尾", "結尾", "suffix"))
        {
            return false;
        }

        return !codeLines.Any(line => TaskBlocking().IsMatch(line)) && !LinesOf(item, codeLines).Any(line => AsyncModifier().IsMatch(line));
    }

    /// <summary>
    /// 說有 SQL 注入風險，但這幾行用的是 EF Core 的 FromSql、ExecuteSql、SqlQuery（或 Interpolated 版本）：
    /// 這些 API 接收 FormattableString，插值的值會轉成 DbParameter，本身就是參數化查詢；只有 Raw 版本串接字串才有風險。
    /// </summary>
    internal static bool ClaimsSqlInjectionOnParameterizedEfSql(AdvisedFinding item, string message, IReadOnlyList<string> codeLines)
    {
        if (!ContainsAny($"{message} {item.Suggestion}", "注入", "injection"))
        {
            return false;
        }

        var lines = LinesOf(item, codeLines).ToList();
        return lines.Any(line => InterpolatedEfSql().IsMatch(line)) && !lines.Any(line => RawEfSql().IsMatch(line));
    }

    /// <summary>
    /// 說 static 欄位持有狀態（全域狀態、執行緒不安全），但程式碼中每個可變的 static 欄位都只透過 Interlocked／Volatile 存取，
    /// 沒有直接指定或遞增：這是執行緒安全的計數寫法（Managed Threading Best Practices 建議以 Interlocked 更新共用計數）。
    /// </summary>
    internal static bool ClaimsStaticStateThatUsesInterlocked(AdvisedFinding item, string message, IReadOnlyList<string> codeLines)
    {
        var text = $"{message} {item.Suggestion}";
        if (!ContainsAny(text, "靜態", "static") || !ContainsAny(text, "狀態", "state", "全域", "全局", "global", "執行緒", "thread", "競爭", "race"))
        {
            return false;
        }

        var code = string.Join('\n', codeLines);
        var fields = MutableStaticField().Matches(code).Select(m => m.Groups[1].Value).Distinct().ToList();
        return fields.Count > 0 && fields.All(field =>
            Regex.IsMatch(code, $@"(Interlocked|Volatile)\.\w+\(\s*ref\s+{Regex.Escape(field)}\b") &&
            !Regex.IsMatch(code, $@"(\b{Regex.Escape(field)}\s*(\+\+|--|[-+*/|&^]?=(?!=))|(\+\+|--)\s*{Regex.Escape(field)}\b)"));
    }

    /// <summary>
    /// 說應改用 LINQ，但標示的行是 Parallel.For／Parallel.ForEach：C# 程式碼慣例建議以 LINQ 取代的是一般的集合迴圈，
    /// 平行迴圈是為了平行執行，不能直接換成 LINQ。只看問題本身（不看建議）：談共用狀態、競爭條件的問題，建議順帶提到 PLINQ 時照常回報。
    /// </summary>
    internal static bool ClaimsLinqInsteadOfParallelLoop(AdvisedFinding item, string message, IReadOnlyList<string> codeLines) =>
        ContainsAny(message, "LINQ") && !ContainsAny(message, "PLINQ", "AsParallel", "ParallelEnumerable") && !ContainsAny(message, SharedStateTerms) &&
        LinesOf(item, codeLines).Any(line => ParallelLoop().IsMatch(line));

    private static readonly string[] SharedStateTerms =
        ["共享", "共用", "shared", "競爭", "race", "ThreadLocal", "執行緒區域", "thread-local", "執行緒安全", "thread-safe", "thread safe", "同步化"];

    /// <summary>
    /// 說平行迴圈寫入共用狀態（競爭條件、應改用 ThreadLocal），但標示範圍內每個平行迴圈的本體都只做執行緒安全的寫入：
    /// 以迴圈索引寫入陣列（每次迭代寫不同位置，多維陣列有一維是迴圈索引即可）、本體內宣告的區域變數、Interlocked／Volatile，或 Concurrent 集合的方法。
    /// 直接累加外部變數（total += x）或呼叫 List、Dictionary 的 Add 時照常回報。
    /// </summary>
    internal static bool ClaimsSharedWriteInSafeParallelLoop(AdvisedFinding item, string message, IReadOnlyList<string> codeLines)
    {
        if (!ContainsAny($"{message} {item.Suggestion}", SharedStateTerms))
        {
            return false;
        }

        var code = string.Join('\n', codeLines);
        var start = codeLines.Take(Math.Max(item.StartLine, 1) - 1).Sum(line => line.Length + 1);
        var end = codeLines.Take(Math.Min(item.EndLine, codeLines.Count)).Sum(line => line.Length + 1);
        // 標示範圍內開始的平行迴圈；模型只標出迴圈本體中寫入的那一行時，改看包住這幾行的平行迴圈。
        var loops = ParallelLoop().Matches(code)
            .Where(m => m.Index < end && (m.Index >= start || CallEnd(code, m.Index + m.Length) > start))
            .ToList();

        return loops.Count > 0 && loops.All(loop => ParallelBody(code, loop.Index + loop.Length) is { } body && WritesOnlySafely(code, body.Parameter, body.Text));
    }

    /// <summary>從 Parallel.For( 之後依括號取出整個呼叫，回傳 lambda 的參數名稱與本體。</summary>
    private static (string Parameter, string Text)? ParallelBody(string code, int openParen)
    {
        if (CallEnd(code, openParen) is not { } close)
        {
            return null;
        }

        var call = code[openParen..close];
        return LambdaArrow().Match(call) is { Success: true } arrow
            ? (arrow.Groups[1].Value, call[(arrow.Index + arrow.Length)..])
            : null;
    }

    /// <summary>左括號之後對應的右括號位置；括號沒有閉合時回傳 null。</summary>
    private static int? CallEnd(string code, int openParen)
    {
        var depth = 1;
        for (var i = openParen; i < code.Length; i++)
        {
            depth += code[i] switch { '(' => 1, ')' => -1, _ => 0 };
            if (depth == 0)
            {
                return i;
            }
        }

        return null;
    }

    private static bool WritesOnlySafely(string code, string parameter, string body)
    {
        foreach (Match write in Assignment().Matches(body))
        {
            var name = write.Groups["name"].Value;
            var indexes = write.Groups["index"].Success ? write.Groups["index"].Value.Split(',', StringSplitOptions.TrimEntries) : [];
            var declaredInBody = Regex.IsMatch(body, $@"\b[\w<>\[\],?]+\s+{Regex.Escape(name)}\s*=(?!=)");

            // 多維陣列（result[i, j]）只要有一維是迴圈索引，每次迭代寫入的元素就不會重疊。
            var arrayAtLoopIndex = indexes.Contains(parameter) &&
                Regex.IsMatch(code, $@"(\b{Regex.Escape(name)}\s*=\s*new\s+[\w.<>]+\s*\[|\[\]\s+{Regex.Escape(name)}\b)");
            if (!declaredInBody && !arrayAtLoopIndex)
            {
                return false;
            }
        }

        return !IncrementBefore().IsMatch(body) && MutatingCall().Matches(body).All(call =>
            call.Groups[1].Value is "Interlocked" or "Volatile" ||
            Regex.IsMatch(code, $@"(Concurrent\w+<[^;=]*>\s+{Regex.Escape(call.Groups[1].Value)}\b|\b{Regex.Escape(call.Groups[1].Value)}\s*=\s*new\s+Concurrent)"));
    }

    [GeneratedRegex(@"\bParallel\.For(Each)?(Async)?\s*(<[^>(]*>)?\s*\(")]
    private static partial Regex ParallelLoop();

    /// <summary>lambda 的參數（i => 或 (item) =>）。</summary>
    [GeneratedRegex(@"\(?\s*(\w+)\s*\)?\s*=>")]
    private static partial Regex LambdaArrow();

    /// <summary>指定、複合指定或後置遞增遞減的對象，可帶一個索引（results[i] = …）；不含 ==、=>、&lt;=、&gt;=、!=。</summary>
    [GeneratedRegex(@"(?<![\w.])(?<name>\w+)\s*(\[(?<index>[^\]]*)\])?\s*(\+\+|--|[-+*/%|&^]?=(?![=>]))")]
    private static partial Regex Assignment();

    [GeneratedRegex(@"(\+\+|--)\s*\w")]
    private static partial Regex IncrementBefore();

    [GeneratedRegex(@"\b(\w+)\.(Add|AddRange|Remove|RemoveAt|Insert|Clear|Enqueue|Dequeue|Push|Pop|TryAdd|TryRemove|TryUpdate|AddOrUpdate|GetOrAdd|Increment|Decrement|Exchange|CompareExchange|Write)\s*\(")]
    private static partial Regex MutatingCall();

    /// <summary>
    /// 說程式碼用鎖定保護執行個體資料，違反「不要預設讓執行個體資料執行緒安全」：標示範圍內有 lock、Monitor、SemaphoreSlim 這類同步化。
    /// 那條建議是類別庫設計時的效能考量（不必替每個類別都加鎖），不是說加了鎖就違規；物件確實被多個執行緒共用時，
    /// 以 lock 保護共用的集合正是 lock 陳述式文件的建議寫法。程式碼是否被並行使用無法從片段判斷，因此不採用「應移除鎖定」的說法。
    /// </summary>
    internal static bool ClaimsLockedInstanceDataViolatesDefault(AdvisedFinding item, string message, IReadOnlyList<string> codeLines)
    {
        var text = $"{message} {item.Suggestion}";
        return ContainsAny(text, "執行個體", "實例", "instance") && ContainsAny(text, "預設", "by default") &&
            ContainsAny(text, "執行緒安全", "thread-safe", "thread safe") &&
            LinesOf(item, codeLines).Any(line => Synchronization().IsMatch(line));
    }

    /// <summary>
    /// 說方法回傳 void、只有事件處理常式可以這樣做：這是 async void 的規則（Async return types），
    /// 一般的同步 void 方法不受限制。標示範圍內沒有 async 修飾詞時不採用。
    /// </summary>
    internal static bool ClaimsVoidReturnOnSynchronousMethod(AdvisedFinding item, string message, IReadOnlyList<string> codeLines) =>
        StandaloneWord(message, "void") && ContainsAny(message, "事件處理常式", "事件處理程序", "event handler") &&
        !LinesOf(item, codeLines).Any(line => AsyncKeyword().IsMatch(line));

    /// <summary>
    /// 說 DbContext 沒有處置（類別應實作 IDisposable、用完後要處置），但程式碼中的 DbContext 都是由參數傳入（建構函式或主要建構函式注入），
    /// 沒有自己 new 或由 IDbContextFactory 建立：注入的 DbContext 由 DI 容器建立並在範圍結束時處置，
    /// 依賴注入指引也指出由容器解析的服務不應由開發人員處置。自己建立的 DbContext 沒有 using 時照常回報。
    /// </summary>
    internal static bool ClaimsInjectedDbContextNotDisposed(AdvisedFinding item, string message, IReadOnlyList<string> codeLines)
    {
        var text = $"{message} {item.Suggestion}";
        if (!ContainsAny(text, "處置", "釋放", "dispose", "IDisposable") || !ContainsAny(text, "DbContext", "Context", "上下文", "前後文", "內容"))
        {
            return false;
        }

        var code = string.Join('\n', codeLines);
        return InjectedContext().IsMatch(code) && !CreatedContext().IsMatch(code);
    }

    /// <summary>
    /// 建議改用 GetOrCreateAsync 的「無狀態多載」，但標示範圍內的 GetOrCreateAsync 已經是無狀態多載：
    /// 工廠 lambda 只有一個參數（取消權杖或快取項目），沒有另外傳入 state。HybridCache 文件推薦的正是這個多載，
    /// 另一個帶 state 的多載只為了減少擷取變數的負擔，代價是程式碼較複雜。
    /// </summary>
    internal static bool ClaimsStatelessOverloadAlreadyUsed(AdvisedFinding item, string message, IReadOnlyList<string> codeLines)
    {
        var text = $"{message} {item.Suggestion}";
        if (!ContainsAny(text, "無狀態", "stateless") || !ContainsAny(text, "GetOrCreate"))
        {
            return false;
        }

        var lines = string.Join('\n', LinesOf(item, codeLines));
        return lines.Contains("GetOrCreate", StringComparison.Ordinal) && !StatefulFactory().IsMatch(lines);
    }

    /// <summary>
    /// 說 IMemoryCache 的 GetOrCreate(Async) 不是原子操作、多個請求會重複執行工廠，應改用 HybridCache 的防重複呼叫（stampede protection），
    /// 但程式碼中每個 GetOrCreate 的工廠都很便宜：除了設定快取項目（entry.SlidingExpiration = ...）之外沒有任何方法呼叫或 await，
    /// 只是回傳常數或集合常值。in-memory caching 文件指出這個問題是「For an expensive data source」才會造成重複呼叫；
    /// 工廠呼叫資料庫、HTTP 或其他方法時照常回報。
    /// </summary>
    internal static bool ClaimsStampedeOnCheapCacheFactory(AdvisedFinding item, string message, IReadOnlyList<string> codeLines)
    {
        var text = $"{message} {item.Suggestion}";
        if (!ContainsAny(text, "原子", "atomic", "stampede", "防重複", "重複呼叫", "重複執行", "多次執行", "duplicate call") ||
            !ContainsAny(text, "GetOrCreate", "HybridCache", "factory", "工廠"))
        {
            return false;
        }

        // 模型常把問題標在類別宣告而不是 GetOrCreate 那一行，因此看整個檔案：每個 GetOrCreate 的工廠都便宜才捨棄。
        var factories = CacheFactoryCalls(string.Join('\n', codeLines)).ToList();
        return factories.Count > 0 && factories.All(IsCheapFactory);
    }

    /// <summary>每個 GetOrCreate(Async)( 之後到對應右括號為止的引數文字。</summary>
    private static IEnumerable<string> CacheFactoryCalls(string code)
    {
        foreach (Match match in GetOrCreateCall().Matches(code))
        {
            var depth = 1;
            var end = match.Index + match.Length;
            while (end < code.Length && depth > 0)
            {
                depth += code[end] switch { '(' => 1, ')' => -1, _ => 0 };
                end++;
            }

            yield return code[(match.Index + match.Length)..Math.Max(end - 1, match.Index + match.Length)];
        }
    }

    /// <summary>
    /// 工廠沒有昂貴的工作：去掉第一個引數（快取鍵）與設定快取項目的陳述式後，沒有 await，也沒有方法呼叫
    /// （TimeSpan.FromXxx、Task.FromResult 這類只建立值的呼叫不算）。
    /// </summary>
    private static bool IsCheapFactory(string arguments)
    {
        var lambda = arguments.IndexOf("=>", StringComparison.Ordinal);
        if (lambda < 0)
        {
            return false;
        }

        var body = EntrySetting().Replace(arguments[(lambda + 2)..], string.Empty);
        return !AwaitKeyword().IsMatch(body) &&
            !MethodCall().Matches(body).Any(m => !CheapCalls().IsMatch(m.Value));
    }

    [GeneratedRegex(@"\bGetOrCreate(Async)?\s*(<[^>(]*>)?\s*\(")]
    private static partial Regex GetOrCreateCall();

    /// <summary>設定快取項目的陳述式：entry.SlidingExpiration = ...; entry.SetSize(1);</summary>
    [GeneratedRegex(@"\b\w+\.(\w+\s*=[^;]*|Set\w*\s*\([^;]*\)|Register\w*\s*\([^;]*\))\s*;")]
    private static partial Regex EntrySetting();

    [GeneratedRegex(@"\bawait\b")]
    private static partial Regex AwaitKeyword();

    /// <summary>方法呼叫：識別碼（可有成員存取與泛型引數）接左括號；不含建構式（new Xxx(...)）與 typeof、return、if 這類關鍵字。</summary>
    [GeneratedRegex(@"(?<![\w.])(?<!\bnew\s+)(?!(new|typeof|nameof|sizeof|default|return|throw|if|while|for|foreach|switch|using|lock|catch|when)\b)[A-Za-z_][\w.]*(<[^>(]*>)?\s*\(")]
    private static partial Regex MethodCall();

    [GeneratedRegex(@"^(TimeSpan\.From\w+|Task\.FromResult|ValueTask\.FromResult)\b")]
    private static partial Regex CheapCalls();

    /// <summary>帶 state 的工廠 lambda：(state, cancel) =&gt;。</summary>
    [GeneratedRegex(@"\(\s*\w+\s*,\s*\w+\s*\)\s*=>")]
    private static partial Regex StatefulFactory();

    /// <summary>
    /// 說類別持有可變的共用狀態、需要同步（lock、ConcurrentDictionary），但程式碼中每個欄位都是 readonly（或 const），
    /// 而且建立之後沒有任何寫入：沒有指定、索引子指定、遞增遞減、ref/out 傳遞或 Add、Remove 這類修改呼叫，也沒有直接把欄位回傳出去。
    /// 只讀取的集合可以安全地由多個執行緒同時讀取，不需要同步。有可寫入的屬性（set;）時照常回報。
    /// </summary>
    internal static bool ClaimsUnsynchronizedStateThatIsNeverWritten(AdvisedFinding item, string message, IReadOnlyList<string> codeLines)
    {
        var text = $"{message} {item.Suggestion}";
        if (!ContainsAny(text, "狀態", "state", "可變", "mutable", "共享", "共用", "shared", "競爭", "race") ||
            !ContainsAny(text, "執行緒", "thread", "同步", "lock", "鎖", "Concurrent", "競爭", "race"))
        {
            return false;
        }

        var code = string.Join('\n', codeLines);
        var fields = codeLines.Select(line => FieldDeclaration().Match(line)).Where(m => m.Success).ToList();
        if (fields.Count == 0 || AutoPropertySetter().IsMatch(code) ||
            fields.Any(f => !Regex.IsMatch(f.Groups["modifiers"].Value, @"\b(readonly|const)\b")))
        {
            return false;
        }

        return fields.Select(f => f.Groups["name"].Value).All(name =>
        {
            var field = Regex.Escape(name);
            var usages = codeLines.Where(line => !FieldDeclaration().IsMatch(line) && Regex.IsMatch(line, $@"\b{field}\b")).ToList();
            return !usages.Any(line =>
                Regex.IsMatch(line, $@"\b{field}\b[^;=]*?(?<![=!<>])=(?![=>])") ||
                Regex.IsMatch(line, $@"\b{field}\b[^;]*?(\+\+|--)|(\+\+|--)\s*{field}\b|\b(ref|out)\s+{field}\b") ||
                Regex.IsMatch(line, $@"\b{field}\b(\s*\[[^\]]*\])?(\.\w+)*\.{CollectionMutation}\s*\(") ||
                Regex.IsMatch(line, $@"(=>|\breturn)\s*{field}\s*;"));
        });
    }

    /// <summary>
    /// DI 設計指南「避免有狀態的靜態類別與成員」：說靜態類別或靜態成員是有狀態的全域狀態，但檔案中的靜態欄位都是 const，
    /// 或型別不可變的 static readonly（例如 static readonly TimeSpan DefaultCutoff），也沒有可寫入的靜態屬性：
    /// 這些值建立後就不會改變，不是狀態。沒有任何靜態欄位的靜態類別（例如 IServiceCollection 的擴充方法類別）也一樣。
    /// </summary>
    internal static bool ClaimsStaticStateThatIsImmutable(AdvisedFinding item, string message, IReadOnlyList<string> codeLines)
    {
        var text = $"{message} {item.Suggestion}";
        if (!ContainsAny(text, "靜態", "static") ||
            !(ContainsAny(text, "狀態", "state", "全域", "全局", "global") || ContainsAny(text, "靜態類別", "static class")))
        {
            return false;
        }

        if (codeLines.Any(line => StaticAutoPropertySetter().IsMatch(line)))
        {
            return false;
        }

        return codeLines.Select(line => StaticFieldDeclaration().Match(line)).Where(m => m.Success).All(m =>
            Regex.IsMatch(m.Groups["modifiers"].Value, @"\bconst\b") ||
            (Regex.IsMatch(m.Groups["modifiers"].Value, @"\breadonly\b") && ImmutableTypes.Contains(m.Groups["type"].Value.TrimEnd('?'))));
    }

    /// <summary>
    /// 說把外部輸入（使用者輸入）當成快取鍵、會讓記憶體用量無法預測，但這個快取有大小上限：
    /// 程式碼設定了 SizeLimit，而且快取項目有指定大小（SetSize 或 Size =）。in-memory caching 文件把「不要插入外部輸入」
    /// 與「以 SetSize、Size、SizeLimit 限制快取大小」並列為限制快取成長的方法；有上限時，超過上限的項目不會被快取，
    /// 記憶體用量不會無限成長。沒有 SizeLimit（或項目沒有指定大小）時照常回報。
    /// </summary>
    internal static bool ClaimsExternalInputKeyInSizeLimitedCache(AdvisedFinding item, string message, IReadOnlyList<string> codeLines)
    {
        var text = $"{message} {item.Suggestion}";
        if (!ContainsAny(text, "外部輸入", "使用者輸入", "使用者提供", "external input", "user input", "user-provided") ||
            !ContainsAny(text, "快取", "cache"))
        {
            return false;
        }

        var code = string.Join('\n', codeLines);
        return SizeLimitSetting().IsMatch(code) && EntrySizeSetting().IsMatch(code);
    }

    /// <summary>
    /// 說程式碼用 SetSize／SizeLimit 違反「共用快取」的警告，但程式碼自己建立了 MemoryCache 執行個體（new MemoryCache(...)）：
    /// 那則警告說的是從依賴注入取得、由多個架構或程式庫共用的 IMemoryCache；文件建議要限制大小時正是「建立一個專用的快取單一執行個體」。
    /// 只在快取項目也有指定大小（SetSize 或 Size =）時採用。
    /// </summary>
    internal static bool ClaimsSharedCacheOnOwnMemoryCache(AdvisedFinding item, string message, IReadOnlyList<string> codeLines)
    {
        var text = $"{message} {item.Suggestion}";
        if (!ContainsAny(text, "共用快取", "共享快取", "shared cache") || !ContainsAny(text, "SetSize", "SizeLimit", "大小"))
        {
            return false;
        }

        // 項目沒有指定大小時不採用：那段程式碼本身就違反 SizeLimit 的規定，說法即使理由不對也指向了同一段問題。
        var code = string.Join('\n', codeLines);
        return OwnMemoryCache().IsMatch(code) && EntrySizeSetting().IsMatch(code);
    }

    [GeneratedRegex(@"\bSizeLimit\s*=(?!=)")]
    private static partial Regex SizeLimitSetting();

    [GeneratedRegex(@"\.SetSize\s*\(|\.Size\s*=(?!=)")]
    private static partial Regex EntrySizeSetting();

    /// <summary>自己建立的 MemoryCache：new MemoryCache(...)，或欄位型別為 MemoryCache 的 new(...)。</summary>
    [GeneratedRegex(@"\bnew\s+MemoryCache\s*\(|\bMemoryCache\s+\w+\s*=\s*new\s*\(")]
    private static partial Regex OwnMemoryCache();

    /// <summary>建立後不會改變的型別：數值、字串、日期時間與識別碼。</summary>
    private static readonly HashSet<string> ImmutableTypes = new(StringComparer.Ordinal)
    {
        "int", "long", "short", "byte", "uint", "ulong", "ushort", "sbyte", "bool", "char", "double", "float", "decimal", "string",
        "Int32", "Int64", "Boolean", "Double", "Decimal", "String", "TimeSpan", "DateTime", "DateTimeOffset", "DateOnly", "TimeOnly",
        "Guid", "Uri", "Version",
    };

    /// <summary>靜態欄位或常數的宣告：取出修飾詞、型別與名稱。</summary>
    [GeneratedRegex(@"^\s*(?<modifiers>(?:(?:private|public|protected|internal|static|readonly|const|volatile|new)\s+)*(?:static|const)\s+(?:(?:readonly|volatile)\s+)?)(?<type>[\w.]+(<[^;=]*>)?[\[\]?]*)\s+(?<name>\w+)\s*(=[^;]*)?;\s*$")]
    private static partial Regex StaticFieldDeclaration();

    /// <summary>可寫入的靜態自動屬性（public static int Count { get; set; }）。</summary>
    [GeneratedRegex(@"\bstatic\b[^;{]*\{[^}]*\b(set|init)\s*;")]
    private static partial Regex StaticAutoPropertySetter();

    private const string CollectionMutation =
        "(Add|AddRange|AddFirst|AddLast|Remove|RemoveAt|RemoveAll|RemoveRange|Insert|InsertRange|Clear|Enqueue|Dequeue|TryDequeue|Push|Pop|TryPop|" +
        "TryAdd|TryRemove|TryUpdate|TryTake|AddOrUpdate|GetOrAdd|Sort|Reverse|Set|SetValue|Update|TrimExcess|EnsureCapacity|Write)";

    /// <summary>欄位宣告（至少一個存取或 static/readonly/const 修飾詞），取出修飾詞與名稱。</summary>
    [GeneratedRegex(@"^\s*(?<modifiers>(?:(?:private|public|protected|internal|static|readonly|const|volatile)\s+)+)[\w.]+(<[^;=]*>)?[\[\]?]*\s+(?<name>\w+)\s*(=[^;]*)?;\s*$")]
    private static partial Regex FieldDeclaration();

    [GeneratedRegex(@"\b(set|init)\s*;")]
    private static partial Regex AutoPropertySetter();

    /// <summary>型別名稱以 Context 結尾的參數（建構函式、主要建構函式或方法的參數）。</summary>
    [GeneratedRegex(@"[(,]\s*(\w+\.)*\w*Context\??\s+\w+\s*(?=[,)=])")]
    private static partial Regex InjectedContext();

    /// <summary>自己建立 DbContext：new XxxContext(...)、IDbContextFactory.CreateDbContext(Async)。</summary>
    [GeneratedRegex(@"\bnew\s+\w*Context\s*\(|\bCreateDbContext(Async)?\s*\(")]
    private static partial Regex CreatedContext();

    [GeneratedRegex(@"\block\s*\(|\bMonitor\.(Enter|TryEnter)\b|\bSemaphoreSlim\b|\bReaderWriterLock(Slim)?\b")]
    private static partial Regex Synchronization();

    [GeneratedRegex(@"\basync\b")]
    private static partial Regex AsyncKeyword();

    private static IEnumerable<string> LinesOf(AdvisedFinding item, IReadOnlyList<string> codeLines)
    {
        var start = Math.Max(item.StartLine, 1) - 1;
        var end = Math.Min(item.EndLine, codeLines.Count);
        return codeLines.Skip(start).Take(Math.Max(end - start, 0));
    }

    /// <summary>
    /// 「同步實作」「synchronous」「I/O 繫結」，或要求改為非同步（「應使用非同步程式設計」「標記為 async」「未使用 async/await」）；
    /// 不含「非同步」裡的「同步」。
    /// </summary>
    [GeneratedRegex(@"(?<!非)同步|\bsynchronous|I/O[ -]?(繫結|綁定|bound)|(改為|改成|應使用|應採用|標記為|未使用|未遵循|未採用)\s*(非同步|async)", RegexOptions.IgnoreCase)]
    private static partial Regex SynchronousClaim();

    [GeneratedRegex(@"\.Result\b|\.Wait\s*\(|GetAwaiter\(\)\s*\.GetResult\(\)|\bTask\.Wait(All|Any)\s*\(")]
    private static partial Regex TaskBlocking();

    [GeneratedRegex(@"\basync\s+(Task|ValueTask|void|IAsyncEnumerable)\b")]
    private static partial Regex AsyncModifier();

    [GeneratedRegex(@"\b(FromSql|FromSqlInterpolated|ExecuteSql|ExecuteSqlInterpolated|SqlQuery)(Async)?\s*(<[^>(]*>)?\s*\(\s*\$")]
    private static partial Regex InterpolatedEfSql();

    [GeneratedRegex(@"\b(FromSqlRaw|ExecuteSqlRaw|SqlQueryRaw)(Async)?\b")]
    private static partial Regex RawEfSql();

    /// <summary>static 但不是 readonly 或 const 的欄位宣告，取出欄位名稱。</summary>
    [GeneratedRegex(@"\bstatic\s+(?!readonly\b)(?:volatile\s+)?[\w.<>,\[\]?]+\s+(\w+)\s*(?:=(?!>)[^;]*)?;")]
    private static partial Regex MutableStaticField();
}
