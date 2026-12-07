using ReviewLens.Application.Knowledge;
using ReviewLens.Application.Reviews;
using ReviewLens.Application.Reviews.CreateReview;
using ReviewLens.Domain.Knowledge;
using ReviewLens.Domain.Reviews;
using DomainEvidence = ReviewLens.Domain.Reviews.EvidenceLevel;
using DomainSeverity = ReviewLens.Domain.Reviews.FindingSeverity;

namespace ReviewLens.UnitTests.Reviews;

/// <summary>LLM 回應的驗證規則（計畫書 9 步驟 8～9）。</summary>
public sealed class ReviewAdviceValidatorTests
{
    private const string Code = "line1\nline2\nline3\nline4\nline5\nline6";

    private static readonly KnowledgeSearchHit Hit = new(Guid.NewGuid(), Guid.NewGuid(), "Async", "Avoid async void", "...", "https://learn.microsoft.com/a", null, 0.8);

    private static readonly ReviewAdviceRequest Request = new(
        "A.cs",
        Code,
        [new LabeledDiagnostic("D1", new CodeDiagnostic("RL0001", "t", "Method 'Save' is async void", DomainSeverity.Warning, 2, 2, "Async", []))],
        [new LabeledEvidence("E1", Hit)]);

    private static readonly ReviewFinding Roslyn = new(
        new LineRange(2, 2), DomainSeverity.Warning, "Async", "Method 'Save' is async void", null, "RL0001", DomainEvidence.RoslynConfirmed, []);

    [Fact]
    public void RelevantCitation_IsGuidelineSupported()
    {
        var result = Validate([Finding(5, ["E1"])], score: 0.6);

        var finding = Assert.Single(result.Findings);
        Assert.Equal(DomainEvidence.GuidelineSupported, finding.Evidence);
        Assert.Equal(Hit.SourceUrl, Assert.Single(finding.References).Url);
        Assert.Null(finding.DiagnosticId);
    }

    [Fact]
    public void IrrelevantCitation_IsDropped_AndFindingNeedsHumanReview()
    {
        var result = Validate([Finding(5, ["E1"])], score: 0.3);

        var finding = Assert.Single(result.Findings);
        Assert.Equal(DomainEvidence.NeedsHumanReview, finding.Evidence);
        Assert.Empty(finding.References);
        Assert.Equal(1, result.Rejections.IrrelevantEvidence);
    }

    [Fact]
    public void NonexistentEvidenceLabel_IsCountedAsInvalid()
    {
        var result = Validate([Finding(5, ["E9", "D1"])], score: 0.9);

        Assert.Equal(DomainEvidence.NeedsHumanReview, Assert.Single(result.Findings).Evidence);
        Assert.Equal(2, result.Rejections.InvalidEvidence);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(3, 2)]
    [InlineData(6, 7)]
    public void OutOfRangeLines_AreDropped(int start, int end)
    {
        var result = Validate([Finding(start, [], end)], score: 0);

        Assert.Empty(result.Findings);
        Assert.Equal(1, result.Rejections.InvalidLines);
    }

    [Fact]
    public void RejectionTelemetry_RecordsReasonAndSafeMetadata()
    {
        var result = Validate([new AdvisedFinding(0, 0, "Warning", "Design", "模型訊息", "建議", [" E1 "])], score: 0);

        var rejection = Assert.Single(result.RejectionDetails);
        Assert.Equal(0, rejection.FindingIndex);
        Assert.Equal("InvalidLines", rejection.Reason);
        Assert.Equal(0, rejection.StartLine);
        Assert.Equal(0, rejection.EndLine);
        Assert.Equal("Design", rejection.Category);
        Assert.Equal(["E1"], rejection.EvidenceLabels);
    }

    [Fact]
    public void FindingsOverlappingRoslyn_OrRepeatingItsMessage_AreDuplicates()
    {
        var result = Validate(
            [Finding(2, []), Finding(5, [], message: "Method 'Save' is async void"), Finding(6, [])],
            score: 0);

        Assert.Equal(6, Assert.Single(result.Findings).Lines.Start);
        Assert.Equal(2, result.Rejections.Duplicates);
    }

    [Fact]
    public void FindingsOnAnInfoRoslynLine_CitingOtherDocuments_AreNotDuplicates_ButOnWarningLinesTheyAre()
    {
        var sqlHit = new KnowledgeSearchHit(Guid.NewGuid(), Guid.NewGuid(), "Secure Data Access", "Parameterized Commands and SQL Injection", "...",
            "https://learn.microsoft.com/dotnet/framework/data/adonet/secure-data-access", null, 0.8);
        var conventionsHit = new KnowledgeSearchHit(Guid.NewGuid(), Guid.NewGuid(), "C# coding conventions", "Implicitly typed local variables", "...",
            "https://learn.microsoft.com/dotnet/csharp/fundamentals/coding-style/coding-conventions", null, 0.8);
        var request = Request with { Evidence = [new LabeledEvidence("E1", sqlHit), new LabeledEvidence("E2", conventionsHit)] };
        var varFinding = new ReviewFinding(
            new LineRange(3, 3), DomainSeverity.Info, "Style", "Use the explicit type 'string' for 'sql'", null, "RL2003", DomainEvidence.RoslynConfirmed,
            [new FindingReference("C# coding conventions", conventionsHit.SourceUrl, null)]);
        AdvisedFinding[] findings =
        [
            Finding(3, ["E1"], message: "以字串串接組合 SQL，應使用參數化命令以防止 SQL Injection。"),
            Finding(3, ["E2"], message: "型別不明顯時應使用明確型別，不要使用 var。"),
            Finding(3, [], message: "這一行有問題。"),
            Finding(2, ["E1"], message: "async void 方法應改為傳回 Task。"),
            Finding(4, ["E1"], message: "應使用參數化命令以防止 SQL Injection。"),
        ];
        var injectionFinding = new ReviewFinding(
            new LineRange(4, 4), DomainSeverity.Warning, "Security", "Review if the query string passed to 'DbCommand.CommandText' accepts any user input",
            null, "CA2100", DomainEvidence.RoslynConfirmed, [new FindingReference("CA2100", "https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2100", null)]);

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), request, [varFinding, Roslyn, injectionFinding], new Dictionary<(int, string), double>());

        Assert.Equal("以字串串接組合 SQL，應使用參數化命令以防止 SQL Injection。", Assert.Single(result.Findings).Message);
        Assert.Equal(4, result.Rejections.Duplicates);
    }

    [Fact]
    public void VerbClaims_OnControllerActions_AreRejected_ButNotOnOtherMethods()
    {
        CodeDeclaration[] declarations =
        [
            new("Details", DeclarationKind.Method, 1, IsControllerAction: true),
            new("Profile", DeclarationKind.Method, 2, IsControllerAction: true),
            new("Details", DeclarationKind.Method, 3),
            new("Details", DeclarationKind.Method, 4, IsControllerAction: true),
        ];
        AdvisedFinding[] findings =
        [
            Finding(1, [], message: "方法名稱應為動詞或動詞片語，但 'Details' 是名詞。"),
            Finding(2, [], message: "方法名稱應為動詞或動詞片語，但 'Profile' 是名詞。"),
            Finding(3, [], message: "方法名稱應為動詞或動詞片語，但 'Details' 是名詞。"),
            Finding(4, [], message: "'Details' 沒有檢查參數是否為 null。"),
        ];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), Request, [], new Dictionary<(int, string), double>(), declarations);

        Assert.Equal([3, 4], result.Findings.Select(f => f.Lines.Start).ToList());
        Assert.Equal(2, result.Rejections.CompliantNames);
    }

    [Fact]
    public void BooleanPropertyClaims_OnNonBooleanProperties_AreRejected()
    {
        CodeDeclaration[] declarations =
        [
            new("Expires", DeclarationKind.Property, 1, TypeName: "bool"),
            new("ExpiresAt", DeclarationKind.Property, 2, TypeName: "DateTime"),
            new("IsActive", DeclarationKind.Property, 3, TypeName: "string"),
        ];
        AdvisedFinding[] findings =
        [
            Finding(1, [], message: "布林屬性應使用肯定詞組命名。屬性 Expires 未遵循此規則。"),
            Finding(2, [], message: "布林屬性應使用肯定詞組命名。屬性 ExpiresAt 未遵循此規則。"),
            Finding(3, [], message: "IsActive 看起來像布林屬性，但型別是 string。"),
        ];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), Request, [], new Dictionary<(int, string), double>(), declarations);

        Assert.Equal([1, 3], result.Findings.Select(f => f.Lines.Start).ToList());
        Assert.Equal(1, result.Rejections.CompliantNames);
    }

    [Fact]
    public void AuthorizeClaims_OnActionsThatAlreadyRequireAuthorization_AreRejected()
    {
        CodeDeclaration[] declarations =
        [
            new("AccountController", DeclarationKind.Type, 1, TypeName: "Controller", RequiresAuthorization: true),
            new("Login", DeclarationKind.Method, 2, IsControllerAction: true),
            new("Logout", DeclarationKind.Method, 3, IsControllerAction: true, RequiresAuthorization: true),
            new("Delete", DeclarationKind.Method, 4, IsControllerAction: true, RequiresAuthorization: true),
            new("Export", DeclarationKind.Method, 5, IsControllerAction: true),
        ];
        AdvisedFinding[] findings =
        [
            Finding(3, [], message: "Logout 動作未明確標示需要授權，建議加上 [Authorize] 屬性以符合規範。"),
            Finding(1, [], message: "AccountController 應加上 [Authorize]。"),
            Finding(4, [], message: "Delete 應加上 [Authorize(Roles = \"Admin\")]，只允許管理員刪除。"),
            Finding(5, [], message: "Export 沒有 [Authorize]，任何人都能匯出資料。"),
            Finding(2, [], message: "Login 應加上 [Authorize]。"),
        ];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), Request, [], new Dictionary<(int, string), double>(), declarations);

        Assert.Equal([4, 5, 2], result.Findings.Select(f => f.Lines.Start).ToList());
        Assert.Equal(2, result.Rejections.CompliantNames);
    }

    [Fact]
    public void ClaimsThatNameNoIdentifier_UseTheCheckedIdentifier()
    {
        CodeDeclaration[] declarations =
        [
            new("Details", DeclarationKind.Method, 1, IsControllerAction: true),
            new("Details", DeclarationKind.Method, 2),
        ];
        AdvisedFinding[] findings =
        [
            new(1, 1, "Info", "Names of Methods", "方法名稱應為動詞或動詞片語。", null, [], Identifier: "Details"),
            new(2, 2, "Info", "Names of Methods", "方法名稱應為動詞或動詞片語。", null, [], Identifier: "Details"),
            new(1, 1, "Info", "Names of Methods", "方法名稱應為動詞或動詞片語。", null, []),
        ];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), Request, [], new Dictionary<(int, string), double>(), declarations);

        Assert.Equal([2, 1], result.Findings.Select(f => f.Lines.Start).ToList());
        Assert.Equal(1, result.Rejections.CompliantNames);
    }

    [Fact]
    public void NamingCasingFindings_AreRejected_OtherNamingFindingsAreKept()
    {
        var result = Validate(
            [
                Finding(3, [], message: "參數名稱應使用駝式命名法 (camelCase)。"),
                Finding(4, [], message: "Class name should be in PascalCase"),
                Finding(5, [], message: "方法名稱應該是動詞，例如 GetDescription。"),
                Finding(6, [], message: "類別名稱不應加上前綴 C。"),
            ],
            score: 0);

        Assert.Equal([5, 6], result.Findings.Select(f => f.Lines.Start).ToList());
        Assert.Equal(2, result.Rejections.NamingCasing);
        Assert.Equal(2, result.Rejections.RejectedFindings);
    }

    [Fact]
    public void NameClaims_ContradictingTheDeclaration_AreRejected()
    {
        CodeDeclaration[] declarations =
        [
            new("Permissions", DeclarationKind.Enum, 1, IsFlagsEnum: true),
            new("PermissionFlags", DeclarationKind.Enum, 2, IsFlagsEnum: true),
            new("Color", DeclarationKind.Enum, 3),
            new("SaveAsync", DeclarationKind.Method, 4),
            new("OrderRejected", DeclarationKind.Type, 5),
            new("OrderRejectedException", DeclarationKind.Type, 6),
        ];
        AdvisedFinding[] findings =
        [
            Finding(1, [], message: "旗標列舉 'Permissions' 應使用複數名稱。"),
            Finding(2, [], message: "旗標列舉不應使用 Flags 後綴，應使用複數名稱，例如 Permissions。"),
            Finding(3, [], message: "一般列舉應使用單數名稱。"),
            Finding(4, [], message: "非同步方法名稱應以 'Async' 結尾。"),
            Finding(5, [], message: "例外類別名稱應以 Exception 結尾。"),
            Finding(6, [], message: "'OrderRejectedException' 不應使用 Ex 後綴。"),
            Finding(3, [], message: "該列舉包含位欄位（flags），應使用複數型別名稱。"),
        ];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), Request, [], new Dictionary<(int, string), double>(), declarations);

        Assert.Equal([2, 5, 6], result.Findings.Select(f => f.Lines.Start).ToList());
        Assert.Equal(4, result.Rejections.CompliantNames);
        Assert.Equal(4, result.Rejections.RejectedFindings);
    }

    [Fact]
    public void SingularClaims_OnPluralNonFlagsEnum_AreKept_EvenWhenMentioningBitFields()
    {
        CodeDeclaration[] declarations = [new("DeliverySpeeds", DeclarationKind.Enum, 1)];
        AdvisedFinding[] findings =
        [
            Finding(1, [], message: "一般列舉應使用單數名稱；'DeliverySpeeds' 使用複數，但不是位欄位（flags）列舉。"),
        ];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), Request, [], new Dictionary<(int, string), double>(), declarations);

        Assert.Equal([1], result.Findings.Select(f => f.Lines.Start).ToList());
    }

    [Fact]
    public void BaseTypeSuffixClaims_AreRejected_WhenTheNameAlreadyHasTheSuffix()
    {
        CodeDeclaration[] declarations =
        [
            new("EncryptedDataStream", DeclarationKind.Type, 1, TypeName: "MemoryStream"),
            new("EncryptedData", DeclarationKind.Type, 2, TypeName: "MemoryStream"),
            new("OrderCollection", DeclarationKind.Type, 3, TypeName: "IEnumerable"),
            new("OrderCollection", DeclarationKind.Type, 3, TypeName: "IDisposable"),
            new("OrderPlacedArgs", DeclarationKind.Type, 4, TypeName: "EventArgs"),
            new("DataStream", DeclarationKind.Type, 5, TypeName: "Exception"),
        ];
        AdvisedFinding[] findings =
        [
            Finding(1, [], message: "派生類別的名稱建議以基底類別名稱結尾，以清楚表達繼承關係。"),
            Finding(2, [], message: "類別名稱 'EncryptedData' 未以 'Stream' 為後綴。"),
            Finding(3, [], message: "實作 IEnumerable 的類別應加上 Collection 後綴。"),
            Finding(4, [], message: "類別名稱應以基底類別名稱結尾。"),
            Finding(5, [], message: "類別名稱應以基底類別名稱結尾。"),
        ];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), Request, [], new Dictionary<(int, string), double>(), declarations);

        Assert.Equal([2, 4, 5], result.Findings.Select(f => f.Lines.Start).ToList());
        Assert.Equal(2, result.Rejections.CompliantNames);
    }

    [Theory]
    [InlineData("MemoryStream", "Stream")]
    [InlineData("ArgumentException", "Exception")]
    [InlineData("EventArgs", "EventArgs")]
    [InlineData("IDictionary", "Dictionary")]
    [InlineData("IList", "Collection")]
    [InlineData("TextReader", "Reader")]
    [InlineData("ControllerBase", "Controller")]
    [InlineData("Base", "Base")]
    [InlineData("IDisposable", null)]
    public void ExpectedSuffix_FollowsCommonTypeGuidelines(string baseType, string? expected) =>
        Assert.Equal(expected, ReviewAdviceValidator.ExpectedSuffix(baseType));

    [Fact]
    public void EventTenseAndConventionalParameterClaims_AreRejected()
    {
        CodeDeclaration[] declarations =
        [
            new("Completed", DeclarationKind.Event, 1),
            new("Completion", DeclarationKind.Event, 2),
            new("AfterLoaded", DeclarationKind.Event, 3),
            new("value", DeclarationKind.Parameter, 4),
            new("min", DeclarationKind.Parameter, 4),
            new("str", DeclarationKind.Parameter, 5),
            new("value", DeclarationKind.Parameter, 6),
        ];
        AdvisedFinding[] findings =
        [
            Finding(1, [], message: "事件名稱應為動詞或動詞片語，但 'Completed' 是過去分詞。"),
            Finding(2, [], message: "事件名稱 'Completion' 是名詞，應使用動詞，例如 Completed。"),
            Finding(3, [], message: "事件 'AfterLoaded' 不應使用 After 前綴，應使用動詞的過去式。"),
            Finding(4, [], message: "參數名稱 'value' 過於通用，未能反映其具體含義。"),
            Finding(5, [], message: "參數名稱 'str' 過於通用，應依意義命名。"),
            Finding(6, [], message: "'value' 應先檢查是否為 null。"),
        ];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), Request, [], new Dictionary<(int, string), double>(), declarations);

        Assert.Equal([2, 3, 5, 6], result.Findings.Select(f => f.Lines.Start).ToList());
        Assert.Equal(2, result.Rejections.CompliantNames);
    }

    [Fact]
    public void GenericNameClaims_OnIdParameter_AreRejected()
    {
        CodeDeclaration[] declarations =
        [
            new("id", DeclarationKind.Parameter, 1, TypeName: "int"),
            new("id", DeclarationKind.Parameter, 2, TypeName: "int"),
            new("userId", DeclarationKind.Parameter, 3, TypeName: "int"),
            new("id", DeclarationKind.Parameter, 4, TypeName: "int"),
        ];
        AdvisedFinding[] findings =
        [
            Finding(1, [], message: "參數名稱 'id' 過於通用，未根據其含義命名。"),
            Finding(2, [], message: "參數名稱 'id' 僅是通用縮寫，未根據參數的具體含義命名。"),
            Finding(3, [], message: "參數名稱 'userId' 過於通用，未根據其含義命名。"),
            Finding(4, [], message: "'id' 應先檢查是否大於 0。"),
        ];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), Request, [], new Dictionary<(int, string), double>(), declarations);

        Assert.Equal([3, 4], result.Findings.Select(f => f.Lines.Start).ToList());
        Assert.Equal(2, result.Rejections.CompliantNames);
    }

    [Theory]
    [InlineData("to", "參數名稱 'to' 未能清楚表達參數的意義，建議使用更具描述性的名稱。")]
    [InlineData("message", "參數名稱 'message' 過於通用，未能體現參數的具體含義。")]
    [InlineData("text", "參數名稱 'text' 過於通用，未能清楚表達參數的具體含義或上下文。")]
    [InlineData("path", "參數名稱 'path' 過於通用，未能清楚表達其含義。")]
    [InlineData("buffer", "參數名稱 'buffer' 僅描述了資料結構，未反映其語義含義。")]
    [InlineData("i", "參數名稱 'i' 未能反映其含義，僅是通用的迭代變數名稱。")]
    [InlineData("name", "參數名稱 'name' 過於通用，未能反映其具體含義。")]
    [InlineData("options", "參數名稱 'options' 過於通用，未能反映其具體含義。")]
    [InlineData("min", "參數名稱 'min' 過於簡略，未能清晰表達其具體含義。")]
    [InlineData("values", "參數名稱 'values' 僅描述了資料的集合，未明確表達其語義含義。")]
    public void GenericNameClaims_OnBclConventionalParameters_AreRejected(string name, string message)
    {
        CodeDeclaration[] declarations = [new(name, DeclarationKind.Parameter, 1, TypeName: "string")];
        AdvisedFinding[] findings = [Finding(1, [], message: message)];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), Request, [], new Dictionary<(int, string), double>(), declarations);

        Assert.Empty(result.Findings);
        Assert.Equal(1, result.Rejections.CompliantNames);
    }

    [Fact]
    public void GenericNameClaims_OnParameterNamedAfterProperty_AreRejected()
    {
        CodeDeclaration[] declarations =
        [
            new("number", DeclarationKind.Parameter, 1, TypeName: "int"),
            new("quantity", DeclarationKind.Parameter, 2, TypeName: "int"),
            new("Number", DeclarationKind.Property, 3, TypeName: "int"),
        ];
        AdvisedFinding[] findings =
        [
            Finding(1, [], message: "參數名稱 'number' 過於通用，未能清楚表達其含義（例如訂單編號）。"),
            Finding(2, [], message: "參數名稱 'quantity' 過於通用，未能清楚表達其含義。"),
        ];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), Request, [], new Dictionary<(int, string), double>(), declarations);

        Assert.Equal([2], result.Findings.Select(f => f.Lines.Start).ToList());
        Assert.Equal(1, result.Rejections.CompliantNames);
    }

    [Fact]
    public void VerbClaims_OnAffirmativeBooleanProperties_AreRejected()
    {
        CodeDeclaration[] declarations =
        [
            new("CanResize", DeclarationKind.Property, 1, TypeName: "bool"),
            new("IsVisible", DeclarationKind.Property, 2, TypeName: "bool"),
            new("CanResize", DeclarationKind.Property, 3, TypeName: "string"),
            new("Expires", DeclarationKind.Property, 4, TypeName: "bool"),
            new("CanResize", DeclarationKind.Property, 5, TypeName: "bool"),
        ];
        AdvisedFinding[] findings =
        [
            Finding(1, [], message: "屬性名稱應使用名詞、名詞片語或形容詞。'CanResize' 是動詞片語，不符合規範。"),
            Finding(2, [], message: "屬性 IsVisible 使用了動詞 Is，應改用形容詞。"),
            Finding(3, [], message: "屬性名稱應使用名詞，但 'CanResize' 是動詞片語。"),
            Finding(4, [], message: "屬性名稱應使用名詞，但 'Expires' 是動詞。"),
            Finding(5, [], message: "屬性名稱 'CanResize' 不夠具體，應說明調整的對象。"),
        ];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), Request, [], new Dictionary<(int, string), double>(), declarations);

        Assert.Equal([3, 4, 5], result.Findings.Select(f => f.Lines.Start).ToList());
        Assert.Equal(2, result.Rejections.CompliantNames);
    }

    [Fact]
    public void PartOfSpeechClaims_OnAffirmativeBooleanProperties_AreRejected_ButNegationClaimsAreNot()
    {
        CodeDeclaration[] declarations =
        [
            new("IsVisible", DeclarationKind.Property, 1, TypeName: "bool"),
            new("CanResize", DeclarationKind.Property, 2, TypeName: "bool"),
            new("IsNotVisible", DeclarationKind.Property, 3, TypeName: "bool"),
            new("IsActive", DeclarationKind.Property, 4, TypeName: "bool"),
        ];
        AdvisedFinding[] findings =
        [
            Finding(1, [], message: "屬性名稱應使用名詞、名詞片語或形容詞。'IsVisible' 是一個肯定句式的片語，而非單純的名詞或名詞片語。"),
            Finding(2, [], message: "屬性名稱應使用名詞、名詞片語或形容詞。'CanResize' 是一個表示能力的肯定句式片語，不符合要求。"),
            Finding(3, [], message: "屬性名稱應使用名詞或形容詞，'IsNotVisible' 是否定說法，應改為肯定的 IsVisible。"),
            Finding(4, [], message: "屬性名稱 'IsActive' 不是名詞，而且是否定意義的反向寫法。"),
        ];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), Request, [], new Dictionary<(int, string), double>(), declarations);

        Assert.Equal([3, 4], result.Findings.Select(f => f.Lines.Start).ToList());
        Assert.Equal(2, result.Rejections.CompliantNames);
    }

    [Fact]
    public void AdjectiveClaims_OnInterfaceNames_AreRejected_UnlessTheNameIsCalledAVerb()
    {
        CodeDeclaration[] declarations =
        [
            new("IConverter", DeclarationKind.Interface, 1),
            new("IProcessOrders", DeclarationKind.Interface, 2),
            new("Converter", DeclarationKind.Type, 3),
            new("IConverter", DeclarationKind.Interface, 4),
            new("IConverter", DeclarationKind.Interface, 5),
        ];
        AdvisedFinding[] findings =
        [
            Finding(1, [], message: "介面名稱應使用形容詞片語，或偶爾使用名詞/名詞片語。'IConverter' 是名詞形式，這可能表示該類型應為抽象類別而非介面。")
                with { Suggestion = "考慮將介面命名改為形容詞片語（例如 'IConvertible'）。" },
            Finding(2, [], message: "介面 'IProcessOrders' 是動詞片語，應使用形容詞片語或名詞。"),
            Finding(3, [], message: "'Converter' 應使用形容詞片語。"),
            Finding(4, [], message: "介面 'IConverter' 缺少 XML 文件註解。"),
            Finding(5, [], message: "介面名稱 'IConverter' 是名詞（動詞轉名詞），不符合建議的形容詞片語命名規範，且可能表示該類型應為抽象類別而非介面。")
                with { Suggestion = "考慮將介面名稱改為形容詞片語（例如 'IConvertible'）。" },
        ];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), Request, [], new Dictionary<(int, string), double>(), declarations);

        Assert.Equal([2, 3, 4], result.Findings.Select(f => f.Lines.Start).ToList());
        Assert.Equal(2, result.Rejections.CompliantNames);
    }

    [Theory]
    [InlineData("請考慮在等待的任務上呼叫 ConfigureAwait。", true)]
    [InlineData("變數 'client' 的型別無法從右側明確看出，應使用明確型別宣告。", true)]
    [InlineData("變數 'token' 的型別不明確，無法從右側直接看出。", true)]
    [InlineData("註解應放在單獨的一行，而不是在程式碼行的末尾。", true)]
    [InlineData("Use the language keyword 'string' instead of String.", true)]
    [InlineData("不要用 .Result 阻塞等待，改用 await（必要時加上 ConfigureAwait(false)）。", false)]
    [InlineData("此程式碼使用字串插值將外部輸入嵌入 SQL 指令。", false)]
    [InlineData("這段註解與程式碼不一致，描述的是舊的行為。", false)]
    public void ClaimsCoveredByRoslynConventionRules_AreTreatedAsDuplicates(string message, bool expected) =>
        Assert.Equal(expected, ReviewAdviceValidator.RestatesRoslynConvention(message));

    [Fact]
    public void NamingClaims_OnLambdaParametersAndInheritedNames_AreRejected()
    {
        CodeDeclaration[] declarations =
        [
            new("x", DeclarationKind.Parameter, 1, IsLambdaParameter: true),
            new("OnModelCreating", DeclarationKind.Method, 2, IsOverride: true),
            new("modelBuilder", DeclarationKind.Parameter, 2, TypeName: "ModelBuilder", IsOverride: true),
            new("Apply", DeclarationKind.Method, 3),
            new("data", DeclarationKind.Parameter, 3, TypeName: "string"),
            new("x", DeclarationKind.Parameter, 4, IsLambdaParameter: true),
        ];
        AdvisedFinding[] findings =
        [
            Finding(1, [], message: "參數名稱 'x' 缺乏含義，未反映其類型或用途。"),
            Finding(2, [], message: "方法名稱應為動詞或動詞片語。"),
            Finding(2, [], message: "參數名稱 'modelBuilder' 基於類型而非意義，不符合指南要求。"),
            Finding(3, [], message: "參數名稱 'data' 過於籠統，請依意義命名。"),
            Finding(4, [], message: "在 lambda 中存取 x.Items 會在迴圈內執行查詢。"),
        ];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), Request, [], new Dictionary<(int, string), double>(), declarations);

        Assert.Equal([3, 4], result.Findings.Select(f => f.Lines.Start).ToList());
        Assert.Equal(3, result.Rejections.CompliantNames);
    }

    [Fact]
    public void ClaimsOnTestMethodsEntryPointsAndNounHeadedTypes_AreRejected()
    {
        CodeDeclaration[] declarations =
        [
            new("ShouldCreateItem", DeclarationKind.Method, 1, IsTestMethod: true),
            new("Main", DeclarationKind.Method, 2, IsOverride: true),
            new("args", DeclarationKind.Parameter, 2, TypeName: "string", IsOverride: true),
            new("EnableAuthenticatorViewModel", DeclarationKind.Type, 3),
            new("ValidateInput", DeclarationKind.Type, 4),
            new("LoadOrders", DeclarationKind.Method, 5),
        ];
        AdvisedFinding[] findings =
        [
            Finding(1, [], message: "非同步方法名稱應加上 \"Async\" 後綴。"),
            Finding(2, [], message: "參數名稱 'args' 僅是 'arguments' 的縮寫。"),
            Finding(3, [], message: "類別名稱應使用名詞或名詞片語，但 'EnableAuthenticatorViewModel' 以動詞 'Enable' 開頭。"),
            Finding(4, [], message: "類別名稱應使用名詞或名詞片語，但 'ValidateInput' 是動詞片語。"),
            Finding(5, [], message: "非同步方法名稱應加上 \"Async\" 後綴。"),
            Finding(6, [], message: "方法名稱應為動詞或動詞片語，參數名稱 'args' 是縮寫。"),
        ];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), Request, [], new Dictionary<(int, string), double>(), declarations);

        Assert.Equal([4, 5], result.Findings.Select(f => f.Lines.Start).ToList());
        Assert.Equal(4, result.Rejections.CompliantNames);
    }

    [Fact]
    public void GeneralCatchClaims_OnCatchBlocksThatRethrow_AreRejected()
    {
        var request = Request with
        {
            Code = "try { Run(); }\ncatch (Exception ex)\n{\n    Log(ex);\n    throw;\n}\ncatch (Exception) { return 0; }",
        };
        AdvisedFinding[] findings =
        [
            Finding(2, [], message: "僅捕獲可以適當處理的例外狀況；避免捕獲一般例外狀況。"),
            Finding(7, [], message: "避免捕獲一般例外狀況（System.Exception）。"),
        ];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), request, [], new Dictionary<(int, string), double>(), []);

        Assert.Equal([7], result.Findings.Select(f => f.Lines.Start).ToList());
        Assert.Equal(1, result.Rejections.CompliantNames);
    }

    [Fact]
    public void GeneralCatchClaims_OnCatchBlocksThatWrapTheException_AreRejected()
    {
        var request = Request with
        {
            Code = """
                try { Load(); }
                catch (Exception exception)
                {
                    throw new ImportFailedException(
                        $"無法匯入 {path}。", exception);
                }
                try { Save(); }
                catch (Exception exception)
                {
                    throw new InvalidOperationException("儲存失敗。");
                }
                """,
        };
        AdvisedFinding[] findings =
        [
            Finding(2, [], message: "捕獲了未過濾的通用例外 (System.Exception)，這違反了僅捕獲可適當處理例外的規範。"),
            Finding(8, [], message: "避免捕獲一般例外狀況（System.Exception）。"),
        ];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), request, [], new Dictionary<(int, string), double>(), []);

        // 包裝並傳入原本的例外：沒有吞掉例外，捨棄。丟出新例外卻沒有傳入原本的例外：原本的例外資訊遺失，保留。
        Assert.Equal([8], result.Findings.Select(f => f.Lines.Start).ToList());
    }

    [Fact]
    public void BaseNameSuffixClaims_WhenTheNameEndsWithThePluralSuffix_AreRejected()
    {
        CodeDeclaration[] declarations = [new("CreateTodoItemTests", DeclarationKind.Type, 1, TypeName: "TestBase")];
        AdvisedFinding[] findings = [Finding(1, [], message: "建議將衍生類別的名稱結尾設為基底類別的名稱。")];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), Request, [], new Dictionary<(int, string), double>(), declarations);

        Assert.Empty(result.Findings);
    }

    [Fact]
    public void SpecificExceptionClaims_OnStandardExceptions_AreRejected()
    {
        var request = Request with
        {
            Code = "throw new InvalidOperationException(\"Already completed.\");\nthrow new Exception(\"Failed.\");\nthrow new System.ArgumentOutOfRangeException(nameof(x));\nreturn x;\nline5\nline6",
        };
        AdvisedFinding[] findings =
        [
            Finding(1, [], message: "應使用更具體的例外類型（如 ArgumentException）來提供有意義的錯誤訊息，而非通用的 InvalidOperationException。"),
            Finding(2, [], message: "應使用更具體的例外類型來提供有意義的錯誤訊息。"),
            Finding(3, [], message: "Use a more specific exception type."),
            Finding(4, [], message: "應使用更具體的例外類型。"),
        ];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), request, [], new Dictionary<(int, string), double>(), []);

        Assert.Equal([2, 4], result.Findings.Select(f => f.Lines.Start).ToList());
        Assert.Equal(2, result.Rejections.CompliantNames);
    }

    [Fact]
    public void BaseNameSuffixClaims_OnInterfacesAndLayerSupertypes_AreRejected()
    {
        CodeDeclaration[] declarations =
        [
            new("Device", DeclarationKind.Type, 1, TypeName: "BaseEntity"),
            new("AspNetPasswordService", DeclarationKind.Type, 2, TypeName: "IPasswordService"),
            new("ConsoleOutput", DeclarationKind.Type, 3, TypeName: "TextWriter"),
            new("DatabaseRecord", DeclarationKind.Type, 4, TypeName: "DatabaseObject"),
        ];
        AdvisedFinding[] findings =
        [
            Finding(1, [], message: "建議考慮將衍生類別的名稱以基底類別的名稱結尾。"),
            Finding(2, [], message: "類別名稱未以基底介面或類別的名稱結尾。"),
            Finding(3, [], message: "建議將衍生類別的名稱以基底類別的名稱結尾，例如 ConsoleWriter。"),
            Finding(4, [], message: "建議將衍生類別的名稱以基底類別的名稱結尾。"),
        ];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), Request, [], new Dictionary<(int, string), double>(), declarations);

        Assert.Equal([3, 4], result.Findings.Select(f => f.Lines.Start).ToList());
        Assert.Equal(2, result.Rejections.CompliantNames);
    }

    [Fact]
    public void WordOrderClaims_ThatReorderANounNounName_AreRejected()
    {
        CodeDeclaration[] declarations =
        [
            new("ShipmentStatus", DeclarationKind.Enum, 1),
            new("AlignmentHorizontal", DeclarationKind.Property, 2, TypeName: "int"),
            new("HorizontalAlignment", DeclarationKind.Property, 3, TypeName: "int"),
            new("OrderStatus", DeclarationKind.Enum, 4),
        ];
        AdvisedFinding[] findings =
        [
            Finding(1, [], message: "識別符的名稱可讀性較差，建議使用更符合英文語序的名稱。")
                with { Suggestion = "考慮將名稱改為 'StatusShipment' 或其他更易於閱讀的形式。" },
            Finding(2, [], message: "屬性名稱 'AlignmentHorizontal' 可讀性較差。")
                with { Suggestion = "改為 'HorizontalAlignment'。" },
            Finding(3, [], message: "名稱可讀性較差，建議將修飾詞放在名詞之後。")
                with { Suggestion = "改為 'AlignmentHorizontal'。" },
            Finding(4, [], message: "名稱可讀性較差。") with { Suggestion = "改為更具描述性的名稱，例如 'OrderLifecycleStatus'。" },
        ];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), Request, [], new Dictionary<(int, string), double>(), declarations);

        Assert.Equal([2, 4], result.Findings.Select(f => f.Lines.Start).ToList());
        Assert.Equal(2, result.Rejections.CompliantNames);
    }

    [Theory]
    [InlineData("類別名稱應使用名詞或名詞片語，但 'CountWords' 是動詞片語。", 3, true)]
    [InlineData("類別名稱應使用名詞或名詞片語，而非動詞片語。", 3, true)]
    [InlineData("屬性名稱應使用名詞、名詞片語或形容詞。'GetCount' 是動詞片語，不符合此規範。", 5, true)]
    [InlineData("方法名稱應為動詞或動詞片語，但 'WordCounter' 是名詞。", 1, true)]
    [InlineData("類別名稱應使用名詞或名詞片語，但 'CountWords' 是動詞片語。", 1, false)]
    [InlineData("方法名稱應為動詞或動詞片語，但 'CountWords' 是名詞。", 3, false)]
    [InlineData("屬性名稱應使用名詞、名詞片語或形容詞。'Count' 是動詞。", 4, false)]
    [InlineData("型別參數名稱應以 'T' 為前綴。", 1, false)]
    [InlineData("類別名稱應使用名詞或名詞片語，但 'CountWords' 是動詞片語。", 2, false)]
    [InlineData("參數名稱 'text' 太籠統。", 3, false)]
    [InlineData("'CountWords' 是動詞片語。", 3, false)]
    public void KindClaims_ThatDoNotMatchTheNamedDeclaration_AreRejected(string message, int line, bool rejected)
    {
        CodeDeclaration[] declarations =
        [
            new("WordCounter", DeclarationKind.Type, 1),
            new("CountWords", DeclarationKind.Method, 3),
            new("text", DeclarationKind.Parameter, 3, TypeName: "string"),
            new("Count", DeclarationKind.Property, 4, TypeName: "int"),
            new("GetCount", DeclarationKind.Method, 5),
        ];

        Assert.Equal(rejected, ReviewAdviceValidator.MisstatesDeclarationKind(message, Finding(line, [], message: message), declarations));
    }

    [Theory]
    [InlineData("IsVisible", true)]
    [InlineData("CanSeek", true)]
    [InlineData("HasItems", true)]
    [InlineData("Island", false)]
    [InlineData("Hash", false)]
    [InlineData("Is", false)]
    [InlineData("IsNotVisible", false)]
    [InlineData("HasNoItems", false)]
    [InlineData("IsNoticeable", true)]
    public void IsAffirmativePhrase_RequiresAPrefixFollowedByAWord(string name, bool expected) =>
        Assert.Equal(expected, ReviewAdviceValidator.IsAffirmativePhrase(name));

    [Theory]
    [InlineData("識別符名稱中使用了縮寫 'Html'，違反了不使用縮寫或簡寫的規範。", null, true)]
    [InlineData("識別符名稱 'Sms' 使用了縮寫。", "改為 'ShortMessageService'。", true)]
    [InlineData("'HtmlEncoder' 的 HTML 是縮寫。", null, true)]
    [InlineData("類別名稱 'HtmlEncoder' 使用了縮寫 'Html'。", "請將 'Html' 替換為完整的名稱，例如 'HyperTextMarkup' 或 'Markup'。", true)]
    [InlineData("參數名稱 'db' 使用了縮寫，不符合不使用縮寫的規範。", null, true)]
    [InlineData("識別符名稱使用了縮寫。", "將 'Cust' 改為 'Customer'。", false)]
    [InlineData("識別符名稱 'GetCustAddr' 使用了縮寫 'Cust' 和 'Addr'。", null, false)]
    [InlineData("'Html' 和 'Cust' 都是縮寫。", null, false)]
    [InlineData("識別符名稱 'GetCustAddr' 使用了縮寫。", null, false)]
    [InlineData("'Html' 不夠具體。", null, false)]
    public void AbbreviationClaims_OnlyAboutAcceptedAcronyms_AreRejected(string message, string? suggestion, bool rejected)
    {
        var item = Finding(1, [], message: message) with { Suggestion = suggestion };

        Assert.Equal(rejected, ReviewAdviceValidator.OnlyFlagsAcceptedAcronyms(item, message));
    }

    [Theory]
    // 提不出完整拼法：點名的是完整單字（Token、Unit）或公認的縮寫（Cors、Base64），捨棄。
    [InlineData("識別字名稱中使用了縮寫 'Token'。", "將 'Token' 替換為完整的單字，例如 'AuthenticationToken' 或 'SecurityToken'。", true)]
    [InlineData("識別字名稱中使用了縮寫 'Cors'。", "請將 'Cors' 替換為完整的 'CrossOriginResourceSharing'。", true)]
    [InlineData("屬性名稱包含縮寫 'Base64'。", "請將 'ImageBase64' 改為 'ImageData' 或 'ImageContent'。", true)]
    [InlineData("識別字名稱中使用了縮寫 'Unit'。", "將 'Unit' 替換為完整的單字，例如 'UnitTest' 或 'Testing'。", true)]
    // 有完整拼法：縮寫的字母依序出現在更長的單字中，保留。
    [InlineData("識別字名稱中使用了縮寫 'Ttl'。", "請將 'CalcTtl' 改為 'CalculateTotal'。", false)]
    [InlineData("參數名稱 'amt' 使用了縮寫。", "請將 'amt' 改為完整的單字 'amount'。", false)]
    [InlineData("型別名稱 'GuestAuthController' 使用了縮寫 'Auth'。", "將 'Auth' 替換為完整的 'Authentication'。", false)]
    [InlineData("識別符名稱 'GetCustAddr' 使用了縮寫。", "請將 'GetCustAddr' 改為 'GetCustomerAddress'。", false)]
    // 型別名稱的縮寫（str → string、obj → object）：建議只寫新名稱，仍保留。
    [InlineData("變數名稱 'strName' 使用了縮寫 'str'。", "請將 'strName' 改為 'name' 或 'fullName'。", false)]
    [InlineData("參數名稱使用了縮寫 'obj'。", "請改為 'customer'。", false)]
    // 沒有建議或沒有點名縮寫：無從判斷，保留。
    [InlineData("識別字名稱中使用了縮寫 'Token'。", null, false)]
    [InlineData("識別符名稱使用了縮寫。", "請使用完整的單字。", false)]
    public void AbbreviationClaims_WithoutAnExpansion_AreRejected(string message, string? suggestion, bool rejected)
    {
        var item = Finding(1, [], message: message) with { Suggestion = suggestion };

        Assert.Equal(rejected, ReviewAdviceValidator.ClaimsAbbreviationWithoutExpansion(item, message));
    }

    [Fact]
    public void GenericNameClaims_OnParametersNamedAfterTheirType_AreRejected()
    {
        CodeDeclaration[] declarations =
        [
            new("request", DeclarationKind.Parameter, 1, TypeName: "CreateUserRequest"),
            new("data", DeclarationKind.Parameter, 2, TypeName: "string"),
        ];
        AdvisedFinding[] findings =
        [
            Finding(1, [], message: "參數名稱 'request' 過於通用，未反映其具體含義。"),
            Finding(2, [], message: "參數名稱 'data' 過於通用，未反映其具體含義。"),
        ];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), Request, [], new Dictionary<(int, string), double>(), declarations);

        Assert.Equal([2], result.Findings.Select(f => f.Lines.Start).ToList());
    }

    [Fact]
    public void TypeNamedFieldClaims_AreRejectedForMeaningfulTypes_ButKeptForBuiltInTypes()
    {
        CodeDeclaration[] declarations =
        [
            new("_redisCacheClient", DeclarationKind.Field, 1, TypeName: "IRedisCacheClient"),
            new("s_timeProvider", DeclarationKind.Field, 2, TypeName: "TimeProvider"),
            new("_str", DeclarationKind.Field, 3, TypeName: "string"),
        ];
        AdvisedFinding[] findings =
        [
            Finding(1, [], message: "欄位名稱應基於其含義而非類型。當前名稱包含型別後綴 \"Client\"。"),
            Finding(2, [], message: "欄位名稱應反映意義，而不是型別。"),
            Finding(3, [], message: "欄位名稱 '_str' 以型別命名，未反映其含義。"),
        ];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), Request, [], new Dictionary<(int, string), double>(), declarations);

        Assert.Equal([3], result.Findings.Select(f => f.Lines.Start).ToList());
    }

    [Fact]
    public void NamedByTypeClaims_OnParametersNotResemblingTheirType_AreRejected()
    {
        CodeDeclaration[] declarations =
        [
            new("message", DeclarationKind.Parameter, 1, TypeName: "string"),
            new("buffer", DeclarationKind.Parameter, 2, TypeName: "byte"),
            new("str", DeclarationKind.Parameter, 3, TypeName: "string"),
            new("integer", DeclarationKind.Parameter, 3, TypeName: "int"),
            new("iWeight", DeclarationKind.Parameter, 4, TypeName: "int"),
            new("path", DeclarationKind.Parameter, 5, TypeName: "string"),
            new("text", DeclarationKind.Parameter, 5, TypeName: "string"),
            new("OrderPlacedArgs", DeclarationKind.Type, 6),
            new("orderId", DeclarationKind.Parameter, 6, TypeName: "string"),
        ];
        AdvisedFinding[] findings =
        [
            Finding(1, [], message: "參數名稱應基於參數的含義而非類型。"),
            Finding(2, [], message: "參數 'buffer' 應依意義而不是型別命名。"),
            Finding(3, [], message: "參數名稱 'str' 和 'integer' 以型別命名，應依含義命名，例如 text、count。"),
            Finding(4, [], message: "參數 'iWeight' 使用匈牙利命名法，名稱應反映意義而非型別。"),
            Finding(5, [], message: "參數 'text' 應以其含義而非類型命名。"),
            Finding(6, [], message: "EventArgs 衍生類別應以 EventArgs 結尾，名稱才能表達這個類型的意義。"),
        ];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), Request, [], new Dictionary<(int, string), double>(), declarations);

        Assert.Equal([3, 4, 6], result.Findings.Select(f => f.Lines.Start).ToList());
        Assert.Equal(3, result.Rejections.CompliantNames);
    }

    [Theory]
    [InlineData("str", "string", true)]
    [InlineData("integer", "int", true)]
    [InlineData("int32Value", "int", true)]
    [InlineData("iWeight", "int", true)]
    [InlineData("bExpress", "bool", true)]
    [InlineData("stream", "Stream", true)]
    [InlineData("message", "string", false)]
    [InlineData("buffer", "byte", false)]
    [InlineData("path", "string", false)]
    [InlineData("customerId", "int", false)]
    public void ResemblesTypeName_DetectsTypeBasedNames(string name, string typeName, bool expected) =>
        Assert.Equal(expected, ReviewAdviceValidator.ResemblesTypeName(name, typeName));

    [Theory]
    [InlineData("cancellationToken", "CancellationToken", true)]
    [InlineData("logger", "ILogger", true)]
    [InlineData("type", "Type", true)]
    [InlineData("builder", "CatalogBuilder", true)]
    [InlineData("str", "string", false)]
    [InlineData("obj", "object", false)]
    [InlineData("list", "List", false)]
    [InlineData("task", "Task", false)]
    [InlineData("cat", "CatalogBuilder", false)]
    public void IsNamedAfterDomainType_AcceptsMeaningfulTypeNamesOnly(string name, string typeName, bool expected) =>
        Assert.Equal(expected, ReviewAdviceValidator.IsNamedAfterDomainType(name, typeName));

    [Fact]
    public void TypeNamedParameterClaims_AreRejectedForMeaningfulTypes_ButKeptForBuiltInTypes()
    {
        CodeDeclaration[] declarations =
        [
            new("cancellationToken", DeclarationKind.Parameter, 1, TypeName: "CancellationToken"),
            new("logger", DeclarationKind.Parameter, 2, TypeName: "ILogger"),
            new("timeProvider", DeclarationKind.Parameter, 2, TypeName: "TimeProvider"),
            new("str", DeclarationKind.Parameter, 3, TypeName: "string"),
            new("list", DeclarationKind.Parameter, 4, TypeName: "List"),
            new("config", DeclarationKind.Parameter, 5, TypeName: "IConfiguration"),
            new("integer", DeclarationKind.Parameter, 6, TypeName: "int"),
        ];
        AdvisedFinding[] findings =
        [
            Finding(1, [], message: "參數名稱應基於其含義而非類型。"),
            Finding(2, [], message: "參數 'logger' 與 'timeProvider' 直接取自類型名稱，建議使用反映其意義的名稱。"),
            Finding(3, [], message: "參數 'str' 以型別命名，應依含義命名。"),
            Finding(4, [], message: "參數 'list' 以類型命名，未反映其含義。"),
            Finding(5, [], message: "參數 'config' 以類型命名，未反映其語義。"),
            Finding(6, [], message: "參數名稱 'integer' 僅描述了類型而非語義。"),
        ];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), Request, [], new Dictionary<(int, string), double>(), declarations);

        Assert.Equal([3, 4, 6], result.Findings.Select(f => f.Lines.Start).ToList());
        Assert.Equal(3, result.Rejections.CompliantNames);
    }

    [Fact]
    public void VerbClaimsOnTestHelperMethods_AreRejected_ButKeptForProductionMethods()
    {
        CodeDeclaration[] declarations =
        [
            new("User", DeclarationKind.Method, 1, IsTestHelper: true),
            new("At", DeclarationKind.Method, 2, IsTestHelper: true),
            new("Generic", DeclarationKind.Method, 3),
            new("Configuration", DeclarationKind.Method, 4, IsTestHelper: true),
        ];
        AdvisedFinding[] findings =
        [
            Finding(1, [], message: "方法名稱應為動詞或動詞片語，但 'User' 是名詞。"),
            Finding(2, [], message: "方法名稱應為動詞或動詞片語，但 'At' 是介系詞。"),
            Finding(3, [], message: "方法名稱應為動詞或動詞片語，但 'Generic' 是形容詞。"),
            Finding(4, [], message: "識別字名稱中使用了縮寫 'Config'。") with { Suggestion = "將 'Config' 改為完整的 'Configuration'。" },
        ];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), Request, [], new Dictionary<(int, string), double>(), declarations);

        // 只豁免「方法應為動詞」：生產程式碼的方法、以及測試輔助方法的其他命名問題照常保留。
        Assert.Equal([3, 4], result.Findings.Select(f => f.Lines.Start).ToList());
    }

    [Theory]
    [InlineData("Completed", true)]
    [InlineData("Closing", true)]
    [InlineData("DroppedDown", false)]
    [InlineData("SessionExpired", true)]
    [InlineData("Completion", false)]
    [InlineData("AfterLoaded", false)]
    [InlineData("SavingBefore", false)]
    [InlineData("Red", false)]
    public void IsTensedEventName_DetectsPresentAndPastTense(string name, bool expected) =>
        Assert.Equal(expected, ReviewAdviceValidator.IsTensedEventName(name));

    [Theory]
    [InlineData("Permissions", true)]
    [InlineData("FileOptions", true)]
    [InlineData("PermissionFlags", false)]
    [InlineData("Status", false)]
    [InlineData("Access", false)]
    [InlineData("Permission", false)]
    [InlineData("Data", false)]
    public void IsPlural_OnlyForRegularPlurals(string name, bool expected) =>
        Assert.Equal(expected, ReviewAdviceValidator.IsPlural(name));

    [Fact]
    public void Quote_MustAppearInCitedExcerpt()
    {
        var hit = Hit with { Content = "- Use [string interpolation](../tokens.md) to concatenate short strings, as shown in the following code." };
        var request = Request with { Evidence = [new LabeledEvidence("E1", hit)] };
        AdvisedFinding Quoted(int line, string quote) => new(line, line, "Info", "Style", $"訊息 {line}", "建議", ["E1"], quote);

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], [Quoted(4, "Use string interpolation to concatenate short strings."), Quoted(5, "Avoid catching general exceptions in samples."), Quoted(6, "")]),
            request, [Roslyn], new Dictionary<(int, string), double>());

        Assert.Equal(4, Assert.Single(result.Findings).Lines.Start);
        Assert.Equal(2, result.Rejections.InvalidQuotes);
    }

    [Theory]
    [InlineData("Use string interpolation to concatenate short strings", true)]
    [InlineData("use STRING interpolation, to concatenate short strings!", true)]
    [InlineData("Use string interpolation", false)]
    [InlineData("Prefer raw string literals to escape sequences", false)]
    public void QuoteAppearsIn_ToleratesMarkdownAndPunctuation(string quote, bool expected) =>
        Assert.Equal(expected, ReviewAdviceValidator.QuoteAppearsIn(quote, "- Use [string interpolation](../x.md) to concatenate short strings."));

    [Theory]
    [InlineData("Error", DomainSeverity.Warning)]
    [InlineData("warning", DomainSeverity.Warning)]
    [InlineData("Info", DomainSeverity.Info)]
    [InlineData("Critical", DomainSeverity.Info)]
    public void AiSeverity_IsCappedAtWarning(string severity, DomainSeverity expected) =>
        Assert.Equal(expected, ReviewAdviceValidator.ToSeverity(severity));

    [Fact]
    public void Suggestions_OnlyForKnownDiagnostics_AndTextIsTrimmed()
    {
        var advice = new ReviewAdvice([new DiagnosticSuggestion("D1", " 改回傳 Task "), new DiagnosticSuggestion("D7", "不存在"), new DiagnosticSuggestion("D1", "第二次")],
            []);

        var result = ReviewAdviceValidator.Validate(advice, Request, [Roslyn], new Dictionary<(int, string), double>());

        Assert.Equal("改回傳 Task", Assert.Single(result.SuggestionsByDiagnosticLabel).Value);
    }

    [Fact]
    public void AtMostTenFindings_AndLongTextIsTruncated()
    {
        var longMessage = new string('x', 5000);
        var advice = new ReviewAdvice([], Enumerable.Range(0, 15).Select(_ => Finding(5, [], message: longMessage)).ToList());

        var result = ReviewAdviceValidator.Validate(advice, Request, [], new Dictionary<(int, string), double>());

        Assert.Equal(ReviewAdviceValidator.MaxFindings, result.Findings.Count);
        Assert.All(result.Findings, f => Assert.Equal(ReviewAdviceValidator.MaxMessageLength, f.Message.Length));
    }

    private static ValidatedAdvice Validate(IReadOnlyList<AdvisedFinding> findings, double score)
    {
        var scores = findings.Select((f, i) => (f, i))
            .SelectMany(x => x.f.EvidenceLabels.Select(l => (x.i, l)))
            .Where(x => x.l == "E1")
            .ToDictionary(x => (x.i, x.l), _ => score);
        return ReviewAdviceValidator.Validate(new ReviewAdvice([], findings), Request, [Roslyn], scores);
    }

    [Fact]
    public void AsyncClaims_OnSynchronousCodeWithoutBlockingOnTasks_AreRejected()
    {
        var request = Request with
        {
            Code = """
                public string Load(string path)
                {
                    return File.ReadAllText(path);
                }
                public string LoadProfile(Uri uri)
                {
                    return client.GetStringAsync(uri).GetAwaiter().GetResult();
                }
                """,
        };
        AdvisedFinding[] findings =
        [
            Finding(1, [], message: "此方法執行 I/O 繫結操作，但採用同步實作。根據規範，應使用非同步程式設計 (async/await)。"),
            Finding(1, [], message: "Load 的名稱應加上 Async 後綴。"),
        ];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), request, [], new Dictionary<(int, string), double>(), []);
        var onlySync = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings[..1]), request with { Code = "public string Load(string path)\n{\n    return File.ReadAllText(path);\n}" },
            [], new Dictionary<(int, string), double>(), []);

        Assert.Equal(2, result.Findings.Count);
        Assert.Empty(onlySync.Findings);
        Assert.Equal(1, onlySync.Rejections.CompliantNames);
    }

    [Fact]
    public void AsyncClaims_OnAsyncMethods_AreKept()
    {
        var request = Request with { Code = "public async Task<string> LoadAsync(string path)\n{\n    return File.ReadAllText(path);\n}" };
        AdvisedFinding[] findings = [Finding(1, [], end: 3, message: "非同步方法中使用同步 API 讀取檔案，應改用 File.ReadAllTextAsync。")];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), request, [], new Dictionary<(int, string), double>(), []);

        Assert.Single(result.Findings);
    }

    [Fact]
    public void SqlInjectionClaims_OnInterpolatedEfCoreSql_AreRejected_ButNotOnRawSql()
    {
        var request = Request with
        {
            Code = """
                db.Products.FromSql($"SELECT * FROM Products WHERE Name = {name}").ToListAsync();
                db.Database.ExecuteSql($"UPDATE Accounts SET Active = 0 WHERE Email = {email}");
                db.Database.ExecuteSqlRaw($"UPDATE Accounts SET Active = 0 WHERE Email = '{email}'");
                """,
        };
        AdvisedFinding[] findings =
        [
            Finding(1, [], message: "使用字串插值將外部輸入直接串接到 SQL 語句中，會導致 SQL 注入攻擊的風險。"),
            Finding(2, [], message: "將 email 直接嵌入 SQL 指令中，違反防止 SQL injection 的規範。"),
            Finding(3, [], message: "將 email 直接嵌入 SQL 指令中，違反防止 SQL injection 的規範。"),
        ];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), request, [], new Dictionary<(int, string), double>(), []);

        Assert.Equal([3], result.Findings.Select(f => f.Lines.Start).ToList());
        Assert.Equal(2, result.Rejections.CompliantNames);
    }

    [Theory]
    [InlineData("Interlocked.Increment(ref s_created);", 0)]
    [InlineData("s_created++;", 1)]
    public void StaticStateClaims_OnCountersUpdatedWithInterlocked_AreRejected(string increment, int kept)
    {
        var request = Request with
        {
            Code = $$"""
                public sealed class Order
                {
                    private static int s_created;
                    public Order() { {{increment}} }
                    public static int Created => Volatile.Read(ref s_created);
                }
                """,
        };
        AdvisedFinding[] findings = [Finding(3, [], message: "靜態欄位 's_created' 持有狀態，規範建議避免具有狀態的靜態成員，以防止建立全域狀態。")];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), request, [], new Dictionary<(int, string), double>(), []);

        Assert.Equal(kept, result.Findings.Count);
    }

    [Fact]
    public void LinqClaims_OnParallelLoops_AreRejected()
    {
        var request = Request with
        {
            Code = "var expensive = new List<decimal>();\nParallel.ForEach(prices, price => { if (price > 1000m) expensive.Add(price); });\nforeach (var price in prices) { if (price > 1000m) list.Add(price); }",
        };
        AdvisedFinding[] findings =
        [
            Finding(2, [], message: "使用 Parallel.ForEach 進行集合操作，而非 LINQ。應使用 LINQ 查詢和方法來提高程式碼的可讀性。"),
            Finding(3, [], message: "使用手動迴圈進行集合操作，而非 LINQ。應使用 LINQ 查詢和方法來提高程式碼的可讀性。"),
            new(2, 2, "Warning", "Design", "在平行迴圈中寫入共享狀態可能導致競爭條件。", "改用 ParallelEnumerable.Where 等 LINQ 方法。", []),
        ];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), request, [], new Dictionary<(int, string), double>(), []);

        Assert.Equal([3, 2], result.Findings.Select(f => f.Lines.Start).ToList());
    }

    [Theory]
    [InlineData("var results = new int[values.Length];", "results[i] = values[i] * values[i];", 0)]
    [InlineData("long total = 0;", "Interlocked.Add(ref total, values[i]);", 0)]
    [InlineData("var bag = new ConcurrentBag<int>();", "var square = values[i] * values[i];\n    bag.Add(square);", 0)]
    [InlineData("long total = 0;", "total += values[i];", 1)]
    [InlineData("var list = new List<int>();", "list.Add(values[i]);", 1)]
    [InlineData("var counts = new Dictionary<int, int>();", "counts[i] = values[i];", 1)]
    [InlineData("var results = new int[values.Length];", "results[0] = values[i];", 1)]
    [InlineData("var grid = new int[values.Length, 3];", "for (int j = 0; j < 3; j++)\n    {\n        grid[i, j] = values[i] * j;\n    }", 0)]
    [InlineData("var grid = new int[values.Length, 3];", "grid[0, 1] = values[i];", 1)]
    public void SharedWriteClaims_OnParallelLoopsThatWriteSafely_AreRejected(string declaration, string body, int kept)
    {
        var request = Request with { Code = $"{declaration}\nParallel.For(0, values.Length, i =>\n{{\n    {body}\n}});" };
        AdvisedFinding[] findings = [Finding(2, [], end: 5, message: "在平行迴圈中寫入共享記憶體位置可能導致競爭條件，建議使用 ThreadLocal 變數來儲存每個執行緒的狀態。")];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), request, [], new Dictionary<(int, string), double>(), []);

        Assert.Equal(kept, result.Findings.Count);
    }

    [Theory]
    [InlineData("var results = new int[values.Length];", "results[i] = values[i] * values[i];", 0)]
    [InlineData("long total = 0;", "total += values[i];", 1)]
    public void SharedWriteClaims_OnTheWriteLineInsideAParallelLoop_CheckTheEnclosingLoop(string declaration, string body, int kept)
    {
        var request = Request with { Code = $"{declaration}\nParallel.For(0, values.Length, i =>\n{{\n    {body}\n}});" };
        AdvisedFinding[] findings = [Finding(4, [], message: "在平行迴圈中直接寫入共享記憶體位置可能導致競爭條件，建議使用 ThreadLocal<T>。")];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), request, [], new Dictionary<(int, string), double>(), []);

        Assert.Equal(kept, result.Findings.Count);
    }

    [Theory]
    [InlineData("new MemoryCache(new MemoryCacheOptions { SizeLimit = 500 })", "_cache.Set(currency, rate, new MemoryCacheEntryOptions().SetSize(1));", 0)]
    [InlineData("new MemoryCache(new MemoryCacheOptions { SizeLimit = 500 })", "_cache.Set(currency, rate);", 1)]
    [InlineData("new MemoryCache(new MemoryCacheOptions())", "_cache.Set(currency, rate, new MemoryCacheEntryOptions().SetSize(1));", 1)]
    public void ExternalInputKeyClaims_OnSizeLimitedCache_AreRejected(string cache, string store, int kept)
    {
        var request = Request with { Code = $"private readonly MemoryCache _cache = {cache};\npublic void Store(string currency, decimal rate)\n{{\n    {store}\n}}" };
        AdvisedFinding[] findings = [Finding(2, [], end: 5, message: "方法將外部輸入（currency）直接用作快取金鑰，違反不要將外部輸入插入快取的規範，記憶體用量無法預測。")];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), request, [], new Dictionary<(int, string), double>(), []);

        Assert.Equal(kept, result.Findings.Count);
    }

    [Theory]
    [InlineData("private readonly MemoryCache _cache = new(new MemoryCacheOptions { SizeLimit = 500 });", "_cache.Set(key, value, new MemoryCacheEntryOptions().SetSize(1));", 0)]
    [InlineData("private readonly MemoryCache _cache = new(new MemoryCacheOptions { SizeLimit = 500 });", "_cache.Set(key, value);", 1)]
    [InlineData("private readonly IMemoryCache _cache = cache;", "_cache.Set(key, value, new MemoryCacheEntryOptions().SetSize(1));", 1)]
    public void SharedCacheClaims_OnOwnSizedMemoryCache_AreRejected(string field, string store, int kept)
    {
        var request = Request with { Code = $"{field}\npublic void Store(string key, string value)\n{{\n    {store}\n}}" };
        AdvisedFinding[] findings = [Finding(1, [], end: 5, message: "此類別使用 SetSize 和 SizeLimit，違反了關於共用快取與大小限制的警告，應用程式可能會失敗。")];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), request, [], new Dictionary<(int, string), double>(), []);

        Assert.Equal(kept, result.Findings.Count);
    }

    [Fact]
    public void VerbClaims_OnSingleWordTypeNamesThatAreAlsoNouns_AreRejected()
    {
        var request = Request with { Code = "public sealed class Download { }\npublic sealed class DownloadFile { }\npublic sealed class Calculate { }" };
        CodeDeclaration[] declarations =
        [
            new("Download", DeclarationKind.Type, 1),
            new("DownloadFile", DeclarationKind.Type, 2),
            new("Calculate", DeclarationKind.Type, 3),
        ];
        AdvisedFinding[] findings =
        [
            Finding(1, [], message: "類別名稱應使用名詞或名詞片語，但 'Download' 是動詞。"),
            Finding(2, [], message: "類別名稱應使用名詞或名詞片語，但 'DownloadFile' 是動詞片語。"),
            Finding(3, [], message: "類別名稱應使用名詞或名詞片語，但 'Calculate' 是動詞。"),
        ];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), request, [], new Dictionary<(int, string), double>(), declarations);

        Assert.Equal([2, 3], result.Findings.Select(f => f.Lines.Start).ToList());
    }

    [Theory]
    [InlineData("lock (_sync)\n{\n    _quotes[sku] = quote;\n}", 0)]
    [InlineData("_quotes[sku] = quote;\n\n\n", 1)]
    public void InstanceDataByDefaultClaims_OnLockedCode_AreRejected(string code, int kept)
    {
        var request = Request with { Code = code };
        AdvisedFinding[] findings =
        [
            Finding(1, [], end: 4, message: "此程式碼使用 lock 語句來確保執行個體資料的執行緒安全，這違反了 E7 規範。規範指出不應預設將執行個體資料設為執行緒安全。"),
        ];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), request, [], new Dictionary<(int, string), double>(), []);

        Assert.Equal(kept, result.Findings.Count);
    }

    [Fact]
    public void VoidEventHandlerClaims_OnSynchronousMethods_AreRejected()
    {
        var request = Request with
        {
            Code = "public void Finish() => Completed?.Invoke(this, EventArgs.Empty);\npublic async void FinishAsync() => await SaveAsync();",
        };
        AdvisedFinding[] findings =
        [
            Finding(1, [], message: "方法 Finish 回傳 void，但它不是事件處理常式。根據規範，void 僅適用於事件處理常式。"),
            Finding(2, [], message: "方法 FinishAsync 回傳 void，但它不是事件處理常式。根據規範，void 僅適用於事件處理常式。"),
        ];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), request, [], new Dictionary<(int, string), double>(), []);

        Assert.Equal([2], result.Findings.Select(f => f.Lines.Start).ToList());
    }

    [Theory]
    [InlineData("public sealed class NewsletterService(CrmContext db)\n{\n    public Task<int> CountAsync() => db.Customers.CountAsync();\n}", 0)]
    [InlineData("public sealed class NewsletterService\n{\n    public NewsletterService(CrmContext db) => _db = db;\n}", 0)]
    [InlineData("public sealed class NewsletterService\n{\n    public int Count() { var db = new CrmContext(); return db.Customers.Count(); }\n}", 1)]
    [InlineData("public sealed class NewsletterService(IDbContextFactory<CrmContext> factory)\n{\n    public int Count() { var db = factory.CreateDbContext(); return db.Customers.Count(); }\n}", 1)]
    public void DisposalClaims_OnInjectedDbContext_AreRejected(string code, int kept)
    {
        var request = Request with { Code = code };
        AdvisedFinding[] findings =
        [
            Finding(1, [], end: 3, message: "NewsletterService 類別持有 CrmContext 的參考，但未實作 IDisposable 或在適當時機處置該 Context，這違反了必須在用完後處置 DbContext 的規範。"),
        ];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), request, [], new Dictionary<(int, string), double>(), []);

        Assert.Equal(kept, result.Findings.Count);
    }

    [Theory]
    [InlineData("var price = await cache.GetOrCreateAsync(\n    $\"price:{id}\",\n    async cancel => await repository.LoadAsync(id, cancel));", 0)]
    [InlineData("var price = await cache.GetOrCreateAsync(\n    $\"price:{id}\", (id, repository),\n    static async (state, cancel) => await state.repository.LoadAsync(state.id, cancel));", 1)]
    [InlineData("var price = await cache.GetAsync<decimal>($\"price:{id}\");\n\n", 1)]
    public void StatelessOverloadClaims_OnStatelessGetOrCreate_AreRejected(string code, int kept)
    {
        var request = Request with { Code = code };
        AdvisedFinding[] findings = [Finding(1, [], end: 3, message: "建議使用 GetOrCreateAsync 的無狀態多載。")];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), request, [], new Dictionary<(int, string), double>(), []);

        Assert.Equal(kept, result.Findings.Count);
    }

    [Theory]
    [InlineData("private readonly Dictionary<int, string> _messages = new() { [404] = \"Not found\" };\n\npublic string Get(int code) => _messages.GetValueOrDefault(code, \"Unknown\");", 0)]
    [InlineData("private static readonly string[] s_names = [\"a\", \"b\"];\n\npublic bool Has(string name) => s_names.Contains(name);", 0)]
    [InlineData("private readonly Dictionary<int, string> _messages = [];\n\npublic void Set(int code, string text) => _messages[code] = text;", 1)]
    [InlineData("private readonly List<string> _messages = [];\n\npublic void Log(string text) => _messages.Add(text);", 1)]
    [InlineData("private readonly List<string> _messages = [];\n\npublic List<string> Messages => _messages;", 1)]
    [InlineData("private Dictionary<int, string> _messages = [];\n\npublic string Get(int code) => _messages[code];", 1)]
    [InlineData("private readonly int _limit = 3;\npublic List<string> Messages { get; set; } = [];\npublic int Limit => _limit;", 1)]
    public void SharedStateClaims_OnFieldsThatAreNeverWritten_AreRejected(string code, int kept)
    {
        var request = Request with { Code = code };
        AdvisedFinding[] findings =
        [
            Finding(1, [], end: 3, message: "ErrorCatalog 持有可變的共享狀態 (_messages)，但未實作任何同步邏輯以確保執行緒安全。"),
        ];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), request, [], new Dictionary<(int, string), double>(), []);

        Assert.Equal(kept, result.Findings.Count);
    }

    [Theory]
    [InlineData("public IReadOnlyList<string> Get() =>\n    cache.GetOrCreate(\"categories\", entry =>\n    {\n        entry.SlidingExpiration = TimeSpan.FromMinutes(10);\n        return (IReadOnlyList<string>)[\"Books\", \"Games\"];\n    })!;", 0)]
    [InlineData("public int Get() => cache.GetOrCreate(\"limit\", _ => 42);", 0)]
    [InlineData("public Task<List<int>> Get() => cache.GetOrCreateAsync(\"ids\", _ => Task.FromResult(new List<int> { 1, 2 }))!;", 0)]
    [InlineData("public Task<Product?> Get(int id) =>\n    cache.GetOrCreateAsync(id, entry =>\n    {\n        entry.SlidingExpiration = TimeSpan.FromMinutes(10);\n        return repository.FindAsync(id);\n    });", 1)]
    [InlineData("public async Task<string?> Get() =>\n    await cache.GetOrCreateAsync(\"page\", async _ => await client.GetStringAsync(\"/page\"));", 1)]
    [InlineData("public int Get() => cache.GetOrCreate(\"limit\", _ => 42);\npublic Report Load() => cache.GetOrCreate(\"report\", _ => BuildReport())!;", 1)]
    [InlineData("public int Get() => cache.Get<int>(\"limit\");", 1)]
    public void StampedeClaims_OnCheapCacheFactory_AreRejected(string code, int kept)
    {
        var request = Request with { Code = code };
        AdvisedFinding[] findings =
        [
            Finding(1, [], message: "GetOrCreate 不是原子操作，當多個請求同時 misses 同一個 key 時，每個請求都會執行 factory，導致重複呼叫。建議使用 HybridCache 來提供 stampede protection。"),
        ];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), request, [], new Dictionary<(int, string), double>(), []);

        Assert.Equal(kept, result.Findings.Count);
    }

    [Fact]
    public void VerbClaimsOnEventHandlers_AreRejected()
    {
        CodeDeclaration[] declarations =
        [
            new("OnImportClicked", DeclarationKind.Method, 1, IsEventHandler: true),
            new("OnImport", DeclarationKind.Method, 2),
        ];
        AdvisedFinding[] findings =
        [
            Finding(1, [], message: "方法名稱應為動詞或動詞片語。'OnImportClicked' 是介系詞片語，不符合規範。"),
            Finding(2, [], message: "方法名稱應為動詞或動詞片語。'OnImport' 是介系詞片語，不符合規範。"),
        ];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), Request, [], new Dictionary<(int, string), double>(), declarations);

        Assert.Equal([2], result.Findings.Select(f => f.Lines.Start).ToList());
    }

    [Theory]
    [InlineData("services", "IServiceCollection", 0)]
    [InlineData("headers", "HeaderCollection", 0)]
    [InlineData("items", "IServiceCollection", 1)]
    public void GenericNameClaims_OnParametersNamedAfterCollectionItems_AreRejected(string name, string type, int kept)
    {
        CodeDeclaration[] declarations = [new(name, DeclarationKind.Parameter, 1, TypeName: type)];
        AdvisedFinding[] findings = [Finding(1, [], message: $"參數名稱 '{name}' 過於通用，未能清楚表達其具體含義。")];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), Request, [], new Dictionary<(int, string), double>(), declarations);

        Assert.Equal(kept, result.Findings.Count);
    }

    [Theory]
    [InlineData("CartCleanupWorker", "BackgroundService", 0)]
    [InlineData("CartCleanupService", "BackgroundService", 0)]
    [InlineData("CartCleanup", "BackgroundService", 1)]
    [InlineData("InvoiceWorker", "OrderService", 1)]
    public void BaseSuffixClaims_AcceptWorkerForBackgroundService(string name, string baseType, int kept)
    {
        CodeDeclaration[] declarations = [new(name, DeclarationKind.Type, 1, TypeName: baseType)];
        AdvisedFinding[] findings = [Finding(1, [], message: "類別名稱未以基底類別名稱結尾。")];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), Request, [], new Dictionary<(int, string), double>(), declarations);

        Assert.Equal(kept, result.Findings.Count);
    }

    [Theory]
    // 只有 const 與不可變型別的 static readonly、或完全沒有靜態欄位：捨棄。
    [InlineData("public class Shipping\n{\n    public static readonly TimeSpan DefaultCutoff = TimeSpan.FromHours(15);\n    public const int Days = 3;\n}", 0)]
    [InlineData("public static class AuditServices\n{\n    public static IServiceCollection AddAudit(this IServiceCollection services) => services;\n}", 0)]
    // 可寫入的靜態欄位、可變的集合、可寫入的靜態屬性：保留。
    [InlineData("public class Counter\n{\n    private static int s_count;\n}", 1)]
    [InlineData("public class Cache\n{\n    private static readonly Dictionary<int, string> Items = [];\n}", 1)]
    [InlineData("public static class Settings\n{\n    public static string Name { get; set; } = \"\";\n}", 1)]
    public void StatefulStaticClaims_OnImmutableStaticMembers_AreRejected(string code, int kept)
    {
        var request = Request with { Code = code };
        AdvisedFinding[] findings = [Finding(1, [], end: 3, message: "類別包含靜態成員，屬於全域狀態。規範建議避免使用有狀態的靜態類別或成員。")];

        var result = ReviewAdviceValidator.Validate(
            new ReviewAdvice([], findings), request, [], new Dictionary<(int, string), double>(), []);

        Assert.Equal(kept, result.Findings.Count);
    }

    private static AdvisedFinding Finding(int start, IReadOnlyList<string> evidence, int? end = null, string message = "訊息") =>
        new(start, end ?? start, "Warning", "Design", message, "建議", evidence);
}

public sealed class CitationVerifierTests
{
    [Fact]
    public async Task ScoresEachCitedLabel_WithCosineSimilarity()
    {
        var hit = new KnowledgeSearchHit(Guid.NewGuid(), Guid.NewGuid(), "Async", null, "async void", "https://x", null, 1);
        var advice = new ReviewAdvice([], [new AdvisedFinding(1, 1, "Info", "c", "async void", null, ["E1", "E9"])]);

        var scores = await new CitationVerifier(new KeywordEmbedder()).ScoreAsync(advice, [new LabeledEvidence("E1", hit)], CancellationToken.None);

        Assert.True(Assert.Single(scores).Value > 0.9); // E9 不存在，不計分
    }

    [Fact]
    public async Task WithoutEmbedder_NoCitationCanBeVerified()
    {
        var hit = new KnowledgeSearchHit(Guid.NewGuid(), Guid.NewGuid(), "Async", null, "async void", "https://x", null, 1);
        var advice = new ReviewAdvice([], [new AdvisedFinding(1, 1, "Info", "c", "async void", null, ["E1"])]);

        Assert.Empty(await new CitationVerifier().ScoreAsync(advice, [new LabeledEvidence("E1", hit)], CancellationToken.None));
    }

    [Fact]
    public void CosineSimilarity_Basics()
    {
        Assert.Equal(1, CitationVerifier.CosineSimilarity([1, 0], [2, 0]), 6);
        Assert.Equal(0, CitationVerifier.CosineSimilarity([1, 0], [0, 1]), 6);
        Assert.Equal(0, CitationVerifier.CosineSimilarity([0, 0], [0, 1]), 6);
    }

    /// <summary>含有 async 的文字 → [1, 0]，其他 → [0, 1]。</summary>
    private sealed class KeywordEmbedder : ITextEmbedder
    {
        public int Dimensions => 2;

        public string ModelName => "keyword";

        public Task<IReadOnlyList<ReadOnlyMemory<float>>> EmbedAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ReadOnlyMemory<float>>>(
                texts.Select(t => new ReadOnlyMemory<float>(t.Contains("async") ? [1f, 0f] : [0f, 1f])).ToList());
    }
}
