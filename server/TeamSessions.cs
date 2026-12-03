// SPDX-License-Identifier: Apache-2.0
#nullable enable

using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Caching.Memory;

namespace LaoQin.ProgressManager.Server;

internal sealed class TeamSessions(TeamAccounts accounts) : IDisposable
{
    private sealed record Session(string Username, long Revision);
    private readonly MemoryCache sessions = new(new MemoryCacheOptions { SizeLimit = 4096 });

    internal TeamLoginResponse Start(TeamAccount account)
    {
        string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var options = new MemoryCacheEntryOptions
        {
            Size = 1,
            AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(12)
        };
        sessions.Set(Key(token), new Session(account.Username, account.Revision), options);
        var identity = new TeamIdentity(account.Username, account.PersonId, account.IsRoot, account.MustChangePassword);
        return new TeamLoginResponse(token, identity);
    }

    internal async Task<TeamAccount> RequireAsync(HttpContext context, bool root = false, bool allowTemporaryPassword = false)
    {
        string? key = RequestKey(context);
        if (key is null || !sessions.TryGetValue<Session>(key, out var session) || session is null)
            throw TeamFault.SignedOut();

        // 改密、改名和停用后，数据库中的新版本会立即使原令牌失效。
        var account = await accounts.FindAsync(session.Username, context.RequestAborted);
        if (account is null || account.Revision != session.Revision)
        {
            sessions.Remove(key);
            throw TeamFault.SignedOut();
        }
        if (account.MustChangePassword && !allowTemporaryPassword)
            throw TeamFault.Forbidden("请先修改临时密码。");
        if (root && !account.IsRoot)
            throw TeamFault.Forbidden("此操作由 root 管理。");
        return account;
    }

    internal void End(HttpContext context)
    {
        string? key = RequestKey(context);
        if (key != null) sessions.Remove(key);
    }

    private static string? RequestKey(HttpContext context)
    {
        if (!AuthenticationHeaderValue.TryParse(context.Request.Headers.Authorization, out var header)
            || !String.Equals(header.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase)
            || header.Parameter is not { Length: 64 } token)
            return null;
        return Key(token);
    }

    private static string Key(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    /// <summary>释放进程持有的登录会话。</summary>
    public void Dispose() => sessions.Dispose();
}
