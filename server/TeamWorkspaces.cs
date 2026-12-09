// SPDX-License-Identifier: Apache-2.0
#nullable enable

using System.Buffers.Binary;
using System.Runtime.Serialization;
using System.Security.Cryptography;

namespace LaoQin.ProgressManager.Server;

internal sealed class TeamWorkspaces(string connection)
{
    private const int MaximumTaskNameLength = 500;

    internal async Task<TeamWorkspace> ReadAsync(TeamAccount account, CancellationToken cancellationToken)
    {
        var data = await CloudClient.ReadTeamWorkspaceAsync(connection, account, cancellationToken);
        return Snapshot(data);
    }

    internal async Task<TeamWorkspace> SaveAsync(TeamAccount account, TeamWorkspace request, bool replace,
        CancellationToken cancellationToken)
    {
        var replacement = Decode(request);
        var data = await CloudClient.WriteTeamWorkspaceAsync(connection, account, before =>
        {
            RequireRevision(before, request.Revision);

            // 旧客户端或备份仍可能提交删除标记，持久化前统一解除任务关联并移除人员。
            Model.RemoveDeletedPeople(replacement);
            if (!replace) PreserveStorageKeys(before, replacement, account.Username);
            return replacement;
        }, replace, cancellationToken);
        return Snapshot(data);
    }

    internal async Task<TeamWorkspace> CleanDeletedPeopleAsync(TeamAccount account, TeamWorkspaceRevision request,
        CancellationToken cancellationToken)
    {
        var data = await CloudClient.WriteTeamWorkspaceAsync(connection, account, before =>
        {
            // 在写事务中校验版本，再清理这次读到的存量人员和任务。
            RequireRevision(before, request.Revision);
            var updated = before.Copy();
            if (Model.RemoveDeletedPeople(updated)) PreserveStorageKeys(before, updated, account.Username);
            return updated;
        }, replace: false, cancellationToken);
        return Snapshot(data);
    }

    internal async Task<CreatedMemberTask> CreateTaskAsync(TeamAccount account, MemberTaskRequest request, CancellationToken cancellationToken)
    {
        RequireTaskClaimant(account);
        var name = RequiredText(request.Name?.Trim(), "任务名称", MaximumTaskNameLength);
        // 旧客户端未传状态时沿用原有初始状态；新请求必须使用现有状态集合。
        var status = request.Status is null ? "待执行" : ValidStatus(request.Status);
        if (!Model.IsDate(request.Start) || !Model.IsDate(request.End) || String.CompareOrdinal(request.Start, request.End) > 0)
            throw TeamFault.Invalid("请选择正确、完整的计划起止日期。");
        if (!Model.Priorities.Contains(request.Priority) || request.Note?.Length > Model.ChangeNoteMaxLength)
            throw TeamFault.Invalid("优先级或备注无效。");

        var id = Model.Id();
        var data = await CloudClient.WriteTeamWorkspaceAsync(connection, account, before =>
        {
            if (!before.Projects.Any(project => project.Id == request.ProjectId))
                throw TeamFault.Invalid("项目不存在。");
            var after = before.Copy();
            var task = new TaskItem { Id = id, Name = name, ProjectId = request.ProjectId, PersonId = account.PersonId,
                Status = status, Priority = request.Priority, Start = request.Start, End = request.End, InGantt = true };
            after.Tasks.Add(task);
            Model.Record(after, task, "创建任务", "", "", request.Note);
            return after;
        }, false, cancellationToken, taskOnly: true);
        return new CreatedMemberTask(id, Snapshot(data));
    }

    internal async Task<TeamWorkspace> PreviewTaskAsync(TeamAccount account, string projectId, string id, CancellationToken cancellationToken)
    {
        RequireTaskClaimant(account);
        var data = await CloudClient.ReadClaimableDetailAsync(connection, account, projectId, id, cancellationToken);
        if (data.Tasks.Count != 1) throw TeamFault.Invalid("该任务已不可接取。");
        return Snapshot(data);
    }

    internal Task<TeamClaimableTask[]> ReadClaimableTasksAsync(TeamAccount account, string? projectId,
        CancellationToken cancellationToken)
    {
        RequireTaskClaimant(account);
        return CloudClient.ReadClaimableTeamTasksAsync(connection, account, RequiredText(projectId, "项目"), cancellationToken);
    }

    internal async Task<TeamWorkspace> ClaimTasksAsync(TeamAccount account, TeamTaskClaim request,
        CancellationToken cancellationToken)
    {
        RequireTaskClaimant(account);
        string projectId = RequiredText(request.ProjectId, "项目");
        if (request.TaskIds is not { Length: > 0 } taskIds || taskIds.Any(String.IsNullOrWhiteSpace))
            throw TeamFault.Invalid("请选择有效的待接取任务。");
        var selected = taskIds.ToHashSet(StringComparer.Ordinal);
        if (selected.Count != taskIds.Length) throw TeamFault.Invalid("任务选择不能重复。");

        var data = await CloudClient.ClaimTeamTasksAsync(connection, account, projectId, selected,
            updated =>
            {
                string detail = ActorDetail(null, ActivePerson(updated, account).Name);
                // 接取后只为本批选中任务补充时间线，沿用保存时的待执行状态。
                foreach (var task in updated.Tasks)
                    if (selected.Contains(task.Id)) Model.Record(updated, task, "接取任务", task.Status, detail);
            }, cancellationToken);
        return Snapshot(data);
    }

    internal async Task<TeamWorkspace> SetStatusAsync(TeamAccount account, string id, TeamTaskStatus request,
        CancellationToken cancellationToken)
    {
        string taskId = RequiredText(id, "任务");
        string status = ValidStatus(request.Status);
        var data = await CloudClient.WriteTeamWorkspaceAsync(connection, account, before =>
        {
            var actor = ActivePerson(before, account);
            var updated = before.Copy();
            var task = updated.Tasks.Find(candidate => candidate.Id == taskId);
            // 未分给当前用户的任务不会进入本次查询，和不存在的任务共用返回。
            if (task is null) throw TeamFault.Missing("任务不存在或已改派。");
            RequireRevision(before, request.Revision);
            if (task.Status != status)
            {
                string previous = task.Status;
                task.Status = status;
                if (status == "执行中" && Model.IsDate(task.Start) && Model.IsDate(task.End)) task.InGantt = true;
                Model.Record(updated, task, "状态变更", previous, ActorDetail(null, actor.Name));
            }
            return updated;
        }, false, cancellationToken);
        return Snapshot(data);
    }

    internal async Task<TeamWorkspace> ChangeTaskAsync(TeamAccount account, string id, TeamTaskChange request,
        CancellationToken cancellationToken)
    {
        string taskId = RequiredText(id, "任务");
        var data = await CloudClient.WriteTeamWorkspaceAsync(connection, account, before =>
        {
            // 成员快照由数据库按当前负责人限定。越权、改派和不存在共用同一提示。
            int index = before.Tasks.FindIndex(task => task.Id == taskId);
            if (index < 0) throw TeamFault.Missing("任务不存在或已改派。");
            RequireRevision(before, request.Revision);

            var updated = before.Copy();
            ApplyTaskChange(updated, updated.Tasks[index], account, request);
            return updated;
        }, false, cancellationToken, taskOnly: true);
        return Snapshot(data);
    }

    private static void ApplyTaskChange(AppData data, TaskItem task, TeamAccount account, TeamTaskChange request)
    {
        string actor = account.IsRoot ? account.Username : ActivePerson(data, account).Name;
        switch (request.Kind)
        {
            case "rename" when request.Position is null:
                string name = RequiredText(request.Text?.Trim(), "任务名称", MaximumTaskNameLength);
                string detail = Model.ChangeLine("任务名称", task.Name, name);
                if (detail.Length == 0) return;

                task.Name = name;
                Model.Record(data, task, "任务修改", task.Status, ActorDetail(detail, actor));
                break;
            case "appendNote" when request.Position is null:
                string note = RequiredText(request.Text?.Trim(), "备注", Model.ChangeNoteMaxLength);
                Model.Record(data, task, "追加备注", task.Status, ActorDetail(null, actor), note);
                break;
            case "editNote" when request.Position is int position:
                EditTaskNote(task, position, request.Text, account.IsRoot);
                break;
            default:
                throw TeamFault.Invalid("任务变更类型或备注位置无效。");
        }
    }

    private static void EditTaskNote(TaskItem task, int position, string? text, bool isRoot)
    {
        if (text is null || text.Length > Model.ChangeNoteMaxLength)
            throw TeamFault.Invalid("请填写有效的备注。");
        if (position < 0 || position >= Model.TimelineNodeCount(task))
            throw TeamFault.Invalid("该时间线记录已不存在。");

        // 从与客户端相同的显示序列识别需求节点，旧版备注的合并与清理沿用模型规则。
        if (!isRoot && Model.TimelineEntries(task)[position].Kind == "需求追加")
            throw TeamFault.Forbidden("需求追加仅由 root 管理。");
        try
        {
            Model.EditTimelineNote(task, position, text);
        }
        catch (InvalidOperationException error)
        {
            throw TeamFault.Invalid(error.Message);
        }
    }

    private static AppData Decode(TeamWorkspace request)
    {
        try
        {
            return WorkspaceJson.Decode(request.ReadBytes());
        }
        catch (InvalidOperationException error)
        {
            throw TeamFault.Invalid(error.Message);
        }
        catch (SerializationException)
        {
            throw TeamFault.Invalid("工作区数据格式不正确。");
        }
    }

    private static TeamWorkspace Snapshot(AppData data)
    {
        var content = WorkspaceJson.Encode(data);
        // 同内容的整库恢复也会改变版本，客户端须重新读取后再保存。
        Span<byte> generation = stackalloc byte[sizeof(long)];
        BinaryPrimitives.WriteInt64LittleEndian(generation, data.CloudGeneration ?? 0);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(generation);
        hash.AppendData(content);
        return new TeamWorkspace(Convert.ToHexString(hash.GetHashAndReset()), content);
    }

    private static void RequireRevision(AppData data, string? expected)
    {
        if (expected is not { Length: 64 } || !String.Equals(Snapshot(data).Revision, expected, StringComparison.Ordinal))
            throw new TeamFault(StatusCodes.Status409Conflict, "云端数据已经更新，请刷新后重试。");
    }

    private static Person ActivePerson(AppData data, TeamAccount account) =>
        data.People.Find(person => person.Id == account.PersonId && !person.Deleted) ?? throw TeamFault.SignedOut();

    private static void RequireTaskClaimant(TeamAccount account)
    {
        if (account.IsRoot) throw TeamFault.Forbidden("请使用工作区管理方式分配任务。");
    }

    private static string ValidStatus(string? status) =>
        Model.Statuses.Contains(status) ? status! : throw TeamFault.Invalid("请填写有效的任务状态。");

    private static string RequiredText(string? value, string label, int limit = Int32.MaxValue) =>
        String.IsNullOrWhiteSpace(value) || value.Length > limit ? throw TeamFault.Invalid($"请填写有效的{label}。") : value;

    private static void PreserveStorageKeys(AppData before, AppData after, string actor)
    {
        var projects = before.Projects.ToDictionary(project => project.Id);
        var people = before.People.ToDictionary(person => person.Id);
        var tasks = before.Tasks.ToDictionary(task => task.Id);
        foreach (var project in after.Projects)
            if (projects.TryGetValue(project.Id, out var existing)) project.StorageOrder = existing.StorageOrder;
        foreach (var person in after.People)
            if (people.TryGetValue(person.Id, out var existing)) person.StorageOrder = existing.StorageOrder;
        foreach (var task in after.Tasks)
        {
            if (!tasks.TryGetValue(task.Id, out var existing))
            {
                foreach (var entry in task.History) entry.Detail = ActorDetail(entry.Detail, actor);
                continue;
            }
            task.StorageOrder = existing.StorageOrder;
            // 备份格式不携带持久化标识。按沿用的时间和事件类型复用原有节点。
            var history = existing.History.GroupBy(entry => (entry.At, entry.Kind));
            var keys = history.ToDictionary(group => group.Key, group => new Queue<Change>(group));
            foreach (var entry in task.History)
            {
                if (keys.TryGetValue((entry.At, entry.Kind), out var matches) && matches.TryDequeue(out var original))
                {
                    entry.StorageId = original.StorageId;
                    entry.StorageOrder = original.StorageOrder;
                }
                else entry.Detail = ActorDetail(entry.Detail, actor);
            }
        }
    }

    private static string ActorDetail(string? detail, string username) =>
        String.IsNullOrWhiteSpace(detail) ? "操作人：" + username : detail + "\n操作人：" + username;
}
