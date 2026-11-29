using ReviewLens.Application.Reviews;
using ReviewLens.Infrastructure.Reviews.Analysis;
using FindingSeverity = ReviewLens.Domain.Reviews.FindingSeverity;

namespace ReviewLens.UnitTests.Reviews;

/// <summary>RL4001：[AllowAnonymous] 讓 [Authorize] 失效。</summary>
public sealed class AuthorizationRulesTests
{
    private static readonly RoslynCodeAnalyzer Analyzer = new();

    [Fact]
    public async Task AuthorizeIgnoredByAllowAnonymous_IsReported_ButAllowAnonymousOnAnActionIsNot()
    {
        var result = await AnalyzeAsync("""
            using Microsoft.AspNetCore.Authorization;
            using Microsoft.AspNetCore.Mvc;

            [AllowAnonymous]
            public sealed class AccountsController : Controller
            {
                [Authorize]
                public IActionResult DeleteAccount() => View();
            }

            public sealed class OrdersController : Controller
            {
                [AllowAnonymous, Authorize(Roles = "Admin")]
                public IActionResult Cancel() => View();
            }

            [Authorize]
            public sealed class AccountController : Controller
            {
                [AllowAnonymous]
                public IActionResult Login() => View();

                public IActionResult Logout() => View();
            }

            [AllowAnonymous]
            [Authorize]
            public sealed class ReportsController : ControllerBase
            {
            }
            """);

        var findings = result.Diagnostics.Where(d => d.Id == "RL4001").ToList();
        Assert.Equal([7, 13, 27], findings.Select(d => d.StartLine).ToList());
        Assert.Equal("[Authorize] on 'DeleteAccount' is ignored because [AllowAnonymous] is applied to the controller 'AccountsController'", findings[0].Message);
        Assert.Equal("[Authorize] on 'Cancel' is ignored because [AllowAnonymous] is applied to the same action", findings[1].Message);
        Assert.Equal(FindingSeverity.Warning, findings[0].Severity);
        Assert.Contains("Login", findings[0].Suggestion);
        Assert.Contains("aspnetcore/mvc/security/authorization/simple.md", findings[0].GuidelinePaths);
    }

    private static Task<CodeAnalysisResult> AnalyzeAsync(string code) =>
        Analyzer.AnalyzeAsync("Sample.cs", code, CancellationToken.None);
}
