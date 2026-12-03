// SPDX-License-Identifier: Apache-2.0
#nullable enable

using System.Threading.RateLimiting;
using LaoQin.ProgressManager;
using LaoQin.ProgressManager.Server;
using Microsoft.AspNetCore.HttpOverrides;
using Npgsql;

// 通过绝对路径或从其他目录启动时，仍从程序所在目录读取配置。
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory
});
string? address = builder.Configuration["urls"];
if (String.IsNullOrWhiteSpace(address)) builder.WebHost.UseUrls("http://127.0.0.1:5080");

builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 512 * 1024);
builder.Services.Configure<ForwardedHeadersOptions>(options => options.ForwardedHeaders =
    ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto);
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 30,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        }));
    options.OnRejected = async (context, cancellationToken) =>
        await context.HttpContext.Response.WriteAsJsonAsync(new TeamApiError("尝试次数过多，请稍后再试。"), cancellationToken);
});

string connection = CloudClient.TeamConnection(builder.Configuration.GetConnectionString("LaoQin")
    ?? throw new InvalidOperationException("请配置团队服务数据库连接 ConnectionStrings:LaoQin。"));
builder.Services.AddSingleton(_ => new TeamAccounts(connection));
builder.Services.AddSingleton(service => new TeamSessions(service.GetRequiredService<TeamAccounts>()));
builder.Services.AddSingleton(_ => new TeamWorkspaces(connection));

await using var app = builder.Build();
var accounts = app.Services.GetRequiredService<TeamAccounts>();
try
{
    // 启动时只验证已准备的工作区和首次管理员。数据库脚本由管理员独立执行。
    using var startupTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
    await CloudClient.CheckTeamWorkspaceAsync(connection, startupTimeout.Token);
    await accounts.EnsureRootAsync(builder.Configuration["LaoQin:RootPassword"], startupTimeout.Token);
}
catch (Exception error)
{
    string reason = error switch
    {
        PostgresException postgres => $"PostgreSQL 返回 SQLSTATE {postgres.SqlState}，请检查工作区和账号表。",
        InvalidOperationException => error.Message,
        _ => error.GetType().Name
    };
    app.Logger.LogCritical("团队服务启动失败。{Reason}", reason);
    return 1;
}

app.UseForwardedHeaders();
app.Use(async (context, next) =>
{
    context.Response.Headers.CacheControl = "no-store";

    try
    {
        await next(context);
    }
    catch (TeamFault error) when (!context.Response.HasStarted)
    {
        await WriteErrorAsync(context, error.Status, error.Message);
    }
    catch (WorkspaceConflictException error) when (!context.Response.HasStarted)
    {
        await WriteErrorAsync(context, StatusCodes.Status409Conflict, error.Message);
    }
    catch (BadHttpRequestException error) when (!context.Response.HasStarted)
    {
        await WriteErrorAsync(context, error.StatusCode, "请求内容不正确或超过大小限制。");
    }
    catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
    {
        // 对端已断开，无需发送错误响应。
    }
    catch (Exception error) when (!context.Response.HasStarted)
    {
        // 数据库异常可能包含部署信息，日志与响应均不记录连接串或请求数据。
        app.Logger.LogError("团队服务请求处理失败。{ErrorType}，请求编号 {TraceId}",
            error.GetType().Name, context.TraceIdentifier);
        await WriteErrorAsync(context, StatusCodes.Status503ServiceUnavailable, "团队服务暂不可用，请稍后重试。");
    }
});
app.UseRouting();
app.UseRateLimiter();
app.MapTeamEndpoints();
await app.RunAsync();
return 0;

static Task WriteErrorAsync(HttpContext context, int status, string message)
{
    context.Response.StatusCode = status;
    return context.Response.WriteAsJsonAsync(new TeamApiError(message), context.RequestAborted);
}
