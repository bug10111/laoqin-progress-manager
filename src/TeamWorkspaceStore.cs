// SPDX-License-Identifier: Apache-2.0

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace LaoQin.ProgressManager;

public sealed partial class Store
{
    private readonly TeamClient team;
    private readonly TeamLoginPreferences loginPreferences;
    private string teamRevision;

    internal bool IsTeam => team != null;
    internal bool IsRoot => team == null || team.Identity.IsRoot;
    internal string Username => team?.Identity.Username ?? CloudClient.Username;
    internal string PersonId => team?.Identity.PersonId ?? "";
    internal string TeamRevision => teamRevision;

    private Store(TeamClient client, string localDirectory)
    {
        team = client;
        loginPreferences = new TeamLoginPreferences(localDirectory);
        cloudGate = new SemaphoreSlim(1, 1);
        var serviceAddress = Encoding.UTF8.GetBytes(client.ServiceUri.AbsoluteUri);
        var serviceKey = Convert.ToHexString(SHA256.HashData(serviceAddress).AsSpan(0, 12));
        DirectoryPath = Path.Combine(localDirectory, "team-backups", serviceKey);
    }

    internal static async Task<Store> OpenTeamAsync(TeamClient client, string localDirectory, CancellationToken cancellationToken = default)
    {
        var store = new Store(client, localDirectory);
        try
        {
            await store.LoadTeamSnapshotAsync(cancellationToken);
            return store;
        }
        catch
        {
            store.Dispose();
            throw;
        }
    }

    private async Task LoadTeamSnapshotAsync(CancellationToken cancellationToken = default)
    {
        for (int attempt = 0; ; attempt++)
        {
            var workspace = await team.ReadAsync(cancellationToken);
            var snapshot = DecodeTeamSnapshot(workspace);
            if (IsRoot && snapshot.People.Exists(person => person.Deleted))
            {
                // 服务端用读到的版本清理，避免登录时上传整个工作区。
                try
                {
                    var saved = await team.CleanDeletedPeopleAsync(workspace.Revision, cancellationToken);
                    UseTeamSnapshot(saved);
                    return;
                }
                catch (WorkspaceConflictException) when (attempt == 0)
                {
                    Trace.TraceInformation("清理旧人员记录时工作区已更新，重新读取后重试。");
                    continue;
                }
            }

            UseTeamSnapshot(workspace.Revision, snapshot);
            return;
        }
    }

    private static AppData DecodeTeamSnapshot(TeamWorkspace workspace)
    {
        if (string.IsNullOrWhiteSpace(workspace.Revision))
            throw new InvalidOperationException("团队服务返回了无效的工作区数据。");
        return Decode(workspace.ReadBytes());
    }

    private void UseTeamSnapshot(TeamWorkspace workspace) => UseTeamSnapshot(workspace.Revision, DecodeTeamSnapshot(workspace));

    private void UseTeamSnapshot(string revision, AppData snapshot)
    {
        // 员工切换项目仅改变自己的视图，刷新后保留可用的项目选择。
        var projectId = Data?.CurrentProjectId;
        if (!IsRoot && snapshot.Projects.Any(project => project.Id == projectId))
            snapshot.CurrentProjectId = projectId;
        UseSnapshot(snapshot);
        teamRevision = revision;
    }

    private void RequireRoot()
    {
        if (!IsRoot)
            throw new InvalidOperationException("此操作仅限 root 账号。");
    }

    internal async Task<bool> ChangeTeamPasswordAsync(string current, string next)
    {
        await team.ChangePasswordAsync(current, next);
        try
        {
            loginPreferences.UpdatePassword(team.ServiceUri.AbsoluteUri, team.Identity.Username, next);
            return true;
        }
        catch (InvalidOperationException error)
        {
            Trace.TraceWarning("无法更新本机记住的密码：{0}", error.InnerException?.GetType().Name ?? error.GetType().Name);
            return false;
        }
    }

    internal Task LogoutTeamAsync() => team.LogoutAsync();

    internal Task HeartbeatTeamAsync(CancellationToken cancellationToken) => team.HeartbeatAsync(cancellationToken);

    internal Task<string> GetAccountAsync(string personId)
    {
        RequireRoot();
        return team.GetAccountAsync(personId);
    }

    internal Task SetAccountAsync(string personId, string username)
    {
        RequireRoot();
        return team.SetAccountAsync(personId, username);
    }

    internal Task ResetAccountPasswordAsync(string personId)
    {
        RequireRoot();
        return team.ResetPasswordAsync(personId);
    }

    internal async Task<TaskItem> PreviewTaskAsync(string projectId, string id, CancellationToken cancellationToken = default)
    {
        var snapshot = await team.PreviewTaskAsync(projectId, id, cancellationToken);
        return WorkspaceJson.Decode(snapshot.ReadBytes()).Tasks.Single(task => task.Id == id);
    }

    internal async Task<string> CreateTaskAsync(MemberTaskRequest request, CancellationToken cancellationToken = default)
    {
        await cloudGate.WaitAsync(cancellationToken);
        try
        {
            var result = await team.CreateTaskAsync(request, cancellationToken);
            UseTeamSnapshot(result.Workspace);
            return result.Id;
        }
        finally { cloudGate.Release(); }
    }

    internal Task<TeamClaimableTask[]> ReadClaimableTasksAsync(string projectId, CancellationToken cancellationToken = default) =>
        team.ReadClaimableTasksAsync(projectId, cancellationToken);

    internal async Task ClaimTasksAsync(string projectId, string[] taskIds, CancellationToken cancellationToken = default)
    {
        var request = new TeamTaskClaim(projectId, taskIds);
        await cloudGate.WaitAsync(cancellationToken);
        try
        {
            UseTeamSnapshot(await team.ClaimTasksAsync(request, cancellationToken));
        }
        finally
        {
            cloudGate.Release();
        }
    }

    internal async Task UpdateMemberStatusAsync(string taskId, string status, CancellationToken cancellationToken = default)
    {
        await cloudGate.WaitAsync(cancellationToken);
        try
        {
            var request = new TeamTaskStatus(teamRevision, status);
            UseTeamSnapshot(await team.SetStatusAsync(taskId, request, cancellationToken));
        }
        finally
        {
            cloudGate.Release();
        }
    }

    internal Task RenameTaskAsync(string taskId, string name, string revision) => IsTeam
        ? ChangeTeamTaskAsync(taskId, new TeamTaskChange(revision, "rename", name))
        : CommitAsync(data =>
        {
            var task = FindTaskForChange(data, taskId);
            var detail = Model.ChangeLine("任务名称", task.Name, name);
            if (detail.Length == 0) return;
            task.Name = name;
            Model.Record(data, task, "任务修改", task.Status, detail);
        });

    internal Task AppendTaskNoteAsync(string taskId, string note, string revision) => IsTeam
        ? ChangeTeamTaskAsync(taskId, new TeamTaskChange(revision, "appendNote", note))
        : CommitAsync(data =>
        {
            var task = FindTaskForChange(data, taskId);
            Model.Record(data, task, "追加备注", task.Status, "", note);
        });

    internal Task EditTaskNoteAsync(string taskId, int position, string note, string revision) => IsTeam
        ? ChangeTeamTaskAsync(taskId, new TeamTaskChange(revision, "editNote", note, position))
        : CommitAsync(data => Model.EditTimelineNote(FindTaskForChange(data, taskId), position, note));

    private static TaskItem FindTaskForChange(AppData data, string taskId) =>
        data.Tasks.Find(task => task.Id == taskId) ?? throw new InvalidOperationException("任务不存在或已被删除。");

    private async Task ChangeTeamTaskAsync(string taskId, TeamTaskChange change, CancellationToken cancellationToken = default)
    {
        await cloudGate.WaitAsync(cancellationToken);
        try
        {
            UseTeamSnapshot(await team.ChangeTaskAsync(taskId, change, cancellationToken));
        }
        finally
        {
            cloudGate.Release();
        }
    }
}
