using System.Globalization;
using System.Text.RegularExpressions;
using ApixPress.App.Data.Ado;
using ApixPress.App.Data.Context;
using ApixPress.App.Helpers;
using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Interfaces;
using Azrng.Core.DependencyInjection;
using Azrng.Core.Results;
using Microsoft.Data.Sqlite;
using System.Data;

namespace ApixPress.App.Services.Implementations;

/// <summary>
/// WebDAV 云同步编排（DES-T145 / CON-T145 §4）：快照 → 加密 → 上传 → 清理；
/// 拉取 = 回退点先传 → 下载 → 解密校验 → 本机兜底 → 原子覆盖。
/// 凭据由调用方注入，本服务不持久化凭据；除用户显式 PullAsync 外没有任何写本机数据的路径。
/// </summary>
public sealed class SyncService : ISyncService, ISingletonDependency
{
    /// <summary>云端固定目录名（CON-T145 §2）。</summary>
    internal const string RemoteDirectoryName = "ApixPress";

    /// <summary>可恢复快照命名过滤（CON-T145 §2）。</summary>
    internal static readonly Regex SnapshotNamePattern = new(@"^apixpress-(\d{8})-(\d{6})\.ape$", RegexOptions.Compiled);

    /// <summary>手动与定时共用的上传/拉取闸：并发返回「同步进行中」。</summary>
    private static readonly SemaphoreSlim UploadGate = new(1, 1);

    private readonly IDbConnectionFactory _connectionFactory;
    private readonly WebDavClient _webDav;

    public SyncService(IDbConnectionFactory connectionFactory)
        : this(connectionFactory, new WebDavClient())
    {
    }

    /// <summary>测试注入点：桩 WebDavClient。</summary>
    internal SyncService(IDbConnectionFactory connectionFactory, WebDavClient webDav)
    {
        _connectionFactory = connectionFactory;
        _webDav = webDav;
    }

    public async Task<IResultModel<bool>> TestConnectionAsync(SyncRequestDto request, CancellationToken cancellationToken)
    {
        var validation = ValidateRequest(request, requireBackupKey: false);
        if (validation is { } invalid)
        {
            return Fail<bool>(invalid.Message, invalid.Code);
        }

        try
        {
            var baseUrl = WebDavClient.NormalizeBaseUrl(request.Url)!;
            var response = await _webDav.PropfindRootAsync(baseUrl, request.User, request.Token, cancellationToken);
            return response.StatusCode switch
            {
                System.Net.HttpStatusCode.MultiStatus or System.Net.HttpStatusCode.OK => ResultModel<bool>.Success(true),
                System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden =>
                    Fail<bool>("认证失败(401/403):请检查账号与应用密码", "sync_auth"),
                _ => Fail<bool>($"WebDAV 服务异常({(int)response.StatusCode})", "sync_server")
            };
        }
        catch (WebDavProtocolException exception)
        {
            return Fail<bool>(exception.Message, "sync_network");
        }
    }

    public async Task<IResultModel<SyncSnapshotDto>> UploadAsync(SyncRequestDto request, CancellationToken cancellationToken)
    {
        var validation = ValidateRequest(request, requireBackupKey: true);
        if (validation is { } invalid)
        {
            return Fail<SyncSnapshotDto>(invalid.Message, invalid.Code);
        }

        if (!await UploadGate.WaitAsync(0, cancellationToken))
        {
            return Fail<SyncSnapshotDto>("同步进行中，请稍候", "sync_busy");
        }

        try
        {
            return await UploadCoreAsync(request, cancellationToken);
        }
        finally
        {
            UploadGate.Release();
        }
    }

    public async Task<IResultModel<IReadOnlyList<SyncSnapshotDto>>> ListAsync(SyncRequestDto request, CancellationToken cancellationToken)
    {
        var baseUrl = WebDavClient.NormalizeBaseUrl(request.Url);
        if (baseUrl is null || string.IsNullOrWhiteSpace(request.User))
        {
            return Fail<IReadOnlyList<SyncSnapshotDto>>("请先填写有效的网盘地址与账号", "sync_invalid_config");
        }

        try
        {
            var collectionUrl = WebDavClient.CombineUrl(baseUrl, RemoteDirectoryName);
            IReadOnlyList<SyncSnapshotDto> snapshots = (await _webDav.ListAsync(collectionUrl, request.User, request.Token, cancellationToken))
                .Where(entry => !entry.IsCollection && SnapshotNamePattern.IsMatch(entry.Name))
                .Select(ToSnapshotDto)
                .OrderByDescending(snapshot => snapshot.UploadedAt)
                .ToList();
            return ResultModel<IReadOnlyList<SyncSnapshotDto>>.Success(snapshots);
        }
        catch (WebDavProtocolException exception)
        {
            return Fail<IReadOnlyList<SyncSnapshotDto>>(exception.Message, "sync_server");
        }
    }

    public async Task<IResultModel<SyncRestoreResultDto>> PullAsync(SyncRequestDto request, CancellationToken cancellationToken)
    {
        var validation = ValidateRequest(request, requireBackupKey: true);
        if (validation is { } invalid)
        {
            return Fail<SyncRestoreResultDto>(invalid.Message, invalid.Code);
        }

        if (!SnapshotNamePattern.IsMatch(request.SnapshotName))
        {
            return Fail<SyncRestoreResultDto>("快照名称无效", "sync_invalid_name");
        }

        if (!await UploadGate.WaitAsync(0, cancellationToken))
        {
            return Fail<SyncRestoreResultDto>("同步进行中，请稍候", "sync_busy");
        }

        try
        {
            // ① 回退点：本机现状先上云；失败即中止，本机不动（无回退点不覆盖）
            var rollback = await UploadCoreAsync(request, cancellationToken);
            if (!rollback.IsSuccess || rollback.Data is null)
            {
                return Fail<SyncRestoreResultDto>($"回退点上传失败，已中止拉取：{rollback.Message}", "sync_rollback_failed");
            }

            var rollbackName = rollback.Data.Name;
            var baseUrl = WebDavClient.NormalizeBaseUrl(request.Url)!;
            var collectionUrl = WebDavClient.CombineUrl(baseUrl, RemoteDirectoryName);
            var databasePath = ResolveDatabasePath();
            var dataRoot = Path.GetDirectoryName(databasePath)!;

            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var containerTempPath = Path.Combine(dataRoot, $"restore-{stamp}.ape.tmp");
            var plaintextTempPath = Path.Combine(dataRoot, $"restore-{stamp}.db.tmp");
            try
            {
                // ② 下载 → ③ 解密（失败统一报口令/损坏，原库不动）
                await _webDav.DownloadAsync(WebDavClient.CombineFileUrl(collectionUrl, request.SnapshotName),
                    request.User, request.Token, containerTempPath, cancellationToken);
                await SnapshotCrypto.DecryptAsync(
                    containerTempPath, plaintextTempPath, request.BackupKey,
                    DatabaseInitializer.CurrentSchemaVersion, cancellationToken);

                // ④ 明文校验（全部先于任何写操作）
                VerifySqliteMagic(plaintextTempPath);
                VerifyIntegrity(plaintextTempPath);

                // ⑤ 断开全部连接池 → ⑥ 本机兜底副本
                SqliteConnection.ClearAllPools();
                var fallbackPath = Path.Combine(dataRoot, $"ApixPress.pre-restore-{stamp}.db");
                VacuumInto(databasePath, fallbackPath);

                // ⑦ 同卷 rename 原子覆盖；失败尽力回滚
                var backupDatabasePath = Path.Combine(dataRoot, $"ApixPress.old-{stamp}");
                try
                {
                    File.Move(databasePath, backupDatabasePath);
                    File.Move(plaintextTempPath, databasePath);
                }
                catch (IOException)
                {
                    TryRestoreOriginal(databasePath, backupDatabasePath);
                    throw;
                }

                DeleteSidecarFiles(databasePath);
                TryDeleteFile(containerTempPath);

                return ResultModel<SyncRestoreResultDto>.Success(new SyncRestoreResultDto
                {
                    RequiresRestart = true,
                    LocalFallbackPath = fallbackPath,
                    RollbackSnapshotName = rollbackName
                });
            }
            catch
            {
                TryDeleteFile(containerTempPath);
                TryDeleteFile(plaintextTempPath);
                throw;
            }
        }
        catch (SnapshotCryptoException exception)
        {
            return Fail<SyncRestoreResultDto>(exception.Message + "（本机数据未被改动）", "sync_decrypt_failed");
        }
        catch (WebDavProtocolException exception)
        {
            return Fail<SyncRestoreResultDto>($"{exception.Message}（本机数据未被改动）", "sync_network");
        }
        catch (IOException exception)
        {
            CrashLog.Write(exception, "SyncPullReplace");
            return Fail<SyncRestoreResultDto>($"覆盖本机数据库失败：{exception.Message}，请重启应用后重试", "sync_replace_failed");
        }
        finally
        {
            UploadGate.Release();
        }
    }

    public async Task<IResultModel<bool>> DeleteAsync(SyncRequestDto request, CancellationToken cancellationToken)
    {
        var baseUrl = WebDavClient.NormalizeBaseUrl(request.Url);
        if (baseUrl is null || string.IsNullOrWhiteSpace(request.User))
        {
            return Fail<bool>("请先填写有效的网盘地址与账号", "sync_invalid_config");
        }

        try
        {
            var url = WebDavClient.CombineFileUrl(WebDavClient.CombineUrl(baseUrl, RemoteDirectoryName), request.SnapshotName);
            var response = await _webDav.DeleteAsync(url, request.User, request.Token, cancellationToken);
            return response.StatusCode is System.Net.HttpStatusCode.NotFound
                or System.Net.HttpStatusCode.NoContent
                or System.Net.HttpStatusCode.OK
                ? ResultModel<bool>.Success(true)
                : Fail<bool>($"删除失败({(int)response.StatusCode})", "sync_server");
        }
        catch (WebDavProtocolException exception)
        {
            return Fail<bool>(exception.Message, "sync_network");
        }
    }

    // ── 上传核心（闸内执行） ──

    private async Task<IResultModel<SyncSnapshotDto>> UploadCoreAsync(SyncRequestDto request, CancellationToken cancellationToken)
    {
        var baseUrl = WebDavClient.NormalizeBaseUrl(request.Url)!;
        string? snapshotPath = null;
        string? containerPath = null;
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var databasePath = ResolveDatabasePath();
            var dataRoot = Path.GetDirectoryName(databasePath)!;
            var collectionUrl = WebDavClient.CombineUrl(baseUrl, RemoteDirectoryName);
            await EnsureRemoteDirectoryAsync(collectionUrl, request.User, request.Token, cancellationToken);

            // 命名恒为秒级时间戳（正则过滤死格式），同秒撞名只能等下一秒重取名字再传（回退点紧跟手动备份场景）
            for (var attempt = 0; ; attempt++)
            {
                if (attempt > 0)
                {
                    await Task.Delay(1100, cancellationToken);
                }

                TryDeleteFile(snapshotPath);
                TryDeleteFile(containerPath);
                var now = DateTime.Now;
                var stamp = now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
                snapshotPath = Path.Combine(dataRoot, $"sync-snapshot-{stamp}.db");
                containerPath = Path.Combine(dataRoot, $"sync-snapshot-{stamp}.ape");

                // 一致性快照：VACUUM INTO 不锁写原库（WAL）
                VacuumInto(databasePath, snapshotPath);
                if (!request.IncludeHistory)
                {
                    TrimHistoryFromCopy(snapshotPath);
                }

                var schemaVersion = ReadSchemaVersion(snapshotPath);
                await SnapshotCrypto.EncryptAsync(snapshotPath, containerPath, request.BackupKey, schemaVersion, cancellationToken);

                var snapshotName = $"apixpress-{stamp}.ape";
                var putResponse = await _webDav.PutAsync(
                    WebDavClient.CombineFileUrl(collectionUrl, snapshotName),
                    request.User, request.Token,
                    new FileStream(containerPath, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan),
                    cancellationToken);
                if (putResponse.StatusCode == System.Net.HttpStatusCode.PreconditionFailed)
                {
                    if (attempt >= 2)
                    {
                        return Fail<SyncSnapshotDto>("云端已存在同名快照，请稍后重试", "sync_conflict");
                    }

                    continue;
                }

                if (!putResponse.IsSuccess)
                {
                    return putResponse.StatusCode switch
                    {
                        System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden =>
                            Fail<SyncSnapshotDto>("认证失败(401/403):请检查账号与应用密码", "sync_auth"),
                        _ => Fail<SyncSnapshotDto>($"上传失败({(int)putResponse.StatusCode})", "sync_server")
                    };
                }

                var sizeBytes = new FileInfo(containerPath).Length;
                PerfLog.Log("云同步·上传", stopwatch.ElapsedMilliseconds, snapshotName);

                // 清理超保留数旧快照：单条失败仅 warning，不推翻上传成功事实
                await CleanupOldSnapshotsAsync(collectionUrl, request, cancellationToken);

                return ResultModel<SyncSnapshotDto>.Success(new SyncSnapshotDto
                {
                    Name = snapshotName,
                    UploadedAt = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, now.Second),
                    SizeBytes = sizeBytes
                });
            }
        }
        catch (WebDavProtocolException exception)
        {
            return Fail<SyncSnapshotDto>(exception.Message, "sync_network");
        }
        catch (IOException exception)
        {
            CrashLog.Write(exception, "SyncUploadDisk");
            return Fail<SyncSnapshotDto>($"本机快照读写失败：{exception.Message}", "sync_disk");
        }
        finally
        {
            // 快照明文与密文临时文件只在本机短暂存在，无论成败都删除
            TryDeleteFile(snapshotPath);
            TryDeleteFile(containerPath);
        }
    }

    private async Task EnsureRemoteDirectoryAsync(string collectionUrl, string user, string token, CancellationToken cancellationToken)
    {
        var probe = await _webDav.PropfindAsync(collectionUrl, user, token, cancellationToken);
        if (probe.IsSuccess)
        {
            return;
        }

        if (probe.StatusCode != System.Net.HttpStatusCode.NotFound)
        {
            throw new WebDavProtocolException($"检查云端目录失败({(int)probe.StatusCode})");
        }

        var mkcol = await _webDav.MkcolAsync(collectionUrl, user, token, cancellationToken);
        // 405 = 并发下目录已被别的实例建好，视为成功
        if (!mkcol.IsSuccess && mkcol.StatusCode != System.Net.HttpStatusCode.MethodNotAllowed)
        {
            throw new WebDavProtocolException($"创建云端目录失败({(int)mkcol.StatusCode})");
        }
    }

    private async Task CleanupOldSnapshotsAsync(string collectionUrl, SyncRequestDto request, CancellationToken cancellationToken)
    {
        try
        {
            var entries = await _webDav.ListAsync(collectionUrl, request.User, request.Token, cancellationToken);
            var obsolete = entries
                .Where(entry => !entry.IsCollection && SnapshotNamePattern.IsMatch(entry.Name))
                .OrderByDescending(entry => ParseNameTimestamp(entry.Name) ?? DateTime.MinValue)
                .Skip(Math.Max(1, request.KeepCount))
                .ToList();
            foreach (var entry in obsolete)
            {
                try
                {
                    var response = await _webDav.DeleteAsync(WebDavClient.CombineFileUrl(collectionUrl, entry.Name), request.User, request.Token, cancellationToken);
                    if (!response.IsSuccess && response.StatusCode != System.Net.HttpStatusCode.NotFound)
                    {
                        CrashLog.Write(null, $"SyncCleanup warning: {entry.Name} -> {(int)response.StatusCode}");
                    }
                }
                catch (WebDavProtocolException exception)
                {
                    CrashLog.Write(exception, $"SyncCleanup warning: {entry.Name}");
                }
            }
        }
        catch (Exception exception) when (exception is WebDavProtocolException or OperationCanceledException)
        {
            // 列表失败不影响上传成功
            if (exception is not OperationCanceledException)
            {
                CrashLog.Write(exception, "SyncCleanup warning: list");
            }
        }
    }

    // ── 本机快照操作 ──

    private string ResolveDatabasePath()
    {
        using var connection = _connectionFactory.CreateConnection();
        connection.Open();
        var path = connection.SelectScalar<string>("select \"file\" from pragma_database_list where name = 'main'");
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new InvalidOperationException("无法解析本机数据库文件路径。");
        }

        return path;
    }

    private void VacuumInto(string databasePath, string targetPath)
    {
        using var connection = new SqliteConnection($"Data Source={databasePath};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "vacuum into @target";
        command.Parameters.AddWithValue("@target", targetPath);
        command.ExecuteNonQuery();
    }

    /// <summary>只删副本里的历史，原库与本机历史不受影响（REQ-T145 快照范围）。</summary>
    private static void TrimHistoryFromCopy(string snapshotPath)
    {
        using var connection = new SqliteConnection($"Data Source={snapshotPath};Pooling=False");
        connection.Open();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "delete from request_history;";
            command.ExecuteNonQuery();
        }

        using var vacuum = connection.CreateCommand();
        vacuum.CommandText = "vacuum;";
        vacuum.ExecuteNonQuery();
    }

    /// <summary>快照数据版本 = 副本 schema_migrations 最大版本（CON-T145 §5）。</summary>
    internal static int ReadSchemaVersion(string databasePath)
    {
        using var connection = new SqliteConnection($"Data Source={databasePath};Pooling=False;Mode=ReadOnly");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "select max(version) from schema_migrations;";
        var value = command.ExecuteScalar();
        return value is long or int ? Convert.ToInt32(value) : 0;
    }

    internal static void VerifySqliteMagic(string plaintextPath)
    {
        using var stream = File.OpenRead(plaintextPath);
        var header = new byte[16];
        if (stream.Read(header) != 16 || !"SQLite format 3\0"u8.SequenceEqual(header))
        {
            throw new SnapshotCryptoException("快照不是有效的 SQLite 数据库（本机数据未被改动）");
        }
    }

    private static void VerifyIntegrity(string plaintextPath)
    {
        using var connection = new SqliteConnection($"Data Source={plaintextPath};Pooling=False;Mode=ReadOnly");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "pragma integrity_check;";
        var result = command.ExecuteScalar()?.ToString();
        if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
        {
            throw new SnapshotCryptoException($"快照完整性校验未通过（{result}）（本机数据未被改动）");
        }
    }

    private static void TryRestoreOriginal(string databasePath, string backupDatabasePath)
    {
        try
        {
            if (File.Exists(backupDatabasePath) && !File.Exists(databasePath))
            {
                File.Move(backupDatabasePath, databasePath);
            }
        }
        catch (IOException rollbackException)
        {
            CrashLog.Write(rollbackException, "SyncPullRollback");
        }
    }

    private static void DeleteSidecarFiles(string databasePath)
    {
        foreach (var suffix in new[] { "-wal", "-shm" })
        {
            TryDeleteFile(databasePath + suffix);
        }
    }

    // ── 工具 ──

    internal static SyncSnapshotDto ToSnapshotDto(WebDavEntry entry)
    {
        // 时间优先取服务器 getlastmodified，缺失回退文件名时间戳（文件名恒有效，正则已过滤）
        var timestamp = entry.LastModified ?? ParseNameTimestamp(entry.Name) ?? DateTime.Now;
        return new SyncSnapshotDto
        {
            Name = entry.Name,
            UploadedAt = timestamp,
            SizeBytes = entry.SizeBytes
        };
    }

    internal static DateTime? ParseNameTimestamp(string name)
    {
        var match = SnapshotNamePattern.Match(name);
        if (!match.Success)
        {
            return null;
        }

        return DateTime.TryParseExact(
            $"{match.Groups[1].Value}{match.Groups[2].Value}",
            "yyyyMMddHHmmss",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var parsed)
            ? parsed
            : null;
    }

    private static (string Message, string Code)? ValidateRequest(SyncRequestDto request, bool requireBackupKey)
    {
        if (WebDavClient.NormalizeBaseUrl(request.Url) is null)
        {
            return ("请先填写有效的网盘地址", "sync_invalid_config");
        }

        if (string.IsNullOrWhiteSpace(request.User) || string.IsNullOrEmpty(request.Token))
        {
            return ("请先填写账号与应用密码", "sync_invalid_config");
        }

        if (requireBackupKey && string.IsNullOrEmpty(request.BackupKey))
        {
            return ("请先设置备份口令", "sync_invalid_config");
        }

        return null;
    }

    private static IResultModel<T> Fail<T>(string message, string errorCode) => ResultModel<T>.Failure(message, errorCode);

    private static void TryDeleteFile(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
    }
}
