// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 老秦进度管理软件贡献者
#nullable enable

using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace LaoQin.ProgressManager;

internal sealed record TeamLoginProfile(string ServiceAddress, string Username, string? Password);

internal sealed class TeamLoginPreferences
{
    private const string FileName = "team-login.bin";
    private const int MaximumFileSize = 64 * 1024;
    private static readonly byte[] ProtectionContext = Encoding.UTF8.GetBytes("LaoQin.TeamLogin");

    private readonly string path;
    private readonly string mutexName;

    internal TeamLoginPreferences(string directory)
    {
        path = Path.GetFullPath(Path.Combine(directory, FileName));
        var pathBytes = Encoding.UTF8.GetBytes(path.ToUpperInvariant());
        var pathHash = SHA256.HashData(pathBytes);
        mutexName = @"Global\LaoQin.TeamLogin." + Convert.ToHexString(pathHash);
    }

    internal TeamLoginProfile? Load(string serviceAddress)
    {
        try
        {
            var profile = ReadProfile();
            return profile?.ServiceAddress == serviceAddress ? profile : null;
        }
        catch (Exception error) when (IsStorageError(error))
        {
            Trace.TraceWarning("无法读取本机登录信息。{0}", error.GetType().Name);
            return null;
        }
    }

    internal void Save(string serviceAddress, string username, string? password) =>
        WriteWithLock(() => WriteProfile(new TeamLoginProfile(serviceAddress, username, password)));

    internal void ForgetPassword(string serviceAddress, string username) =>
        ReplaceSavedPassword(serviceAddress, username, null);

    internal void UpdatePassword(string serviceAddress, string username, string password) =>
        ReplaceSavedPassword(serviceAddress, username, password);

    private void ReplaceSavedPassword(string serviceAddress, string username, string? password)
    {
        WriteWithLock(() =>
        {
            // 锁内复读，避免另一个窗口取消记住后再被改密操作写回。
            var profile = ReadProfile();
            if (profile is null || profile.ServiceAddress != serviceAddress
                || !string.Equals(profile.Username, username, StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrEmpty(profile.Password))
                return;

            WriteProfile(profile with { Password = password });
        });
    }

    private TeamLoginProfile? ReadProfile()
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (file.Length is <= 0 or > MaximumFileSize)
                throw new IOException("本机登录记录大小无效。");

            var encrypted = new byte[(int)file.Length];
            file.ReadExactly(encrypted);
            var plaintext = ProtectedData.Unprotect(encrypted, ProtectionContext, DataProtectionScope.CurrentUser);
            try
            {
                var profile = JsonSerializer.Deserialize<TeamLoginProfile>(plaintext);
                if (profile is null || string.IsNullOrWhiteSpace(profile.ServiceAddress)
                    || string.IsNullOrWhiteSpace(profile.Username))
                    throw new JsonException("本机登录记录缺少账号或地址。");

                return profile;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plaintext);
            }
        }
        catch (IOException error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            // 首次使用尚无保存记录。
            return null;
        }
    }

    private void WriteProfile(TeamLoginProfile profile)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var plaintext = JsonSerializer.SerializeToUtf8Bytes(profile);
        try
        {
            var encrypted = ProtectedData.Protect(plaintext, ProtectionContext, DataProtectionScope.CurrentUser);
            Store.SafeOutput(path, encrypted);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private void WriteWithLock(Action write)
    {
        try
        {
            using var mutex = new Mutex(false, mutexName);
            try
            {
                if (!mutex.WaitOne(TimeSpan.FromSeconds(2)))
                    throw new IOException("另一窗口正在保存本机登录信息。");
            }
            catch (AbandonedMutexException)
            {
                // 此时已接管锁，原子写入保证磁盘上仍是完整记录。
                Trace.TraceWarning("上一次本机登录信息写入中断。");
            }

            try
            {
                write();
            }
            finally
            {
                mutex.ReleaseMutex();
            }
        }
        catch (Exception error) when (IsStorageError(error))
        {
            Trace.TraceWarning("无法更新本机登录信息。{0}", error.GetType().Name);
            throw new InvalidOperationException("无法保存本机登录信息，请检查本机配置目录。", error);
        }
    }

    private static bool IsStorageError(Exception error) =>
        error is IOException or UnauthorizedAccessException or CryptographicException or JsonException
            or WaitHandleCannotBeOpenedException;
}
