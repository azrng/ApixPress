using System.Net;
using System.Text;
using ApixPress.App.Data.Ado;
using ApixPress.App.Data.Context;
using ApixPress.App.Helpers;
using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Implementations;
using Microsoft.Data.Sqlite;

namespace ApixPress.App.Tests.Services;

/// <summary>
/// SyncService 关键边界测试（DES-T145）：命名过滤、上传产物为可解密容器且按范围裁剪历史、
/// 超保留数清理、拉取解密失败原库不动。WebDAV 用内存文件系统桩替换协议层。
/// </summary>
public sealed class SyncServiceTests : IAsyncLifetime, IDisposable
{
    private readonly TestSqliteConnectionFactory _connectionFactory = new();
    private readonly InMemoryWebDav _webDav = new();
    private readonly SyncService _service;

    public SyncServiceTests()
    {
        _service = new SyncService(_connectionFactory, new WebDavClient(_webDav.SendAsync));
    }

    public async Task InitializeAsync() => await _connectionFactory.InitializeAsync();

    public Task DisposeAsync()
    {
        _connectionFactory.Dispose();
        return Task.CompletedTask;
    }

    public void Dispose()
    {
    }

    private static SyncRequestDto Request(string snapshotName = "", int keepCount = 10, bool includeHistory = false) => new()
    {
        Url = "https://dav.test/dav",
        User = "user",
        Token = "app-pass",
        BackupKey = "s3cret-口令",
        KeepCount = keepCount,
        IncludeHistory = includeHistory,
        SnapshotName = snapshotName
    };

    [Fact]
    public async Task Upload_ShouldPutDecryptableContainerNamedByContract_AndLeaveNoTempFiles()
    {
        SeedHistory(3);

        var result = await _service.UploadAsync(Request(includeHistory: false), CancellationToken.None);

        Assert.True(result.IsSuccess, result.Message);
        var name = result.Data!.Name;
        Assert.Matches(@"^apixpress-\d{8}-\d{6}\.ape$", name);
        Assert.True(_webDav.Files.ContainsKey(name));

        // 上传物可解密且不含历史（快照范围：IncludeHistory=false 时副本已裁剪）
        var containerPath = Path.Combine(_connectionFactory.DataDirectory, "download.ape");
        File.WriteAllBytes(containerPath, _webDav.Files[name]);
        try
        {
            var plainPath = containerPath + ".db";
            var version = await SnapshotCrypto.DecryptAsync(containerPath, plainPath, "s3cret-口令", DatabaseInitializer.CurrentSchemaVersion, CancellationToken.None);
            Assert.Equal(DatabaseInitializer.CurrentSchemaVersion, version);
            Assert.Equal(0, CountRows(plainPath, "request_history"));
            Assert.True(CountRows(plainPath, "projects") >= 0);
            File.Delete(plainPath);
        }
        finally
        {
            File.Delete(containerPath);
        }

        // 本机不留快照明文/密文临时文件
        Assert.Empty(Directory.GetFiles(_connectionFactory.DataDirectory, "sync-snapshot-*"));
    }

    [Fact]
    public async Task Upload_WhenNameConflicts_ShouldRetryAndLeaveNoTempFiles()
    {
        _webDav.ConflictOnNextPut = true;

        var result = await _service.UploadAsync(Request(), CancellationToken.None);

        Assert.True(result.IsSuccess, result.Message);
        Assert.False(_webDav.ConflictOnNextPut);
        Assert.Single(_webDav.Files);
        Assert.Empty(Directory.GetFiles(_connectionFactory.DataDirectory, "sync-snapshot-*"));
    }

    [Fact]
    public async Task Upload_IncludeHistory_ShouldKeepHistoryRowsInContainer()
    {
        SeedHistory(3);

        var result = await _service.UploadAsync(Request(includeHistory: true), CancellationToken.None);

        Assert.True(result.IsSuccess, result.Message);
        var containerPath = Path.Combine(_connectionFactory.DataDirectory, "download.ape");
        File.WriteAllBytes(containerPath, _webDav.Files[result.Data!.Name]);
        try
        {
            var plainPath = containerPath + ".db";
            await SnapshotCrypto.DecryptAsync(containerPath, plainPath, "s3cret-口令", DatabaseInitializer.CurrentSchemaVersion, CancellationToken.None);
            Assert.Equal(3, CountRows(plainPath, "request_history"));
            File.Delete(plainPath);
        }
        finally
        {
            File.Delete(containerPath);
        }

        // 原库历史不因快照被删
        Assert.Equal(3, CountRows(ResolveDatabasePath(), "request_history"));
    }

    [Fact]
    public async Task Upload_ShouldDeleteSnapshotsBeyondKeepCount_NewestSurvives()
    {
        _webDav.Files["apixpress-20261201-100000.ape"] = new byte[] { 1 };
        _webDav.Files["apixpress-20261202-100000.ape"] = new byte[] { 2 };

        var result = await _service.UploadAsync(Request(keepCount: 2), CancellationToken.None);

        Assert.True(result.IsSuccess, result.Message);
        Assert.Equal(2, _webDav.Files.Count);
        Assert.Contains(result.Data!.Name, _webDav.Files.Keys);
        Assert.Contains("apixpress-20261202-100000.ape", _webDav.Files.Keys);
        Assert.DoesNotContain("apixpress-20261201-100000.ape", _webDav.Files.Keys);
    }

    [Fact]
    public async Task List_ShouldFilterForeignNames_AndOrderNewestFirst()
    {
        _webDav.Files["apixpress-20261201-100000.ape"] = new byte[] { 1 };
        _webDav.Files["apixpress-20261203-100000.ape"] = new byte[] { 3 };
        _webDav.Files["readme.txt"] = new byte[] { 9 };
        _webDav.Files["apixpress-snapshot-20261202.zip.enc"] = new byte[] { 9 };

        var result = await _service.ListAsync(Request(), CancellationToken.None);

        Assert.True(result.IsSuccess, result.Message);
        Assert.Equal(
            ["apixpress-20261203-100000.ape", "apixpress-20261201-100000.ape"],
            result.Data!.Select(snapshot => snapshot.Name));
    }

    [Fact]
    public async Task Pull_WrongBackupKey_ShouldFailAndLeaveDatabaseUntouched()
    {
        SeedHistory(1);
        var upload = await _service.UploadAsync(Request(includeHistory: false), CancellationToken.None);
        Assert.True(upload.IsSuccess, upload.Message);
        var snapshotName = upload.Data!.Name;
        var databasePath = ResolveDatabasePath();
        var before = File.ReadAllBytes(databasePath);

        var result = await _service.PullAsync(new SyncRequestDto
        {
            Url = "https://dav.test/dav",
            User = "user",
            Token = "app-pass",
            BackupKey = "wrong-key",
            SnapshotName = snapshotName
        }, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal("sync_decrypt_failed", result.Code);
        Assert.Equal(before, File.ReadAllBytes(databasePath));
        Assert.Empty(Directory.GetFiles(_connectionFactory.DataDirectory, "restore-*"));
        Assert.Empty(Directory.GetFiles(_connectionFactory.DataDirectory, "sync-snapshot-*"));
    }

    [Fact]
    public async Task Pull_InvalidSnapshotName_ShouldFailBeforeAnyUpload()
    {
        var result = await _service.PullAsync(Request(snapshotName: "../../evil.ape"), CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal("sync_invalid_name", result.Code);
        Assert.Empty(_webDav.Files);
    }

    private string ResolveDatabasePath()
    {
        using var connection = _connectionFactory.CreateConnection();
        connection.Open();
        return connection.SelectScalar<string>("select \"file\" from pragma_database_list where name = 'main'")!;
    }

    private void SeedHistory(int count)
    {
        using var connection = (SqliteConnection)_connectionFactory.CreateConnection();
        connection.Open();
        using (var seed = connection.CreateCommand())
        {
            seed.CommandText = "insert or ignore into projects (id, name, created_at, updated_at) values ('project-1', 'p', '2026-01-01', '2026-01-01');";
            seed.ExecuteNonQuery();
        }
        for (var i = 0; i < count; i++)
        {
            using var command = connection.CreateCommand();
            command.CommandText = """
                                  insert into request_history (id, project_id, timestamp, request_snapshot_json, response_snapshot_json)
                                  values (@id, 'project-1', '2026-12-11 10:00:00', '{}', '{}')
                                  """;
            command.Parameters.AddWithValue("@id", $"history-{i}");
            command.ExecuteNonQuery();
        }
    }

    private static int CountRows(string databasePath, string table)
    {
        using var connection = new SqliteConnection($"Data Source={databasePath};Pooling=False;Mode=ReadOnly");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"select count(*) from {table};";
        return Convert.ToInt32(command.ExecuteScalar());
    }

    /// <summary>内存 WebDAV：只实现 SyncService 用到的通道（PROPFIND 根/目录、MKCOL、PUT、GET、DELETE）。</summary>
    private sealed class InMemoryWebDav
    {
        public Dictionary<string, byte[]> Files { get; } = [];
        public bool ConflictOnNextPut { get; set; }

        private bool DirectoryExists => Files.Count > 0;

        public Task<WebDavResponse> SendAsync(
            HttpMethod method,
            string url,
            string user,
            string token,
            HttpContent? content,
            Dictionary<string, string> headers,
            bool longRunning,
            CancellationToken cancellationToken)
        {
            if (method.Method == "PROPFIND")
            {
                if (url.EndsWith("ApixPress/", StringComparison.Ordinal))
                {
                    if (!DirectoryExists)
                    {
                        return Task.FromResult(new WebDavResponse(HttpStatusCode.NotFound, null, null, null));
                    }

                    return Task.FromResult(new WebDavResponse(HttpStatusCode.MultiStatus, BuildMultistatus(), null, null));
                }

                return Task.FromResult(new WebDavResponse(HttpStatusCode.MultiStatus, "<d:multistatus xmlns:d=\"DAV:\"></d:multistatus>", null, null));
            }

            if (method.Method == "MKCOL")
            {
                return Task.FromResult(new WebDavResponse(HttpStatusCode.Created, null, null, null));
            }

            var fileName = Uri.UnescapeDataString(url[(url.LastIndexOf('/') + 1)..]);
            if (method == HttpMethod.Put)
            {
                // 模拟真实请求释放上传内容，即使重名时不读取请求体也要关闭文件。
                using var upload = content!;
                // 与生产一致：If-None-Match:* 已存在 → 412 重名冲突（同秒回退点撞名场景）
                if (headers.ContainsKey("If-None-Match") && (ConflictOnNextPut || Files.ContainsKey(fileName)))
                {
                    ConflictOnNextPut = false;
                    return Task.FromResult(new WebDavResponse(HttpStatusCode.PreconditionFailed, null, null, null));
                }

                using var buffer = new MemoryStream();
                upload.ReadAsStream().CopyTo(buffer);
                Files[fileName] = buffer.ToArray();
                return Task.FromResult(new WebDavResponse(HttpStatusCode.Created, null, null, null));
            }

            if (method == HttpMethod.Get)
            {
                if (!Files.TryGetValue(fileName, out var bytes))
                {
                    return Task.FromResult(new WebDavResponse(HttpStatusCode.NotFound, null, null, null));
                }

                return Task.FromResult(new WebDavResponse(HttpStatusCode.OK, null, new MemoryStream(bytes), bytes.Length));
            }

            if (method == HttpMethod.Delete)
            {
                var existed = Files.Remove(fileName);
                return Task.FromResult(new WebDavResponse(existed ? HttpStatusCode.NoContent : HttpStatusCode.NotFound, null, null, null));
            }

            throw new NotSupportedException(method.ToString());
        }

        private string BuildMultistatus()
        {
            var builder = new StringBuilder("<?xml version=\"1.0\"?><d:multistatus xmlns:d=\"DAV:\">");
            foreach (var name in Files.Keys)
            {
                builder.Append($"<d:response><d:href>/dav/ApixPress/{name}</d:href><d:propstat><d:prop><d:getcontentlength>{Files[name].Length}</d:getcontentlength><d:resourcetype/></d:prop><d:status>HTTP/1.1 200 OK</d:status></d:propstat></d:response>");
            }

            builder.Append("</d:multistatus>");
            return builder.ToString();
        }
    }
}
