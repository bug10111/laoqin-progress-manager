// SPDX-License-Identifier: Apache-2.0
#nullable enable

using System;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace LaoQin.ProgressManager;

internal sealed class TeamClient : IDisposable
{
    private readonly HttpClient http;
    private string? token;

    internal TeamIdentity Identity { get; private set; } = null!;
    internal Uri ServiceUri => http.BaseAddress!;

    private TeamClient(Uri address)
    {
        // 禁止重定向，避免登录请求被转发到其他地址。
        http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        {
            BaseAddress = address,
            Timeout = TimeSpan.FromSeconds(45),
            MaxResponseContentBufferSize = 128 * 1024 * 1024
        };
    }

    internal static async Task<Uri> VerifyServiceAsync(string serviceUrl, CancellationToken cancellationToken = default)
    {
        using var client = new TeamClient(ParseAddress(serviceUrl));
        client.http.Timeout = TimeSpan.FromSeconds(10);
        client.http.MaxResponseContentBufferSize = 64 * 1024;
        var health = await client.RequestAsync<ServiceHealth>(HttpMethod.Get, "health", null, cancellationToken).ConfigureAwait(false);
        if (health.Status != "ok")
            throw new InvalidOperationException("此地址的团队服务尚未就绪，请检查后重试。");
        return client.ServiceUri;
    }

    private sealed record ServiceHealth(string Status);

    internal static async Task<TeamClient> LoginAsync(string serviceUrl, string username, string password, CancellationToken cancellationToken = default)
    {
        var client = new TeamClient(ParseAddress(serviceUrl));
        try
        {
            var request = new TeamLoginRequest(username.Trim(), password);
            var result = await client.RequestAsync<TeamLoginResponse>(HttpMethod.Post, "api/auth/login", request, cancellationToken).ConfigureAwait(false);
            client.UseSession(result);
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private static Uri ParseAddress(string address)
    {
        if (!TryNormalizeServiceAddress(address, out var uri))
            throw new InvalidOperationException("请输入有效的 HTTP 或 HTTPS 团队服务地址。");
        return uri;
    }

    internal static bool TryNormalizeServiceAddress(string? address, [NotNullWhen(true)] out Uri? normalized)
    {
        normalized = null;
        if (!Uri.TryCreate(address?.Trim(), UriKind.Absolute, out var uri) || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return false;

        normalized = new Uri(uri.AbsoluteUri.TrimEnd('/') + '/');
        return true;
    }

    private void UseSession(TeamLoginResponse session)
    {
        if (string.IsNullOrWhiteSpace(session.Token) || session.Identity is null)
            throw new InvalidOperationException("团队服务返回了无效的登录信息。");
        token = session.Token;
        Identity = session.Identity;
    }

    internal async Task ChangePasswordAsync(string currentPassword, string newPassword, CancellationToken cancellationToken = default)
    {
        var request = new TeamPasswordRequest(currentPassword, newPassword);
        var result = await RequestAsync<TeamLoginResponse>(HttpMethod.Put, "api/auth/password", request, cancellationToken).ConfigureAwait(false);
        UseSession(result);
    }

    internal async Task LogoutAsync(CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync(HttpMethod.Post, "api/auth/logout", null, cancellationToken).ConfigureAwait(false);
        token = null;
    }

    internal Task<TeamWorkspace> ReadAsync(CancellationToken cancellationToken = default) =>
        RequestAsync<TeamWorkspace>(HttpMethod.Get, "api/workspace", null, cancellationToken);

    internal async Task HeartbeatAsync(CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync(HttpMethod.Get, "api/auth/heartbeat", null, cancellationToken).ConfigureAwait(false);
    }

    internal Task<TeamWorkspace> SaveAsync(TeamWorkspace workspace, CancellationToken cancellationToken = default) =>
        RequestAsync<TeamWorkspace>(HttpMethod.Put, "api/workspace", workspace, cancellationToken);

    internal Task<TeamWorkspace> CleanDeletedPeopleAsync(string revision, CancellationToken cancellationToken = default) =>
        RequestAsync<TeamWorkspace>(HttpMethod.Post, "api/workspace/clean-deleted-people", new TeamWorkspaceRevision(revision), cancellationToken);

    internal Task<TeamWorkspace> ImportAsync(TeamWorkspace workspace, CancellationToken cancellationToken = default) =>
        RequestAsync<TeamWorkspace>(HttpMethod.Post, "api/workspace/import", workspace, cancellationToken);

    internal Task<TeamWorkspace> ExportAsync(CancellationToken cancellationToken = default) =>
        RequestAsync<TeamWorkspace>(HttpMethod.Get, "api/workspace/export", null, cancellationToken);

    internal Task<TeamWorkspace> PreviewTaskAsync(string projectId, string id, CancellationToken cancellationToken) =>
        RequestAsync<TeamWorkspace>(HttpMethod.Get, $"api/tasks/claimable/{Uri.EscapeDataString(id)}?projectId={Uri.EscapeDataString(projectId)}", null, cancellationToken);

    internal Task<CreatedMemberTask> CreateTaskAsync(MemberTaskRequest request, CancellationToken cancellationToken) =>
        RequestAsync<CreatedMemberTask>(HttpMethod.Post, "api/tasks", request, cancellationToken);

    internal Task<TeamClaimableTask[]> ReadClaimableTasksAsync(string projectId, CancellationToken cancellationToken = default) =>
        RequestAsync<TeamClaimableTask[]>(HttpMethod.Get, $"api/tasks/claimable?projectId={Uri.EscapeDataString(projectId)}", null, cancellationToken);

    internal Task<TeamWorkspace> ClaimTasksAsync(TeamTaskClaim claim, CancellationToken cancellationToken = default) =>
        RequestAsync<TeamWorkspace>(HttpMethod.Post, "api/tasks/claim", claim, cancellationToken);

    internal Task<TeamWorkspace> SetStatusAsync(string taskId, TeamTaskStatus task, CancellationToken cancellationToken = default) =>
        RequestAsync<TeamWorkspace>(HttpMethod.Put, $"api/tasks/{Uri.EscapeDataString(taskId)}/status", task, cancellationToken);

    internal Task<TeamWorkspace> ChangeTaskAsync(string taskId, TeamTaskChange change, CancellationToken cancellationToken = default) =>
        RequestAsync<TeamWorkspace>(HttpMethod.Post, $"api/tasks/{Uri.EscapeDataString(taskId)}/changes", change, cancellationToken);

    internal async Task<string> GetAccountAsync(string personId, CancellationToken cancellationToken = default)
    {
        var account = await RequestAsync<TeamAccountInfo>(HttpMethod.Get, AccountPath(personId), null, cancellationToken).ConfigureAwait(false);
        return account.Username;
    }

    internal async Task SetAccountAsync(string personId, string username, CancellationToken cancellationToken = default)
    {
        var account = new TeamAccountInfo(username);
        await RequestAsync<TeamAccountInfo>(HttpMethod.Put, AccountPath(personId), account, cancellationToken).ConfigureAwait(false);
    }

    internal async Task ResetPasswordAsync(string personId, CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync(HttpMethod.Post, AccountPath(personId) + "/reset", null, cancellationToken).ConfigureAwait(false);
    }

    private static string AccountPath(string personId) => $"api/people/{Uri.EscapeDataString(personId)}/account";

    private async Task<T> RequestAsync<T>(HttpMethod method, string path, object? payload, CancellationToken cancellationToken) where T : class
    {
        using var response = await SendAsync(method, path, payload, cancellationToken).ConfigureAwait(false);
        try
        {
            return await response.Content.ReadFromJsonAsync<T>(cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException("团队服务返回了空响应。");
        }
        catch (Exception error) when (error is JsonException or NotSupportedException)
        {
            throw new InvalidOperationException("团队服务响应格式不正确，请检查服务地址及版本。", error);
        }
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? payload, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, path);
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (payload is not null)
            request.Content = JsonContent.Create(payload, payload.GetType());

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException error)
        {
            throw new InvalidOperationException("无法连接团队服务，请检查服务地址和网络。", error);
        }
        catch (OperationCanceledException error) when (!cancellationToken.IsCancellationRequested)
        {
            throw new InvalidOperationException("团队服务响应超时，请稍后重试。", error);
        }

        if (response.IsSuccessStatusCode)
            return response;

        using (response)
        {
            string message = response.StatusCode switch
            {
                HttpStatusCode.Unauthorized when token is not null => "登录已失效，请重新登录。",
                HttpStatusCode.Unauthorized => "账号或密码不正确。",
                HttpStatusCode.Forbidden => "当前账号没有此操作权限。",
                HttpStatusCode.TooManyRequests => "请求过于频繁，请稍后重试。",
                _ => $"团队服务未完成操作（{(int)response.StatusCode}）。"
            };
            if (response.Content.Headers.ContentType?.MediaType == "application/json")
            {
                try
                {
                    var detail = await response.Content.ReadFromJsonAsync<TeamApiError>(cancellationToken).ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(detail?.Message)) message = detail.Message;
                }
                catch (JsonException error)
                {
                    throw new InvalidOperationException(message, error);
                }
            }
            if (response.StatusCode == HttpStatusCode.Conflict)
                throw new WorkspaceConflictException(message);
            throw new InvalidOperationException(message);
        }
    }

    /// <summary>释放连接和当前登录令牌。</summary>
    public void Dispose()
    {
        token = null;
        http.Dispose();
    }
}
