// SPDX-License-Identifier: Apache-2.0
#nullable enable

using System.Data;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Npgsql;

namespace LaoQin.ProgressManager.Server;

internal sealed record TeamAccount(string Username, string PersonId, bool IsRoot, bool MustChangePassword, long Revision);

internal sealed class TeamAccounts
{
    private const string RootUsername = "root";
    private const string TemporaryPassword = "123456";
    private const int MaximumUsernameLength = 64;
    private const int MaximumPasswordLength = 256;
    private const string ActiveAccountFilter = """
        a.status = 1 AND (a.username = 'root' OR EXISTS (
            SELECT 1 FROM ONLY public.laoqin_people AS person WHERE person.id = a.person_id AND person.deleted = 0))
        """;
    private readonly string connectionString;
    private readonly PasswordHasher<TeamAccounts> passwordHasher;
    private readonly string unknownAccountHash;

    internal TeamAccounts(string connectionString)
    {
        this.connectionString = connectionString;
        passwordHasher = new PasswordHasher<TeamAccounts>(Options.Create(new PasswordHasherOptions
        {
            IterationCount = 210_000
        }));
        unknownAccountHash = passwordHasher.HashPassword(this, TemporaryPassword);
    }

    internal async Task EnsureRootAsync(string? initialPassword, CancellationToken cancellationToken)
    {
        if (await FindAsync(RootUsername, cancellationToken).ConfigureAwait(false) != null)
            return;

        if (initialPassword is null)
            throw new InvalidOperationException("首次启动服务时，请配置 root 初始密码。");
        CheckNewPassword(initialPassword);

        // 初始密码只用于创建 root，服务重启不会重置已有密码。
        const string sql = """
            INSERT INTO public.a_team_accounts
                (id, username, person_id, password_hash, must_change_password, revision, create_time, update_time, status)
            VALUES ('root', 'root', '', $1, false, pg_catalog.nextval('public.a_team_accounts_revision_seq'),
                CURRENT_TIMESTAMP AT TIME ZONE 'UTC', CURRENT_TIMESTAMP AT TIME ZONE 'UTC', 1)
            ON CONFLICT (username) DO NOTHING
            """;
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue(passwordHasher.HashPassword(this, initialPassword));
        var created = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        if (created == 0 && await FindAsync(RootUsername, cancellationToken).ConfigureAwait(false) == null)
            throw new InvalidOperationException("root 账号已停用，请联系数据库管理员。");
    }

    internal async Task<TeamAccount?> AuthenticateAsync(string username, string password, CancellationToken cancellationToken)
    {
        var normalized = NormalizeUsername(username);
        if (normalized is null || !IsPasswordInput(password))
            return null;

        // 存在与不存在的合法账号都执行相同的密码校验操作。
        var credential = await ReadCredentialAsync(normalized, cancellationToken).ConfigureAwait(false);
        var result = passwordHasher.VerifyHashedPassword(this, credential?.Hash ?? unknownAccountHash, password);
        return result == PasswordVerificationResult.Failed ? null : credential?.Account;
    }

    internal async Task<TeamAccount?> FindAsync(string username, CancellationToken cancellationToken)
    {
        var normalized = NormalizeUsername(username);
        if (normalized is null)
            return null;

        var credential = await ReadCredentialAsync(normalized, cancellationToken).ConfigureAwait(false);
        return credential?.Account;
    }

    internal async Task<string?> GetUsernameAsync(TeamAccount administrator, string personId, CancellationToken cancellationToken)
    {
        CheckPersonId(personId);
        const string sql = """
            SELECT a.username FROM ONLY public.laoqin_people AS person
            LEFT JOIN ONLY public.a_team_accounts AS a ON person.id = a.person_id
            WHERE person.id = $1 AND person.deleted = 0
            """;
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        await RequireSessionAsync(connection, transaction, administrator, lockAccount: false, cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue(personId);
        var username = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return username is null ? throw TeamFault.Missing("人员不存在或已经删除。") : username as string;
    }

    internal async Task<string> SetUsernameAsync(TeamAccount administrator, string personId, string username,
        CancellationToken cancellationToken)
    {
        CheckPersonId(personId);
        var normalized = NormalizeUsername(username);
        if (normalized is null)
            throw new InvalidOperationException("请填写有效的登录账号（1 至 64 位，可以使用字母、数字、点、下划线和短横线）。");
        if (normalized == RootUsername)
            throw new InvalidOperationException("root 是系统保留账号。");

        // 并发保存同一人员时由唯一约束保证只有一个账号。改名保留密码，只有实际改名才使会话失效。
        const string sql = """
            INSERT INTO public.a_team_accounts AS account
                (id, username, person_id, password_hash, must_change_password, revision, create_time, update_time, status)
            SELECT $1, $2, person.id, $3, true, pg_catalog.nextval('public.a_team_accounts_revision_seq'),
                CURRENT_TIMESTAMP AT TIME ZONE 'UTC', CURRENT_TIMESTAMP AT TIME ZONE 'UTC', 1
            FROM ONLY public.laoqin_people AS person WHERE person.id = $4 AND person.deleted = 0
            ON CONFLICT (person_id) DO UPDATE SET username = EXCLUDED.username,
                revision = CASE WHEN account.username <> EXCLUDED.username THEN EXCLUDED.revision ELSE account.revision END,
                update_time = CASE WHEN account.username <> EXCLUDED.username THEN EXCLUDED.update_time ELSE account.update_time END
            """;
        string temporaryHash = passwordHasher.HashPassword(this, TemporaryPassword);
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        await LockManagedPersonAsync(connection, transaction, administrator, personId, cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue(Guid.NewGuid().ToString("N"));
        command.Parameters.AddWithValue(normalized);
        command.Parameters.AddWithValue(temporaryHash);
        command.Parameters.AddWithValue(personId);
        try
        {
            if (await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
                throw TeamFault.Missing("人员不存在或已经删除。");
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation
            && exception.ConstraintName == "a_team_accounts_username_key")
        {
            throw new InvalidOperationException("此登录账号已被使用。", exception);
        }
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return normalized;
    }

    internal async Task ResetAsync(TeamAccount administrator, string personId, CancellationToken cancellationToken)
    {
        CheckPersonId(personId);

        // 重置密码和更换会话版本使用同一次写入，避免旧密码和旧会话继续使用。
        const string sql = """
            UPDATE ONLY public.a_team_accounts AS a SET password_hash = $1, must_change_password = true,
                revision = pg_catalog.nextval('public.a_team_accounts_revision_seq'), update_time = CURRENT_TIMESTAMP AT TIME ZONE 'UTC'
            FROM ONLY public.laoqin_people AS person
            WHERE a.person_id = $2 AND a.person_id = person.id AND person.deleted = 0
            """;
        string temporaryHash = passwordHasher.HashPassword(this, TemporaryPassword);
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        await LockManagedPersonAsync(connection, transaction, administrator, personId, cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue(temporaryHash);
        command.Parameters.AddWithValue(personId);
        if (await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
            throw TeamFault.Missing("该人员尚未设置登录账号。");
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task LockManagedPersonAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        TeamAccount administrator, string personId, CancellationToken cancellationToken)
    {
        // 先锁 root 的有效会话，再锁人员。管理员改密和人员删除都与员工账号管理串行。
        await RequireSessionAsync(connection, transaction, administrator, lockAccount: true, cancellationToken);
        const string sql = "SELECT 1 FROM ONLY public.laoqin_people WHERE id = $1 AND deleted = 0 FOR SHARE";
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue(personId);
        if (await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not int)
            throw TeamFault.Missing("人员不存在或已经删除。");
    }

    internal static async Task DeleteForPeopleAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        string[] personIds, CancellationToken cancellationToken)
    {
        if (personIds.Length == 0) return;

        // 管理员账号没有关联人员。员工账号必须与人员删除在同一事务提交。
        const string sql = "DELETE FROM ONLY public.a_team_accounts WHERE person_id <> '' AND person_id = ANY($1)";
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue(personIds);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    internal async Task<TeamAccount> ChangePasswordAsync(TeamAccount session, string currentPassword, string newPassword,
        CancellationToken cancellationToken)
    {
        var account = await AuthenticateAsync(session.Username, currentPassword, cancellationToken).ConfigureAwait(false);
        if (account is null)
            throw new InvalidOperationException("当前密码不正确或账号已失效。");
        if (account.Revision != session.Revision)
            throw TeamFault.SignedOut();
        CheckNewPassword(newPassword);
        if (string.Equals(currentPassword, newPassword, StringComparison.Ordinal))
            throw new InvalidOperationException("新密码不能和当前密码相同。");

        // 条件写防止密码校验后有其他请求重置、改名或修改同一账号。
        const string sql = $"""
            UPDATE ONLY public.a_team_accounts AS a SET password_hash = $1, must_change_password = false,
                revision = pg_catalog.nextval('public.a_team_accounts_revision_seq'), update_time = CURRENT_TIMESTAMP AT TIME ZONE 'UTC'
            WHERE a.username = $2 AND a.revision = $3 AND {ActiveAccountFilter}
            RETURNING a.username, a.person_id, a.must_change_password, a.revision
            """;
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue(passwordHasher.HashPassword(this, newPassword));
        command.Parameters.AddWithValue(account.Username);
        command.Parameters.AddWithValue(session.Revision);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            throw new InvalidOperationException("账号信息已变化，请重新登录后再试。");
        return ReadAccount(reader);
    }

    internal static async Task RequireSessionAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        TeamAccount account, bool lockAccount, CancellationToken cancellationToken)
    {
        const string sql = $"""
            SELECT 1 FROM ONLY public.a_team_accounts AS a
            WHERE a.username = $1 AND a.person_id = $2 AND a.revision = $3
              AND NOT a.must_change_password AND {ActiveAccountFilter}
            """;
        // 工作区写事务持有账号共享锁，直到任务提交。重置密码和改名与它互斥。
        await using var command = new NpgsqlCommand(lockAccount ? sql + " FOR SHARE OF a" : sql, connection, transaction);
        command.Parameters.AddWithValue(account.Username);
        command.Parameters.AddWithValue(account.PersonId);
        command.Parameters.AddWithValue(account.Revision);
        if (await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not int)
            throw TeamFault.SignedOut();
    }

    private async Task<Credential?> ReadCredentialAsync(string username, CancellationToken cancellationToken)
    {
        // 人员被删除时，账号即使仍有历史记录，也不能用于登录或授权。
        const string sql = $"""
            SELECT a.username, a.person_id, a.must_change_password, a.revision, a.password_hash
            FROM ONLY public.a_team_accounts AS a
            WHERE a.username = $1 AND {ActiveAccountFilter}
            """;
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue(username);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? new Credential(ReadAccount(reader), reader.GetString(4))
            : null;
    }

    private static TeamAccount ReadAccount(NpgsqlDataReader reader)
    {
        var username = reader.GetString(0);
        return new TeamAccount(username, reader.GetString(1), username == RootUsername, reader.GetBoolean(2), reader.GetInt64(3));
    }

    private async Task<NpgsqlConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var connection = new NpgsqlConnection(connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static string? NormalizeUsername(string? username)
    {
        if (string.IsNullOrWhiteSpace(username) || username.Length > MaximumUsernameLength)
            return null;
        try
        {
            username = username.Trim().Normalize(NormalizationForm.FormC);
        }
        catch (ArgumentException)
        {
            // 无效的 Unicode 编码按无效账号处理。
            return null;
        }
        if (username.Length > MaximumUsernameLength)
            return null;
        foreach (var character in username.EnumerateRunes())
        {
            if (!Rune.IsLetterOrDigit(character) && character.Value is not ('-' or '_' or '.'))
                return null;
        }
        return username.ToLowerInvariant();
    }

    private static void CheckPersonId(string? personId)
    {
        if (string.IsNullOrWhiteSpace(personId))
            throw TeamFault.Invalid("人员标识无效。");
    }

    private static bool IsPasswordInput(string? password) => password is { Length: > 0 and <= MaximumPasswordLength };

    private static void CheckNewPassword(string? password)
    {
        if (string.IsNullOrWhiteSpace(password))
            throw new InvalidOperationException("请输入密码。");
        if (password.Length > MaximumPasswordLength)
            throw new InvalidOperationException($"密码不能超过 {MaximumPasswordLength} 位。");
    }

    private sealed record Credential(TeamAccount Account, string Hash);
}
