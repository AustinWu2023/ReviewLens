using ReviewLens.Application.Reviews;
using ReviewLens.Infrastructure.Reviews.Analysis;
using FindingSeverity = ReviewLens.Domain.Reviews.FindingSeverity;

namespace ReviewLens.UnitTests.Reviews;

/// <summary>DbContext 生命週期與相依性注入規則（RL3001～RL3005）：每條規則都有違反與不違反的案例。</summary>
public sealed class DependencyInjectionRulesTests
{
    private static readonly RoslynCodeAnalyzer Analyzer = new();

    [Fact]
    public async Task DbContextInHostedServiceConstructor_IsReported_ButScopeFactoryIsNot()
    {
        var result = await AnalyzeAsync("""
            using Microsoft.Extensions.Hosting;

            public sealed class CleanupWorker(OrdersDbContext db) : BackgroundService
            {
                protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.CompletedTask;
            }

            public sealed class ReportWorker : IHostedService
            {
                public ReportWorker(ILogger<ReportWorker> logger, ReportingDbContext reports) { }
                public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
                public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
            }

            public sealed class ScopedWorker(IServiceScopeFactory scopeFactory, IDbContextFactory<OrdersDbContext> factory) : BackgroundService
            {
                protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.CompletedTask;
            }

            public sealed class OrderService(OrdersDbContext db)
            {
            }
            """);

        var findings = result.Diagnostics.Where(d => d.Id == "RL3001").ToList();
        Assert.Equal(["3 OrdersDbContext", "10 ReportingDbContext"], findings.Select(d => $"{d.StartLine} {d.Message.Split('\'')[1]}").ToList());
        Assert.Equal(FindingSeverity.Warning, findings[0].Severity);
        Assert.Contains("IServiceScopeFactory", findings[0].Suggestion);
        Assert.Contains("CreateAsyncScope", findings[0].Suggestion);
        Assert.Contains("docs/core/extensions/scoped-service.md", findings[0].GuidelinePaths);
    }

    [Fact]
    public async Task DbContextInMiddlewareConstructor_IsReported_ButInvokeAsyncParameterIsNot()
    {
        var result = await AnalyzeAsync("""
            using Microsoft.AspNetCore.Http;
            using Microsoft.EntityFrameworkCore;

            public sealed class AuditMiddleware(RequestDelegate next, AuditContext audit)
            {
                public async Task InvokeAsync(HttpContext context) => await next(context);
            }

            public sealed class TenantMiddleware(RequestDelegate next)
            {
                public async Task InvokeAsync(HttpContext context, AuditContext audit) => await next(context);
            }

            public sealed class FactoryMiddleware(AuditContext audit) : IMiddleware
            {
                public Task InvokeAsync(HttpContext context, RequestDelegate next) => next(context);
            }
            """);

        var finding = Assert.Single(result.Diagnostics, d => d.Id == "RL3002");
        Assert.Equal(4, finding.StartLine);
        Assert.Equal(
            "'AuditContext' is injected into the constructor of the middleware 'AuditMiddleware', which is constructed once per application lifetime; add it to the InvokeAsync parameters",
            finding.Message);
        Assert.Contains("InvokeAsync", finding.Suggestion);
        Assert.Contains("aspnetcore/fundamentals/middleware/write.md", finding.GuidelinePaths);
    }

    [Fact]
    public async Task SingletonDbContextRegistration_IsReported_ButScopedAndSingletonOptionsAreNot()
    {
        var result = await AnalyzeAsync("""
            using Microsoft.EntityFrameworkCore;
            using Microsoft.Extensions.DependencyInjection;

            public static class Registration
            {
                public static void Register(IServiceCollection services)
                {
                    services.AddDbContext<ShopDbContext>(o => o.UseInMemoryDatabase("shop"), ServiceLifetime.Singleton);
                    services.AddDbContext<ShopDbContext>(contextLifetime: ServiceLifetime.Singleton);
                    services.AddSingleton<ShopDbContext>();
                    services.AddDbContext<ShopDbContext>(o => o.UseInMemoryDatabase("shop"));
                    services.AddDbContext<ShopDbContext>(o => o.UseInMemoryDatabase("shop"), ServiceLifetime.Scoped, ServiceLifetime.Singleton);
                    services.AddSingleton<ShopCache>();
                }
            }

            public sealed class ShopDbContext(DbContextOptions<ShopDbContext> options) : DbContext(options);
            public sealed class ShopCache;
            """);

        Assert.Equal([8, 9, 10], result.Diagnostics.Where(d => d.Id == "RL3003").Select(d => d.StartLine).ToList());
        Assert.Contains("AddDbContextFactory", result.Diagnostics.First(d => d.Id == "RL3003").Suggestion);
    }

    [Fact]
    public async Task BuildServiceProvider_WhileConfiguring_IsReported_ButBuildingAConsoleContainerIsNot()
    {
        var result = await AnalyzeAsync("""
            using Microsoft.AspNetCore.Builder;
            using Microsoft.Extensions.DependencyInjection;

            public static class Setup
            {
                public static void Configure(WebApplicationBuilder builder)
                {
                    var options = builder.Services.BuildServiceProvider().GetRequiredService<AppOptions>();
                }

                public static IServiceCollection AddReports(this IServiceCollection services)
                {
                    var provider = services.BuildServiceProvider();
                    return services;
                }

                public static ServiceProvider CreateContainer()
                {
                    var services = new ServiceCollection();
                    services.AddSingleton<AppOptions>();
                    return services.BuildServiceProvider();
                }
            }

            public sealed class AppOptions;
            """);

        var findings = result.Diagnostics.Where(d => d.Id == "RL3004").ToList();
        Assert.Equal([8, 13], findings.Select(d => d.StartLine).ToList());
        Assert.Contains("IServiceProvider", findings[0].Suggestion);
        Assert.Contains("docs/core/extensions/dependency-injection/guidelines.md", findings[0].GuidelinePaths);
    }

    [Fact]
    public async Task StaticDbContextMember_IsReported_ButInstanceAndOtherStaticMembersAreNot()
    {
        var result = await AnalyzeAsync("""
            public static class Database
            {
                private static readonly AppDbContext s_context = new();
                public static AppDbContext Current { get; } = new();
                private static readonly string s_name = "app";
            }

            public sealed class Repository(AppDbContext context)
            {
                private readonly AppDbContext _context = context;
            }
            """);

        var findings = result.Diagnostics.Where(d => d.Id == "RL3005").ToList();
        Assert.Equal(["3 s_context", "4 Current"], findings.Select(d => $"{d.StartLine} {d.Message.Split('\'')[1]}").ToList());
        Assert.Contains("IDbContextFactory<AppDbContext>", findings[0].Suggestion);
        Assert.Contains("entity-framework/core/dbcontext-configuration/index.md", findings[0].GuidelinePaths);
    }

    private static Task<CodeAnalysisResult> AnalyzeAsync(string code) =>
        Analyzer.AnalyzeAsync("Sample.cs", code, CancellationToken.None);
}
