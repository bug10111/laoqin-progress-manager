// SPDX-License-Identifier: Apache-2.0
#nullable enable

using System;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LaoQin.ProgressManager;

internal sealed record TeamLoginRequest(string Username, string Password);
internal sealed record TeamIdentity(string Username, string PersonId, bool IsRoot, bool MustChangePassword);
internal sealed record TeamLoginResponse(string Token, TeamIdentity Identity);
internal sealed record TeamPasswordRequest(string CurrentPassword, string NewPassword);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record TeamWorkspaceRevision(string Revision);
[method: JsonConstructor]
internal sealed record TeamWorkspace(string Revision, JsonElement Data)
{
    internal TeamWorkspace(string revision, byte[] data) : this(revision, Parse(data)) { }

    internal byte[] ReadBytes()
    {
        if (Data.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException("工作区数据必须是 JSON 对象。");
        return Encoding.UTF8.GetBytes(Data.GetRawText());
    }

    private static JsonElement Parse(byte[] data)
    {
        using var document = JsonDocument.Parse(data);
        return document.RootElement.Clone();
    }
}
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record MemberTaskRequest(string ProjectId, string Name, string Priority, string Start, string End, string? Note, string? Status = null);
internal sealed record CreatedMemberTask(string Id, TeamWorkspace Workspace);
internal sealed record TeamClaimableTask(string Id, string Name);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record TeamTaskClaim(string ProjectId, string[] TaskIds);
internal sealed record TeamTaskStatus(string Revision, string Status);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record TeamTaskChange(string Revision, string Kind, string Text, int? Position = null);
internal sealed record TeamAccountInfo(string Username);
internal sealed record TeamApiError(string Message);
