using System.Net;
using System.Net.Http;
using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Implementations;
using Microsoft.Extensions.Configuration;

namespace ApixPress.App.Tests.Services;

public sealed class ApplicationUpdateServiceTests
{
    [Fact]
    public async Task CheckForUpdatesAsync_ShouldDetectNewerManifestVersion()
    {
        var configuration = CreateConfiguration();
        using var httpClient = new HttpClient(new FakeHttpMessageHandler("""
            [
              {
                "PacketName": "ApixPress-win-x64-portable",
                "Hash": "abc123",
                "Version": "1.1.0.0",
                "Url": "https://github.com/azrng/ApixPress/releases/latest/download/ApixPress-win-x64-portable.zip",
                "PubTime": "2026-04-16T03:00:00Z"
              }
            ]
            """));
        var service = new ApplicationUpdateService(configuration, httpClient);

        var result = await service.CheckForUpdatesAsync("1.0.0.0", CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        Assert.True(result.Data!.HasUpdate);
        Assert.Equal("1.1.0.0", result.Data.LatestVersion);
        Assert.Equal("1.0.0.0", result.Data.CurrentVersion);
        Assert.Equal("abc123", result.Data.PackageHash);
        Assert.Equal("ApixPress-win-x64-portable", result.Data.PackageName);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_ShouldPreferSelfContainedEntryInDualPackageManifest()
    {
        // 双包清单：同一版本两条记录（Version、PubTime 相同），必须显式选中自包含包
        var configuration = CreateConfiguration();
        using var httpClient = new HttpClient(new FakeHttpMessageHandler("""
            [
              {
                "PacketName": "ApixPress-framework-win-x64",
                "Hash": "framework-hash",
                "Version": "1.1.16",
                "Url": "https://example.com/ApixPress-framework-win-x64.zip",
                "PubTime": "2026-09-15T08:00:00Z"
              },
              {
                "PacketName": "ApixPress-selfcontained-win-x64",
                "Hash": "selfcontained-hash",
                "Version": "1.1.16",
                "Url": "https://example.com/ApixPress-selfcontained-win-x64.zip",
                "PubTime": "2026-09-15T08:00:00Z"
              }
            ]
            """));
        var service = new ApplicationUpdateService(configuration, httpClient);

        var result = await service.CheckForUpdatesAsync("1.1.15", CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        Assert.True(result.Data!.HasUpdate);
        Assert.Equal("selfcontained-hash", result.Data.PackageHash);
        Assert.Equal("ApixPress-selfcontained-win-x64", result.Data.PackageName);
        Assert.Equal("https://example.com/ApixPress-selfcontained-win-x64.zip", result.Data.DownloadUrl);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_ShouldReadSingleObjectManifest()
    {
        var configuration = CreateConfiguration();
        using var httpClient = new HttpClient(new FakeHttpMessageHandler("""
            {
              "PacketName": "ApixPress-win-x64-portable",
              "Hash": "abc123",
              "Version": "1.1.0.0",
              "Url": "https://github.com/azrng/ApixPress/releases/latest/download/ApixPress-win-x64-portable.zip",
              "PubTime": "2026-04-17T10:39:19Z"
            }
            """));
        var service = new ApplicationUpdateService(configuration, httpClient);

        var result = await service.CheckForUpdatesAsync("1.0.0.0", CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        Assert.True(result.Data!.HasUpdate);
        Assert.Equal("1.1.0.0", result.Data.LatestVersion);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_ShouldTreatMissingVersionComponentsAsEqual()
    {
        var configuration = CreateConfiguration();
        using var httpClient = new HttpClient(new FakeHttpMessageHandler("""
            [
              {
                "PacketName": "ApixPress-win-x64-portable",
                "Hash": "abc123",
                "Version": "1.0.0",
                "Url": "https://github.com/azrng/ApixPress/releases/latest/download/ApixPress-win-x64-portable.zip",
                "PubTime": "2026-04-17T10:39:19Z"
              }
            ]
            """));
        var service = new ApplicationUpdateService(configuration, httpClient);

        var result = await service.CheckForUpdatesAsync("1.0", CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        Assert.False(result.Data!.HasUpdate);
        Assert.Equal("1.0", result.Data.CurrentVersion);
        Assert.Equal("1.0.0", result.Data.LatestVersion);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_ShouldSupportDateBasedVersionFormat()
    {
        var configuration = CreateConfiguration();
        using var httpClient = new HttpClient(new FakeHttpMessageHandler("""
            [
              {
                "PacketName": "ApixPress-win-x64-portable",
                "Hash": "abc123",
                "Version": "2026.4.21",
                "Url": "https://github.com/azrng/ApixPress/releases/latest/download/ApixPress-win-x64-portable.zip",
                "PubTime": "2026-04-21T03:00:00Z"
              }
            ]
            """));
        var service = new ApplicationUpdateService(configuration, httpClient);

        var result = await service.CheckForUpdatesAsync("2026.4.20", CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        Assert.True(result.Data!.HasUpdate);
        Assert.Equal("2026.4.20", result.Data.CurrentVersion);
        Assert.Equal("2026.4.21", result.Data.LatestVersion);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_ShouldNotifyLegacyTimestampVersionAboutCalendarUpdate()
    {
        // 版本策略回归：旧时间戳版本（2026.9.15.10，四段）必须能感知日历版本 2026.9.16+ 的更新
        var configuration = CreateConfiguration();
        using var httpClient = new HttpClient(new FakeHttpMessageHandler("""
            [
              {
                "PacketName": "ApixPress-selfcontained-win-x64",
                "Hash": "abc123",
                "Version": "2026.9.16",
                "Url": "https://github.com/azrng/ApixPress/releases/latest/download/ApixPress-selfcontained-win-x64.zip",
                "PubTime": "2026-09-15T08:00:00Z"
              }
            ]
            """));
        var service = new ApplicationUpdateService(configuration, httpClient);

        var result = await service.CheckForUpdatesAsync("2026.9.15.10", CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        Assert.True(result.Data!.HasUpdate);
        Assert.Equal("2026.9.16", result.Data.LatestVersion);
    }

    [Fact]
    public async Task PrepareUpdatePackageAsync_ShouldFailWhenCurrentExecutableMissing()
    {
        var configuration = CreateConfiguration();
        using var httpClient = new HttpClient(new FakeHttpMessageHandler("[]"));
        var tempRoot = Path.Combine(Path.GetTempPath(), $"ApixPress-update-tests-{Guid.NewGuid():N}");
        var missingExecutablePath = Path.Combine(tempRoot, "MissingApixPress.exe");
        var service = new ApplicationUpdateService(
            configuration,
            httpClient,
            startInfo => Process.GetCurrentProcess(),
            () => missingExecutablePath,
            () => 9527,
            () => tempRoot,
            () => tempRoot);

        var result = await service.PrepareUpdatePackageAsync(new AppUpdateCheckResultDto
        {
            CurrentVersion = "1.0.0.0",
            LatestVersion = "1.1.0.0",
            HasUpdate = true,
            DownloadUrl = "https://example.com/update.zip",
            PackageHash = "abc123"
        }, progress: null, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("MissingApixPress.exe", result.Message);
    }

    [Theory]
    [InlineData("ApixPress-selfcontained-win-x64", "ApixPress-selfcontained-win-x64.zip")]
    [InlineData("ApixPress-aot-win-x64.zip", "ApixPress-aot-win-x64.zip")]
    [InlineData("ApixPress.ZIP", "ApixPress.ZIP")]
    public async Task PrepareUpdatePackageAsync_ShouldDownloadVerifyAndExtractStagedPackage(string name, string fileName)
    {
        var configuration = CreateConfiguration();
        var tempRoot = Path.Combine(Path.GetTempPath(), $"ApixPress-update-tests-{Guid.NewGuid():N}");
        var baseDirectory = Path.Combine(tempRoot, "app");
        var executablePath = Path.Combine(baseDirectory, "ApixPress.exe");
        Directory.CreateDirectory(baseDirectory);
        await File.WriteAllTextAsync(executablePath, "stub", Encoding.UTF8);

        // 用真实 zip + 真实 SHA256 走完整链路：下载（字节流）→ 哈希校验 → 解压
        var zipBytes = CreateZipBytes("ApixPress.exe", "new stub content");
        var service = new ApplicationUpdateService(
            configuration,
            new HttpClient(new FakeHttpMessageHandler("[]")),
            startInfo => Process.GetCurrentProcess(),
            () => executablePath,
            () => 9527,
            () => baseDirectory,
            () => tempRoot,
            downloadHttpClientFactory: () => new HttpClient(new FakeHttpMessageHandler(zipBytes, "application/zip")));
        var progress = new SynchronousProgressCollector();

        var result = await service.PrepareUpdatePackageAsync(new AppUpdateCheckResultDto
        {
            PackageName = name,
            PackageHash = Convert.ToHexString(SHA256.HashData(zipBytes)).ToLowerInvariant(),
            CurrentVersion = "1.0.0.0",
            LatestVersion = "1.1.0.0",
            HasUpdate = true,
            DownloadUrl = "https://example.com/update.zip"
        }, progress, CancellationToken.None);

        try
        {
            Assert.True(result.IsSuccess);
            Assert.NotNull(result.Data);
            Assert.True(Directory.Exists(result.Data!.ExtractDirectory));

            var extractedExecutable = Path.Combine(result.Data.ExtractDirectory, "ApixPress.exe");
            Assert.True(File.Exists(extractedExecutable));
            Assert.Equal("new stub content", await File.ReadAllTextAsync(extractedExecutable, Encoding.UTF8));
            Assert.True(File.Exists(result.Data.PackageFilePath));
            Assert.Equal(fileName, Path.GetFileName(result.Data.PackageFilePath));
            Assert.Equal(executablePath, result.Data.RestartExecutablePath);
            Assert.Equal(baseDirectory, result.Data.TargetDirectory);
            Assert.StartsWith(tempRoot, result.Data.WorkspaceDirectory);

            // 进度应依次覆盖下载（末次达 100%）、校验、解压三个阶段
            Assert.Contains(progress.Reports, item => item.Stage == AppUpdateProgressStage.Verifying);
            Assert.Contains(progress.Reports, item => item.Stage == AppUpdateProgressStage.Extracting);
            var lastDownload = progress.Reports.Last(item => item.Stage == AppUpdateProgressStage.Downloading);
            Assert.Equal(zipBytes.Length, lastDownload.ReceivedBytes);
            Assert.Equal(zipBytes.Length, lastDownload.TotalBytes);
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public async Task ConcurrentPreparation_ShouldLeaveActiveDownloadAlone()
    {
        using var httpClient = new HttpClient(new FakeHttpMessageHandler("[]"));
        var root = Directory.CreateTempSubdirectory("ApixPress-update-tests-");
        try
        {
            var exe = Path.Combine(root.FullName, "ApixPress.exe");
            await File.WriteAllTextAsync(exe, "stub");
            var zip = CreateZipBytes("ApixPress.exe", "new");
            var downloads = 0;
            ApplicationUpdateService CreateService() => new(
                CreateConfiguration(), httpClient, _ => Process.GetCurrentProcess(), () => exe,
                () => 9527, () => root.FullName, () => root.FullName, () =>
                {
                    downloads++;
                    return new HttpClient(new FakeHttpMessageHandler(zip, "application/zip"));
                });
            var info = new AppUpdateCheckResultDto
            {
                LatestVersion = "2026.12.44", PackageName = "ApixPress-aot-win-x64.zip",
                DownloadUrl = "https://example.com/update.zip", PackageHash = Convert.ToHexString(SHA256.HashData(zip))
            };

            // 在下载流仍独占文件时触发第二次准备，稳定复现两个入口争用同一文件的时序。
            Task<string>? other = null;
            async Task<string> TryAgainAsync()
            {
                var result = await CreateService().PrepareUpdatePackageAsync(info, null, CancellationToken.None);
                return result.Message;
            }
            var progress = new SynchronousProgressCollector
            {
                OnDownload = () => other ??= TryAgainAsync()
            };
            var first = await CreateService().PrepareUpdatePackageAsync(info, progress, CancellationToken.None);
            Assert.NotNull(other);
            Assert.Contains("正在准备", await other);
            Assert.Equal(1, downloads);
            Assert.True(first.IsSuccess);
            Assert.True(File.Exists(first.Data!.PackageFilePath));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task PrepareUpdatePackageAsync_ShouldFailAndCleanupWhenPackageHashMismatched()
    {
        var configuration = CreateConfiguration();
        var tempRoot = Path.Combine(Path.GetTempPath(), $"ApixPress-update-tests-{Guid.NewGuid():N}");
        var baseDirectory = Path.Combine(tempRoot, "app");
        var executablePath = Path.Combine(baseDirectory, "ApixPress.exe");
        Directory.CreateDirectory(baseDirectory);
        await File.WriteAllTextAsync(executablePath, "stub", Encoding.UTF8);

        var zipBytes = CreateZipBytes("ApixPress.exe", "new stub content");
        var service = new ApplicationUpdateService(
            configuration,
            new HttpClient(new FakeHttpMessageHandler("[]")),
            startInfo => Process.GetCurrentProcess(),
            () => executablePath,
            () => 9527,
            () => baseDirectory,
            () => tempRoot,
            downloadHttpClientFactory: () => new HttpClient(new FakeHttpMessageHandler(zipBytes, "application/zip")));

        var result = await service.PrepareUpdatePackageAsync(new AppUpdateCheckResultDto
        {
            PackageName = "ApixPress-selfcontained-win-x64",
            PackageHash = "deadbeef",
            DownloadUrl = "https://example.com/update.zip"
        }, progress: null, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("哈希", result.Message);
        // 失败只清理本副本的版本工作区，暂存根目录可以保留。
        Assert.Empty(Directory.GetDirectories(GetScopedTestRoot(tempRoot, executablePath)));
        Directory.Delete(tempRoot, recursive: true);
    }

    [Fact]
    public async Task PrepareUpdatePackageAsync_ShouldReportCancelledWhenTokenAlreadyCancelled()
    {
        var configuration = CreateConfiguration();
        using var httpClient = new HttpClient(new FakeHttpMessageHandler("[]"));
        var tempRoot = Path.Combine(Path.GetTempPath(), $"ApixPress-update-tests-{Guid.NewGuid():N}");
        var baseDirectory = Path.Combine(tempRoot, "app");
        var executablePath = Path.Combine(baseDirectory, "ApixPress.exe");
        Directory.CreateDirectory(baseDirectory);
        await File.WriteAllTextAsync(executablePath, "stub", Encoding.UTF8);
        var service = new ApplicationUpdateService(
            configuration,
            httpClient,
            startInfo => Process.GetCurrentProcess(),
            () => executablePath,
            () => 9527,
            () => baseDirectory,
            () => tempRoot);
        using var cancellationTokenSource = new CancellationTokenSource();
        await cancellationTokenSource.CancelAsync();

        var result = await service.PrepareUpdatePackageAsync(new AppUpdateCheckResultDto
        {
            PackageHash = "abc123",
            DownloadUrl = "https://example.com/update.zip"
        }, progress: null, cancellationTokenSource.Token);

        Assert.False(result.IsSuccess);
        Assert.Equal("更新已取消。", result.Message);
        Directory.Delete(tempRoot, recursive: true);
    }

    [Fact]
    public async Task ApplyStagedUpdateAsync_ShouldGenerateScriptThatWaitsCurrentProcessOnly()
    {
        var configuration = CreateConfiguration();
        using var httpClient = new HttpClient(new FakeHttpMessageHandler("[]"));
        var tempRoot = Path.Combine(Path.GetTempPath(), $"ApixPress-update-script-tests-{Guid.NewGuid():N}");
        var extractDirectory = Path.Combine(tempRoot, "extract '目录'");
        var targetDirectory = Path.Combine(tempRoot, "target '目录'");
        Directory.CreateDirectory(extractDirectory);
        Directory.CreateDirectory(targetDirectory);
        var packageFilePath = Path.Combine(tempRoot, "update '包'.zip");
        await File.WriteAllTextAsync(packageFilePath, "zip", Encoding.UTF8);

        ProcessStartInfo? capturedStartInfo = null;
        var service = new ApplicationUpdateService(
            configuration,
            httpClient,
            startInfo =>
            {
                capturedStartInfo = startInfo;
                return Process.GetCurrentProcess();
            },
            () => null,
            () => 9527,
            () => tempRoot,
            () => tempRoot);

        var result = await service.ApplyStagedUpdateAsync(new AppUpdateStagedPackageDto
        {
            WorkspaceDirectory = tempRoot,
            PackageFilePath = packageFilePath,
            ExtractDirectory = extractDirectory,
            TargetDirectory = targetDirectory,
            RestartExecutablePath = Path.Combine(targetDirectory, "ApixPress.exe"),
            PackageName = "ApixPress-selfcontained-win-x64"
        }, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.NotNull(capturedStartInfo);
        Assert.True(capturedStartInfo!.UseShellExecute);
        Assert.Equal(ProcessWindowStyle.Hidden, capturedStartInfo.WindowStyle);
        Assert.EndsWith("apply-update.cmd", capturedStartInfo.FileName);
        Assert.StartsWith(tempRoot, capturedStartInfo.FileName);
        Assert.True(File.Exists(capturedStartInfo.FileName));

        var cmdContent = await File.ReadAllTextAsync(capturedStartInfo.FileName, Encoding.UTF8);
        var powerShellScript = DecodeEncodedCommand(cmdContent);

        // 只等待主进程退出（子进程更新模式已删除），robocopy 覆盖后重启主程序
        Assert.Contains("$waitPid = 9527", powerShellScript);
        Assert.DoesNotContain("$updatePid", powerShellScript);
        Assert.Contains("robocopy $extractDir $targetDir", powerShellScript);
        Assert.Contains("Start-Process $restartExe", powerShellScript);
        Assert.Contains("extract ''目录''", powerShellScript);
        Assert.Contains("update ''包''.zip", powerShellScript);

        Directory.Delete(tempRoot, recursive: true);
    }

    [Fact]
    public async Task ApplyStagedUpdateAsync_ShouldFailWhenExtractDirectoryMissing()
    {
        var configuration = CreateConfiguration();
        using var httpClient = new HttpClient(new FakeHttpMessageHandler("[]"));
        var tempRoot = Path.Combine(Path.GetTempPath(), $"ApixPress-update-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        var service = new ApplicationUpdateService(
            configuration,
            httpClient,
            startInfo => Process.GetCurrentProcess(),
            () => null,
            () => 9527,
            () => tempRoot,
            () => tempRoot);

        var result = await service.ApplyStagedUpdateAsync(new AppUpdateStagedPackageDto
        {
            WorkspaceDirectory = tempRoot,
            PackageFilePath = Path.Combine(tempRoot, "package.zip"),
            ExtractDirectory = Path.Combine(tempRoot, "missing-extract"),
            TargetDirectory = tempRoot,
            RestartExecutablePath = Path.Combine(tempRoot, "ApixPress.exe")
        }, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Contains("解压目录不存在", result.Message);
        Directory.Delete(tempRoot, recursive: true);
    }

    [Fact]
    public void WritePendingUpdateAndTryReadPendingUpdate_ShouldRoundTripDescriptor()
    {
        var configuration = CreateConfiguration();
        using var httpClient = new HttpClient(new FakeHttpMessageHandler("[]"));
        var tempRoot = Path.Combine(Path.GetTempPath(), $"ApixPress-update-tests-{Guid.NewGuid():N}");
        var restartExecutable = Path.Combine(tempRoot, "app", "ApixPress.exe");
        var stagingRoot = GetScopedTestRoot(tempRoot, restartExecutable);
        var workspace = Path.Combine(stagingRoot, "1.2.0.0");
        var extractDirectory = Path.Combine(workspace, "package");
        Directory.CreateDirectory(extractDirectory);
        Directory.CreateDirectory(Path.GetDirectoryName(restartExecutable)!);
        File.WriteAllText(restartExecutable, "stub");
        var service = new ApplicationUpdateService(
            configuration, httpClient,
            startInfo => Process.GetCurrentProcess(),
            () => restartExecutable, () => 9527, () => tempRoot, () => tempRoot);

        service.WritePendingUpdate(new AppUpdateStagedPackageDto
        {
            WorkspaceDirectory = workspace,
            PackageFilePath = Path.Combine(workspace, "package.zip"),
            ExtractDirectory = extractDirectory,
            TargetDirectory = Path.GetDirectoryName(restartExecutable)!,
            RestartExecutablePath = restartExecutable,
            TargetVersion = "1.2.0.0"
        });

        var pending = service.TryReadPendingUpdate("1.1.0.0");
        Assert.NotNull(pending);
        Assert.Equal("1.2.0.0", pending!.TargetVersion);
        Assert.Equal(extractDirectory, pending.ExtractDirectory);
        // 登记文件独立于工作区，安装脚本自删工作区也不会丢登记
        Assert.True(File.Exists(Path.Combine(stagingRoot, "pending-update.json")));

        Directory.Delete(tempRoot, recursive: true);
    }

    [Fact]
    public void OtherPortableCopy_ShouldNotReadApplyOrClearTheStagedUpdate()
    {
        var configuration = CreateConfiguration();
        using var httpClient = new HttpClient(new FakeHttpMessageHandler("[]"));
        var tempRoot = Path.Combine(Path.GetTempPath(), $"ApixPress-update-tests-{Guid.NewGuid():N}");
        WriteStagedDescriptor(tempRoot, targetVersion: "1.2.0.0");

        try
        {
            var owner = CreatePendingTestService(configuration, httpClient, tempRoot);
            var pending = owner.TryReadPendingUpdate("1.1.0.0");
            Assert.NotNull(pending);

            var scriptStarted = false;
            var otherDirectory = Path.Combine(tempRoot, "other-copy");
            var otherCopy = new ApplicationUpdateService(configuration, httpClient,
                _ =>
                {
                    scriptStarted = true;
                    return null;
                },
                () => Path.Combine(otherDirectory, "ApixPress.exe"), () => 9528, () => otherDirectory, () => tempRoot);

            Assert.Null(otherCopy.TryReadPendingUpdate("1.1.0.0"));
            Assert.Null(otherCopy.TryReadPendingUpdate("1.3.0.0"));
            Assert.False(otherCopy.TryApplyPendingUpdate(pending));
            Assert.False(scriptStarted);
            otherCopy.ClearPendingUpdate();
            Assert.NotNull(owner.TryReadPendingUpdate("1.1.0.0"));
            Assert.True(Directory.Exists(pending.ExtractDirectory));
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void TryReadPendingUpdate_ShouldCleanupWhenTargetNotNewerThanCurrent()
    {
        var configuration = CreateConfiguration();
        using var httpClient = new HttpClient(new FakeHttpMessageHandler("[]"));
        var tempRoot = Path.Combine(Path.GetTempPath(), $"ApixPress-update-tests-{Guid.NewGuid():N}");
        WriteStagedDescriptor(tempRoot, targetVersion: "1.2.0.0");
        var service = CreatePendingTestService(configuration, httpClient, tempRoot);

        Assert.Null(service.TryReadPendingUpdate("1.2.0.0"));
        // 失效登记连同工作区一起清掉（新版本首启自愈路径）
        Assert.False(File.Exists(Path.Combine(tempRoot, "ApixPress-Update", "pending-update.json")));
        Assert.Empty(Directory.GetDirectories(Path.Combine(tempRoot, "ApixPress-Update")));
    }

    [Fact]
    public void TryReadPendingUpdate_ShouldCleanupDescriptorWhenExtractDirectoryMissing()
    {
        var configuration = CreateConfiguration();
        using var httpClient = new HttpClient(new FakeHttpMessageHandler("[]"));
        var tempRoot = Path.Combine(Path.GetTempPath(), $"ApixPress-update-tests-{Guid.NewGuid():N}");
        WriteStagedDescriptor(tempRoot, targetVersion: "1.2.0.0");
        // 模拟临时目录被清理工具回收：解压目录与登记都在，但包体已丢失
        Directory.Delete(Path.Combine(tempRoot, "ApixPress-Update", "1.2.0.0", "package"), recursive: true);
        var service = CreatePendingTestService(configuration, httpClient, tempRoot);

        Assert.Null(service.TryReadPendingUpdate("1.1.0.0"));
        Assert.False(File.Exists(Path.Combine(tempRoot, "ApixPress-Update", "pending-update.json")));
        Directory.Delete(tempRoot, recursive: true);
    }

    [Fact]
    public void WritePendingUpdate_ShouldRemoveStaleStagedVersions()
    {
        var configuration = CreateConfiguration();
        using var httpClient = new HttpClient(new FakeHttpMessageHandler("[]"));
        var tempRoot = Path.Combine(Path.GetTempPath(), $"ApixPress-update-tests-{Guid.NewGuid():N}");
        var executablePath = Path.Combine(tempRoot, "ApixPress.exe");
        var stagingRoot = GetScopedTestRoot(tempRoot, executablePath);
        var oldWorkspace = Path.Combine(stagingRoot, "1.1.0.0");
        var newWorkspace = Path.Combine(stagingRoot, "1.2.0.0");
        Directory.CreateDirectory(oldWorkspace);
        Directory.CreateDirectory(Path.Combine(newWorkspace, "package"));
        File.WriteAllText(executablePath, "stub");
        var service = CreatePendingTestService(configuration, httpClient, tempRoot);

        service.WritePendingUpdate(new AppUpdateStagedPackageDto
        {
            WorkspaceDirectory = newWorkspace,
            PackageFilePath = Path.Combine(newWorkspace, "package.zip"),
            ExtractDirectory = Path.Combine(newWorkspace, "package"),
            TargetDirectory = tempRoot,
            RestartExecutablePath = executablePath,
            TargetVersion = "1.2.0.0"
        });

        Assert.False(Directory.Exists(oldWorkspace));
        Assert.NotNull(service.TryReadPendingUpdate("1.0.0.0"));
        Directory.Delete(tempRoot, recursive: true);
    }

    [Fact]
    public async Task PrepareUpdatePackageAsync_ShouldReuseDeterministicWorkspacePerVersion()
    {
        var configuration = CreateConfiguration();
        var tempRoot = Path.Combine(Path.GetTempPath(), $"ApixPress-update-tests-{Guid.NewGuid():N}");
        var baseDirectory = Path.Combine(tempRoot, "app");
        var executablePath = Path.Combine(baseDirectory, "ApixPress.exe");
        Directory.CreateDirectory(baseDirectory);
        await File.WriteAllTextAsync(executablePath, "stub", Encoding.UTF8);
        var zipBytes = CreateZipBytes("ApixPress.exe", "new stub content");
        var service = new ApplicationUpdateService(
            configuration,
            new HttpClient(new FakeHttpMessageHandler("[]")),
            startInfo => Process.GetCurrentProcess(),
            () => executablePath,
            () => 9527,
            () => baseDirectory,
            () => tempRoot,
            downloadHttpClientFactory: () => new HttpClient(new FakeHttpMessageHandler(zipBytes, "application/zip")));
        var updateInfo = new AppUpdateCheckResultDto
        {
            PackageName = "ApixPress-selfcontained-win-x64",
            PackageHash = Convert.ToHexString(SHA256.HashData(zipBytes)).ToLowerInvariant(),
            LatestVersion = "1.9.0.0",
            HasUpdate = true,
            DownloadUrl = "https://example.com/update.zip"
        };

        var first = await service.PrepareUpdatePackageAsync(updateInfo, progress: null, CancellationToken.None);
        var second = await service.PrepareUpdatePackageAsync(updateInfo, progress: null, CancellationToken.None);

        Assert.True(first.IsSuccess && second.IsSuccess);
        // 工作区按版本号命名：同一版本重复下载落在同一目录
        Assert.Equal(first.Data!.WorkspaceDirectory, second.Data!.WorkspaceDirectory);
        Assert.Equal(Path.Combine(GetScopedTestRoot(tempRoot, executablePath), "1.9.0.0"), first.Data.WorkspaceDirectory);
        Directory.Delete(tempRoot, recursive: true);
    }

    [Fact]
    public async Task PortableCopiesCanStageTheSameVersionAndClearIndependently()
    {
        using var httpClient = new HttpClient(new FakeHttpMessageHandler("[]"));
        var tempRoot = Path.Combine(Path.GetTempPath(), $"ApixPress-update-tests-{Guid.NewGuid():N}");

        try
        {
            (ApplicationUpdateService Service, AppUpdateCheckResultDto Update) CreateCopy(string name)
            {
                var directory = Path.Combine(tempRoot, name);
                var executablePath = Path.Combine(directory, "ApixPress.exe");
                Directory.CreateDirectory(directory);
                File.WriteAllText(executablePath, "stub");

                var zip = CreateZipBytes("ApixPress.exe", name);
                var service = new ApplicationUpdateService(
                    CreateConfiguration(), httpClient,
                    _ => null, () => executablePath, () => 9527, () => directory, () => tempRoot,
                    downloadHttpClientFactory: () => new HttpClient(new FakeHttpMessageHandler(zip, "application/zip")));
                return (service, new AppUpdateCheckResultDto
                {
                    PackageName = "ApixPress-aot-win-x64",
                    PackageHash = Convert.ToHexString(SHA256.HashData(zip)),
                    LatestVersion = "1.2.0.0",
                    HasUpdate = true,
                    DownloadUrl = "https://example.com/update.zip"
                });
            }

            var first = CreateCopy("first");
            var second = CreateCopy("second");
            var staged = await Task.WhenAll(
                first.Service.PrepareUpdatePackageAsync(first.Update, progress: null, CancellationToken.None),
                second.Service.PrepareUpdatePackageAsync(second.Update, progress: null, CancellationToken.None));

            Assert.All(staged, result => Assert.True(result.IsSuccess, result.Message));
            var firstPackage = staged[0].Data!;
            var secondPackage = staged[1].Data!;
            Assert.NotEqual(firstPackage.WorkspaceDirectory, secondPackage.WorkspaceDirectory);
            Assert.Equal("first", await File.ReadAllTextAsync(Path.Combine(firstPackage.ExtractDirectory, "ApixPress.exe")));
            Assert.Equal("second", await File.ReadAllTextAsync(Path.Combine(secondPackage.ExtractDirectory, "ApixPress.exe")));

            first.Service.WritePendingUpdate(firstPackage);
            second.Service.WritePendingUpdate(secondPackage);
            Assert.Equal(firstPackage.WorkspaceDirectory, first.Service.TryReadPendingUpdate("1.1.0.0")?.WorkspaceDirectory);
            Assert.Equal(secondPackage.WorkspaceDirectory, second.Service.TryReadPendingUpdate("1.1.0.0")?.WorkspaceDirectory);

            first.Service.ClearPendingUpdate();
            Assert.False(Directory.Exists(firstPackage.WorkspaceDirectory));
            Assert.NotNull(second.Service.TryReadPendingUpdate("1.1.0.0"));
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void TryApplyPendingUpdate_ShouldLaunchScriptWithStagedPaths()
    {
        var configuration = CreateConfiguration();
        using var httpClient = new HttpClient(new FakeHttpMessageHandler("[]"));
        var tempRoot = Path.Combine(Path.GetTempPath(), $"ApixPress-update-tests-{Guid.NewGuid():N}");
        WriteStagedDescriptor(tempRoot, targetVersion: "1.2.0.0");
        ProcessStartInfo? capturedStartInfo = null;
        var service = new ApplicationUpdateService(
            configuration, httpClient,
            startInfo =>
            {
                capturedStartInfo = startInfo;
                return Process.GetCurrentProcess();
            },
            () => Path.Combine(tempRoot, "ApixPress.exe"), () => 9527, () => tempRoot, () => tempRoot);

        var pending = service.TryReadPendingUpdate("1.1.0.0");
        Assert.NotNull(pending);
        Assert.True(service.TryApplyPendingUpdate(pending!));

        Assert.NotNull(capturedStartInfo);
        Assert.EndsWith("apply-update.cmd", capturedStartInfo!.FileName);
        var powerShellScript = DecodeEncodedCommand(File.ReadAllText(capturedStartInfo.FileName, Encoding.UTF8));
        Assert.Contains("$waitPid = 9527", powerShellScript);
        Assert.Contains("Start-Process $restartExe", powerShellScript);
        // 登记保留：安装脚本只清理包体与工作区内容，新版本启动后经版本校验自愈
        Assert.True(File.Exists(Path.Combine(tempRoot, "ApixPress-Update", "pending-update.json")));
        Directory.Delete(tempRoot, recursive: true);
    }

    [Fact]
    public void TryApplyPendingUpdate_ShouldReturnFalseAndKeepDescriptorWhenLaunchFails()
    {
        var configuration = CreateConfiguration();
        using var httpClient = new HttpClient(new FakeHttpMessageHandler("[]"));
        var tempRoot = Path.Combine(Path.GetTempPath(), $"ApixPress-update-tests-{Guid.NewGuid():N}");
        WriteStagedDescriptor(tempRoot, targetVersion: "1.2.0.0");
        var service = new ApplicationUpdateService(
            configuration, httpClient,
            _ => throw new InvalidOperationException("无法启动进程"),
            () => Path.Combine(tempRoot, "ApixPress.exe"), () => 9527, () => tempRoot, () => tempRoot);

        var pending = service.TryReadPendingUpdate("1.1.0.0");
        Assert.NotNull(pending);
        Assert.False(service.TryApplyPendingUpdate(pending!));
        // 失败保留登记，下次启动继续重试
        Assert.NotNull(service.TryReadPendingUpdate("1.1.0.0"));
        Directory.Delete(tempRoot, recursive: true);
    }

    private static string GetScopedTestRoot(string tempRoot, string executablePath)
    {
        var executableHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(executablePath.ToUpperInvariant())));
        return Path.Combine(tempRoot, "ApixPress-Updates", executableHash);
    }

    /// <summary>在 tempRoot 下伪造一份"下载完成并已登记"的暂存工作区（1.2.0.0 版本目录 + 登记文件）。</summary>
    private static void WriteStagedDescriptor(string tempRoot, string targetVersion)
    {
        var stagingRoot = Path.Combine(tempRoot, "ApixPress-Update");
        var workspace = Path.Combine(stagingRoot, targetVersion);
        Directory.CreateDirectory(Path.Combine(workspace, "package"));
        var restartExecutable = Path.Combine(tempRoot, "ApixPress.exe");
        File.WriteAllText(restartExecutable, "stub");
        var descriptor = new AppUpdateStagedPackageDto
        {
            WorkspaceDirectory = workspace,
            PackageFilePath = Path.Combine(workspace, "package.zip"),
            ExtractDirectory = Path.Combine(workspace, "package"),
            TargetDirectory = tempRoot,
            RestartExecutablePath = restartExecutable,
            TargetVersion = targetVersion
        };
        File.WriteAllText(
            Path.Combine(stagingRoot, "pending-update.json"),
            System.Text.Json.JsonSerializer.Serialize(descriptor, ApixPress.App.Helpers.AppDocumentJsonSerializerContext.Default.AppUpdateStagedPackageDto));
    }

    private static ApplicationUpdateService CreatePendingTestService(
        IConfiguration configuration, HttpClient httpClient, string tempRoot)
    {
        return new ApplicationUpdateService(
            configuration,
            httpClient,
            startInfo => Process.GetCurrentProcess(),
            () => Path.Combine(tempRoot, "ApixPress.exe"),
            () => 9527,
            () => tempRoot,
            () => tempRoot);
    }

    private static IConfiguration CreateConfiguration()
    {
        return new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Update:ChannelName"] = "GitHub Releases",
                ["Update:VersionManifestUrl"] = "https://github.com/azrng/ApixPress/releases/latest/download/versions.json"
            })
            .Build();
    }

    private static string DecodeEncodedCommand(string cmdContent)
    {
        const string marker = " -EncodedCommand ";
        var markerIndex = cmdContent.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(markerIndex >= 0);

        var encodedStart = markerIndex + marker.Length;
        var encodedEnd = cmdContent.IndexOf("\r\n", encodedStart, StringComparison.Ordinal);
        Assert.True(encodedEnd > encodedStart);

        return Encoding.Unicode.GetString(Convert.FromBase64String(cmdContent[encodedStart..encodedEnd]));
    }

    private static byte[] CreateZipBytes(string entryName, string content)
    {
        using var packageStream = new MemoryStream();
        using (var archive = new ZipArchive(packageStream, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = archive.CreateEntry(entryName);
            using var entryStream = entry.Open();
            var entryBytes = Encoding.UTF8.GetBytes(content);
            entryStream.Write(entryBytes);
        }

        return packageStream.ToArray();
    }

    private sealed class SynchronousProgressCollector : IProgress<AppUpdateProgressDto>
    {
        public Action? OnDownload { get; init; }

        public List<AppUpdateProgressDto> Reports { get; } = [];

        public void Report(AppUpdateProgressDto value)
        {
            Reports.Add(value);
            if (value.Stage == AppUpdateProgressStage.Downloading)
                OnDownload?.Invoke();
        }
    }

    private sealed class FakeHttpMessageHandler : HttpMessageHandler
    {
        private readonly HttpResponseMessage _response;

        public FakeHttpMessageHandler(string responseBody)
            : this(Encoding.UTF8.GetBytes(responseBody), "application/json")
        {
        }

        public FakeHttpMessageHandler(byte[] responseBody, string contentType)
        {
            _response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(responseBody)
            };
            _response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(_response);
        }
    }
}
