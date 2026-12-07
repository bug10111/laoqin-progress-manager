// SPDX-License-Identifier: Apache-2.0
#nullable enable

using System.Data;
using LaoQin.ProgressManager.Server;
using Npgsql;

namespace LaoQin.ProgressManager;

internal sealed partial class CloudClient
{
    private const string ClaimableTeamTaskFilter = "project_id = @project AND status = '待执行' AND person_id IS NULL";

    internal static string TeamConnection(string connection) => NormalizeConnection(connection);

    internal static Task CheckTeamWorkspaceAsync(string connection, CancellationToken cancellationToken) =>
        WithWorkspaceAsync(connection, ReadVersionAsync, cancellationToken: cancellationToken);

    internal static Task<AppData> ReadTeamWorkspaceAsync(string connection, TeamAccount account,
        CancellationToken cancellationToken) => WithWorkspaceAsync(connection, async (db, transaction) =>
    {
        // 在同一数据库快照里复验会话并读取业务数据。
        await TeamAccounts.RequireSessionAsync(db, transaction, account, lockAccount: false, cancellationToken);
        long generation = await ReadVersionAsync(db, transaction);
        string? personId = account.IsRoot ? null : account.PersonId;
        var data = await RelationalWorkspace.ReadAsync(db, transaction, CloudRepository.Prefix, personId, cancellationToken);
        data.CloudGeneration = generation;
        return data;
    }, IsolationLevel.RepeatableRead, cancellationToken);

    internal static Task<AppData> ReadClaimableDetailAsync(string connection, TeamAccount account, string projectId,
        string id, CancellationToken cancellationToken) => WithWorkspaceAsync(connection, async (db, transaction) =>
    {
        await TeamAccounts.RequireSessionAsync(db, transaction, account, lockAccount: false, cancellationToken);
        await ReadVersionAsync(db, transaction);
        return await RelationalWorkspace.ReadAsync(db, transaction, CloudRepository.Prefix, account.PersonId, cancellationToken, id, projectId);
    }, IsolationLevel.RepeatableRead, cancellationToken);

    internal static Task<TeamClaimableTask[]> ReadClaimableTeamTasksAsync(string connection, TeamAccount account,
        string projectId, CancellationToken cancellationToken) => WithWorkspaceAsync(connection, async (db, transaction) =>
    {
        await TeamAccounts.RequireSessionAsync(db, transaction, account, lockAccount: false, cancellationToken);
        await ReadVersionAsync(db, transaction);

        // 由数据库过滤候选，成员只能看到接取所需的标识和名称。
        const string sql = $"SELECT id, name FROM ONLY public.laoqin_tasks WHERE {ClaimableTeamTaskFilter} ORDER BY sort_order, id";
        await using var command = new NpgsqlCommand(sql, db, transaction);
        command.Parameters.AddWithValue("project", projectId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var tasks = new List<TeamClaimableTask>();
        while (await reader.ReadAsync(cancellationToken))
            tasks.Add(new TeamClaimableTask(reader.GetString(0), reader.GetString(1)));
        return tasks.ToArray();
    }, IsolationLevel.RepeatableRead, cancellationToken);

    internal static Task<AppData> ClaimTeamTasksAsync(string connection, TeamAccount account, string projectId,
        IReadOnlySet<string> taskIds, Action<AppData> recordClaim, CancellationToken cancellationToken) =>
        WithWorkspaceAsync(connection, async (db, transaction) =>
        {
            long generation = await LockTeamWriteAsync(db, transaction, account, cancellationToken);

            // 领用条件在写入时重新执行。少写一条就抛出冲突，整个事务回滚。
            const string sql = $"UPDATE ONLY public.laoqin_tasks SET person_id = @person WHERE {ClaimableTeamTaskFilter} AND id = ANY(@tasks)";
            await using var command = new NpgsqlCommand(sql, db, transaction);
            command.Parameters.AddWithValue("person", account.PersonId);
            command.Parameters.AddWithValue("project", projectId);
            command.Parameters.AddWithValue("tasks", taskIds.ToArray());
            int affected = await command.ExecuteNonQueryAsync(cancellationToken);
            if (affected != taskIds.Count)
                throw new TeamFault(StatusCodes.Status409Conflict, "所选任务有变化，请刷新后重新接取。");

            // 归属已在同一事务内建立。用员工视图读取新归属的任务，再写入对应时间线。
            var before = await RelationalWorkspace.ReadAsync(db, transaction, CloudRepository.Prefix, account.PersonId, cancellationToken);
            var after = before.Copy();
            recordClaim(after);
            await RelationalWorkspace.ApplyAsync(db, transaction, CloudRepository.Prefix, before, after,
                taskOnly: true, cancellationToken: cancellationToken);
            after.CloudGeneration = generation;
            await transaction.CommitAsync(cancellationToken);
            return after;
        }, cancellationToken: cancellationToken);

    internal static Task<AppData> WriteTeamWorkspaceAsync(string connection, TeamAccount account,
        Func<AppData, AppData> update, bool replace, CancellationToken cancellationToken, bool taskOnly = false) =>
        WithWorkspaceAsync(connection, async (db, transaction) =>
        {
            long generation = await LockTeamWriteAsync(db, transaction, account, cancellationToken);
            string? personId = account.IsRoot ? null : account.PersonId;
            var before = await RelationalWorkspace.ReadAsync(db, transaction, CloudRepository.Prefix, personId, cancellationToken);
            before.CloudGeneration = generation;
            var after = update(before);

            bool saveTasksOnly = taskOnly || personId != null;
            await RelationalWorkspace.ApplyAsync(db, transaction, CloudRepository.Prefix, before, after,
                taskOnly: saveTasksOnly, cancellationToken: cancellationToken);

            // 物理删除人员时先取得人员行锁，等待并发账号设置结束后再清理关联账号。
            if (!saveTasksOnly)
            {
                var remainingIds = after.People.Select(person => person.Id).ToHashSet(StringComparer.Ordinal);
                var removedPeople = before.People.Where(person => !remainingIds.Contains(person.Id));
                var removedIds = removedPeople.Select(person => person.Id).ToArray();
                await TeamAccounts.DeleteForPeopleAsync(db, transaction, removedIds, cancellationToken);
            }

            after.CloudGeneration = replace
                ? await CloudRepository.AdvanceDataGenerationAsync(db, transaction) : generation;
            await transaction.CommitAsync(cancellationToken);
            return after;
        }, cancellationToken: cancellationToken);

    private static async Task<long> LockTeamWriteAsync(NpgsqlConnection db, NpgsqlTransaction transaction,
        TeamAccount account, CancellationToken cancellationToken)
    {
        // 所有团队写入先锁工作区，再锁账号并重新校验会话。
        long generation = await ReadVersionAsync(db, transaction, " FOR UPDATE");
        await TeamAccounts.RequireSessionAsync(db, transaction, account, lockAccount: true, cancellationToken);
        return generation;
    }

    private static async Task<long> ReadVersionAsync(NpgsqlConnection db, NpgsqlTransaction transaction, string rowLock = "")
    {
        var credential = await CloudRepository.ReadCredentialAsync(db, transaction, rowLock);
        if (credential.MigrationPending) throw MigrationRequired();
        return credential.DataGeneration;
    }

    private static Task<long> ReadVersionAsync(NpgsqlConnection db, NpgsqlTransaction transaction) =>
        ReadVersionAsync(db, transaction, "");
}
