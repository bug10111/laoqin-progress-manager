# 服务端打包

本文件规定本项目 Linux 团队服务的打包入口与核验口径，确保可按实际 SDK 路径重复构建，并区分新构建与现有归档核验。

- 必须在仓库根目录使用 PowerShell 7.4 或更新版本及 .NET 10 SDK 执行 `build-linux.ps1`。`dotnet` 不在 `PATH` 或 `dotnet --version` 找不到 SDK 时，必须寻找实际可用的 SDK `dotnet.exe`，不得据此断定无法打包，也不得猜写便携包的固定路径。
- 打包前必须验证所选 `dotnet.exe` 是 .NET 10 SDK，再用 `-DotnetPath` 将该实际路径传给脚本：

  ```powershell
  $dotnet = (Read-Host '请输入 dotnet.exe 的绝对路径').Trim('"')
  if (-not (Test-Path -LiteralPath $dotnet -PathType Leaf)) { throw 'dotnet.exe 不存在' }
  $sdkVersion = & $dotnet --version
  if ($LASTEXITCODE -ne 0 -or $sdkVersion -notmatch '^10\.') { throw '需要 .NET 10 SDK' }
  $out = Join-Path (Get-Location) 'release/server-package'
  ```

- Rocky Linux 9 x86_64 必须选择标准包；下列命令生成 `LaoQinTeamServer-linux-x64-scripts.tar.gz`：

  ```powershell
  pwsh -File .\build-linux.ps1 -Target Standard -DotnetPath $dotnet -OutputPath $out
  if ($LASTEXITCODE -ne 0) { throw '标准服务端打包失败' }
  ```

- CentOS 7 x86_64 必须选择 CentOS 7 包；打包机还需 7-Zip。`7z` 不在 `PATH` 时，必须把已核实的 `7z.exe` 路径传给 `-SevenZipPath`。下列命令生成 `LaoQinTeamServer-centos7-x64.tar.gz`：

  ```powershell
  $sevenZip = (Get-Command 7z -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1).Source
  if (-not $sevenZip) { $sevenZip = (Read-Host '请输入 7z.exe 的绝对路径').Trim('"') }
  if (-not (Test-Path -LiteralPath $sevenZip -PathType Leaf)) { throw '7z.exe 不存在' }
  pwsh -File .\build-linux.ps1 -Target CentOS7 -DotnetPath $dotnet -SevenZipPath $sevenZip -OutputPath $out
  if ($LASTEXITCODE -ne 0) { throw 'CentOS 7 服务端打包失败' }
  ```

- 不传 `-Target` 时脚本默认 `All`，同时生成上述两包并要求 7-Zip。CentOS 7 打包默认按 `server/linux/centos7/sources.tsv` 下载固定 RPM；本机已有同版本 RPM 时可加 `-RpmDirectory` 指向其目录。要保留 `release/` 中的现有同名包，必须用 `-OutputPath` 指定不同的输出目录。
- 新构建必须以脚本退出码为 0、输出归档存在、归档成员与权限及内容通过脚本内校验、归档 SHA-256 可重算为证据。脚本在替换同名包前核验归档并输出 SHA-256。打包后必须针对本次输出的归档执行 `tar -tzf $archive`，确认存在 `LaoQin.ProgressManager.Server`、`appsettings.json`、`start.sh`、`stop.sh`；CentOS 7 包还必须含 `runtime/`。必须用 `Get-FileHash -Algorithm SHA256 -LiteralPath $archive` 重算并记录哈希，其中 `$archive` 是本次输出归档的实际完整路径。
- 仅对已有归档运行 `tar -tzf` 和 `Get-FileHash` 时，必须标记为“现有归档核验”；不得声称本机重新构建或目标机启动通过。
