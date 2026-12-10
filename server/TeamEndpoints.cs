// SPDX-License-Identifier: Apache-2.0
#nullable enable

using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using Npgsql;

namespace LaoQin.ProgressManager.Server;

internal sealed class TeamFault(int status, string message) : Exception(message)
{
    internal int Status { get; } = status;
    internal static TeamFault Invalid(string message) => new(StatusCodes.Status400BadRequest, message);
    internal static TeamFault SignedOut() => new(StatusCodes.Status401Unauthorized, "登录已失效，请重新登录。");
    internal static TeamFault Forbidden(string message) => new(StatusCodes.Status403Forbidden, message);
    internal static TeamFault Missing(string message) => new(StatusCodes.Status404NotFound, message);
}

internal static class TeamEndpoints
{
    private const long MaximumWorkspaceBodyBytes = 128 * 1024 * 1024;

    internal static void MapTeamEndpoints(this WebApplication app)
    {
        app.MapGet("/health", () => Results.Ok(new { Status = "ok" }));
        var api = app.MapGroup("/api");
        api.MapPost("/auth/login", LoginAsync).RequireRateLimiting("auth");
        api.MapPut("/auth/password", ChangePasswordAsync).RequireRateLimiting("auth");
        api.MapPost("/auth/logout", Logout);
        api.MapGet("/auth/heartbeat", HeartbeatAsync);
        api.MapGet("/workspace", ReadAsync);
        api.MapPut("/workspace", SaveAsync);
        api.MapPost("/workspace/clean-deleted-people", CleanDeletedPeopleAsync);
        api.MapPost("/workspace/import", ImportAsync);
        api.MapGet("/workspace/export", ExportAsync);
        api.MapPost("/tasks", CreateTaskAsync);
        api.MapGet("/tasks/claimable/{id}", PreviewTaskAsync);
        api.MapGet("/tasks/claimable", ReadClaimableTasksAsync);
        api.MapPost("/tasks/claim", ClaimTasksAsync);
        api.MapPut("/tasks/{id}/status", SetTaskStatusAsync);
        api.MapPost("/tasks/{id}/changes", ChangeTaskAsync);
        api.MapGet("/people/{id}/account", ReadAccountAsync);
        api.MapPut("/people/{id}/account", SetAccountAsync);
        api.MapPost("/people/{id}/account/reset", ResetAccountAsync);
    }

    private static async Task<TeamLoginResponse> LoginAsync(TeamLoginRequest request, TeamAccounts accounts,
        TeamSessions sessions, CancellationToken cancellationToken)
    {
        var account = await accounts.AuthenticateAsync(request.Username, request.Password, cancellationToken);
        return account is null
            ? throw new TeamFault(StatusCodes.Status401Unauthorized, "账号或密码不正确。")
            : sessions.Start(account);
    }

    private static async Task<IResult> HeartbeatAsync(HttpContext context, TeamSessions sessions)
    {
        // 会话校验会查询账号表，供客户端用轻量请求保持团队服务与数据库链路活跃。
        await sessions.RequireAsync(context);
        return Results.NoContent();
    }

    private static async Task<TeamLoginResponse> ChangePasswordAsync(TeamPasswordRequest request, HttpContext context,
        TeamAccounts accounts, TeamSessions sessions)
    {
        var current = await sessions.RequireAsync(context, allowTemporaryPassword: true);
        TeamAccount account;
        try
        {
            account = await accounts.ChangePasswordAsync(current, request.CurrentPassword, request.NewPassword,
                context.RequestAborted);
        }
        catch (InvalidOperationException error) when (error.Message == "当前密码不正确或账号已失效。")
        {
            throw TeamFault.Invalid(error.Message);
        }
        catch (InvalidOperationException error) when (error.Message == "账号信息已变化，请重新登录后再试。")
        {
            throw new TeamFault(StatusCodes.Status409Conflict, error.Message);
        }
        catch (InvalidOperationException error)
        {
            throw TeamFault.Invalid(error.Message);
        }
        sessions.End(context);
        return sessions.Start(account);
    }

    private static IResult Logout(HttpContext context, TeamSessions sessions)
    {
        sessions.End(context);
        return Results.NoContent();
    }

    private static async Task<TeamWorkspace> ReadAsync(HttpContext context, TeamSessions sessions, TeamWorkspaces workspaces)
    {
        var account = await sessions.RequireAsync(context);
        return await workspaces.ReadAsync(account, context.RequestAborted);
    }

    private static async Task<TeamWorkspace> SaveAsync(HttpContext context, TeamSessions sessions,
        TeamWorkspaces workspaces)
    {
        var account = await sessions.RequireAsync(context, root: true);
        var request = await ReadWorkspaceBodyAsync(context);
        return await workspaces.SaveAsync(account, request, replace: false, context.RequestAborted);
    }

    private static async Task<TeamWorkspace> CleanDeletedPeopleAsync(TeamWorkspaceRevision request, HttpContext context,
        TeamSessions sessions, TeamWorkspaces workspaces)
    {
        var account = await sessions.RequireAsync(context, root: true);
        return await workspaces.CleanDeletedPeopleAsync(account, request, context.RequestAborted);
    }

    private static async Task<TeamWorkspace> ImportAsync(HttpContext context, TeamSessions sessions,
        TeamWorkspaces workspaces)
    {
        var account = await sessions.RequireAsync(context, root: true);
        var request = await ReadWorkspaceBodyAsync(context);
        return await workspaces.SaveAsync(account, request, replace: true, context.RequestAborted);
    }

    private static async Task<TeamWorkspace> ReadWorkspaceBodyAsync(HttpContext context)
    {
        // 通过 root 鉴权后才扩大本次请求上限并读取导入或保存内容。
        var limit = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (limit is { IsReadOnly: false }) limit.MaxRequestBodySize = MaximumWorkspaceBodyBytes;
        try
        {
            var request = await context.Request.ReadFromJsonAsync<TeamWorkspace>(context.RequestAborted);
            return request ?? throw TeamFault.Invalid("缺少工作区数据。");
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or NotSupportedException)
        {
            throw TeamFault.Invalid("工作区请求格式不正确。");
        }
    }

    private static async Task<TeamWorkspace> ExportAsync(HttpContext context, TeamSessions sessions, TeamWorkspaces workspaces)
    {
        var account = await sessions.RequireAsync(context, root: true);
        return await workspaces.ReadAsync(account, context.RequestAborted);
    }

    private static async Task<CreatedMemberTask> CreateTaskAsync(MemberTaskRequest request, HttpContext context, TeamSessions sessions, TeamWorkspaces workspaces)
    {
        var account = await sessions.RequireAsync(context);
        return await workspaces.CreateTaskAsync(account, request, context.RequestAborted);
    }

    private static async Task<TeamWorkspace> PreviewTaskAsync(string id, string projectId, HttpContext context, TeamSessions sessions, TeamWorkspaces workspaces)
    {
        var account = await sessions.RequireAsync(context);
        return await workspaces.PreviewTaskAsync(account, projectId, id, context.RequestAborted);
    }

    private static async Task<TeamClaimableTask[]> ReadClaimableTasksAsync(string? projectId, HttpContext context,
        TeamSessions sessions, TeamWorkspaces workspaces)
    {
        var account = await sessions.RequireAsync(context);
        return await workspaces.ReadClaimableTasksAsync(account, projectId, context.RequestAborted);
    }

    private static async Task<TeamWorkspace> ClaimTasksAsync(TeamTaskClaim request, HttpContext context,
        TeamSessions sessions, TeamWorkspaces workspaces)
    {
        var account = await sessions.RequireAsync(context);
        return await workspaces.ClaimTasksAsync(account, request, context.RequestAborted);
    }

    private static async Task<TeamWorkspace> SetTaskStatusAsync(string id, TeamTaskStatus request, HttpContext context,
        TeamSessions sessions, TeamWorkspaces workspaces)
    {
        var account = await sessions.RequireAsync(context);
        if (account.IsRoot) throw TeamFault.Invalid("请使用工作区管理方式更新任务。");
        return await workspaces.SetStatusAsync(account, id, request, context.RequestAborted);
    }

    private static async Task<TeamWorkspace> ChangeTaskAsync(string id, TeamTaskChange request, HttpContext context,
        TeamSessions sessions, TeamWorkspaces workspaces)
    {
        var account = await sessions.RequireAsync(context);
        return await workspaces.ChangeTaskAsync(account, id, request, context.RequestAborted);
    }

    private static async Task<TeamAccountInfo> ReadAccountAsync(string id, HttpContext context, TeamSessions sessions,
        TeamAccounts accounts)
    {
        var administrator = await sessions.RequireAsync(context, root: true);
        string? username = await accounts.GetUsernameAsync(administrator, id, context.RequestAborted);
        return new TeamAccountInfo(username ?? "");
    }

    private static async Task<TeamAccountInfo> SetAccountAsync(string id, TeamAccountInfo request, HttpContext context,
        TeamSessions sessions, TeamAccounts accounts)
    {
        var administrator = await sessions.RequireAsync(context, root: true);
        try
        {
            string username = await accounts.SetUsernameAsync(administrator, id, request.Username, context.RequestAborted);
            return new TeamAccountInfo(username);
        }
        catch (InvalidOperationException error) when (error.InnerException is PostgresException postgres
            && postgres.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            throw new TeamFault(StatusCodes.Status409Conflict, error.Message);
        }
        catch (InvalidOperationException error)
        {
            throw TeamFault.Invalid(error.Message);
        }
    }

    private static async Task<IResult> ResetAccountAsync(string id, HttpContext context, TeamSessions sessions,
        TeamAccounts accounts)
    {
        var administrator = await sessions.RequireAsync(context, root: true);
        await accounts.ResetAsync(administrator, id, context.RequestAborted);
        return Results.NoContent();
    }
}
