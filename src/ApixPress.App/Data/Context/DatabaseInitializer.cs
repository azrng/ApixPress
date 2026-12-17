using ApixPress.App.Data.Ado;
using ApixPress.App.Helpers;
using Azrng.Core.DependencyInjection;
using System.Data;
using System.Reflection;

namespace ApixPress.App.Data.Context;

public sealed class DatabaseInitializer : ISingletonDependency
{
    /// <summary>当前迁移版本；同步容器写入快照数据版本并作为拉取拒绝门槛（DES-T145）。</summary>
    internal const int CurrentSchemaVersion = 12;
    private const string SchemaMigrationsTable = "schema_migrations";

    private readonly IDbConnectionFactory _connectionFactory;

    public DatabaseInitializer(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public void Initialize()
    {
        using var connection = _connectionFactory.CreateConnection();
        connection.Open();

        // WAL 允许读写并发，避免"发请求写历史"与导入批量写互相阻塞；模式持久化，设置一次即可
        connection.Execute("pragma journal_mode=WAL;");

        var hasExistingWorkspace = HasExistingWorkspace(connection);
        EnsureMigrationsTable(connection);

        if (GetAppliedMigrationVersion(connection) < CurrentSchemaVersion)
        {
            RunMigrations(connection, hasExistingWorkspace);
        }

        CleanupSyncTempFiles(connection);
    }

    /// <summary>
    /// 清理同步残留临时文件（DES-T145）：进程在上传/拉取中途崩溃时留下的
    /// restore-*.tmp、sync-snapshot-*.db/.ape 一律删除；ApixPress.old-* 只保留最新 1 份
    /// （手动回退点），pre-restore-* 兜底副本永不自动删。清理失败不阻断启动。
    /// </summary>
    private static void CleanupSyncTempFiles(IDbConnection connection)
    {
        try
        {
            var databasePath = connection.SelectScalar<string>("select \"file\" from pragma_database_list where name = 'main'");
            if (string.IsNullOrWhiteSpace(databasePath))
            {
                return;
            }

            var dataRoot = Path.GetDirectoryName(databasePath);
            if (string.IsNullOrEmpty(dataRoot) || !Directory.Exists(dataRoot))
            {
                return;
            }

            foreach (var file in Directory.EnumerateFiles(dataRoot))
            {
                var name = Path.GetFileName(file);
                var isStaleTemp = name.StartsWith("restore-", StringComparison.OrdinalIgnoreCase)
                    && name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)
                    || name.StartsWith("sync-snapshot-", StringComparison.OrdinalIgnoreCase);
                if (isStaleTemp)
                {
                    TryDelete(file);
                }
            }

            // ApixPress.old-* 按名称（含时间戳）排序只留最新一份
            var oldBackups = Directory.EnumerateFiles(dataRoot, "ApixPress.old-*")
                .OrderByDescending(Path.GetFileName)
                .Skip(1)
                .ToList();
            foreach (var stale in oldBackups)
            {
                TryDelete(stale);
            }
        }
        catch (Exception exception)
        {
            CrashLog.Write(exception, "SyncTempCleanup");
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // 文件被占用（上次进程未完全退出）：下次启动再清
        }
    }

    public Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run(Initialize, cancellationToken);
    }

    private static void RunMigrations(IDbConnection connection, bool hasExistingWorkspace)
    {
        if (hasExistingWorkspace)
        {
            UpgradeLegacyWorkspace(connection);
        }

        var currentVersion = GetAppliedMigrationVersion(connection);
        for (var version = currentVersion + 1; version <= CurrentSchemaVersion; version++)
        {
            connection.Execute(LoadMigrationSql(version));
            UpgradeLegacyWorkspace(connection);
            MigrateLegacyWorkspaceData(connection);
            RecordMigrationVersion(connection, version);
        }
    }

    private static string LoadMigrationSql(int version)
    {
        var fileName = $"{version:D3}_Initial.sql";
        var migrationPath = WorkspacePaths.ResolveFromBaseDirectory(Path.Combine("Data", "Migrations", fileName));
        return File.Exists(migrationPath)
            ? File.ReadAllText(migrationPath)
            : EmbeddedResourceReader.ReadRequiredText(Assembly.GetExecutingAssembly(), $"Data.Migrations.{fileName}");
    }

    private static void EnsureMigrationsTable(IDbConnection connection)
    {
        connection.Execute(
            $"""
             create table if not exists {SchemaMigrationsTable} (
                 version integer primary key,
                 applied_at text not null
             )
             """);
    }

    private static int GetAppliedMigrationVersion(IDbConnection connection)
    {
        var version = connection.SelectScalar<long?>(
            $"select max(version) from {SchemaMigrationsTable}");
        return version.HasValue ? (int)version.Value : 0;
    }

    private static void RecordMigrationVersion(IDbConnection connection, int version)
    {
        connection.Execute(
            $"""
             insert or ignore into {SchemaMigrationsTable} (version, applied_at)
             values (@Version, @AppliedAt)
             """,
            new SqlParams()
                .Add("@Version", version)
                .Add("@AppliedAt", DateTime.UtcNow));
    }

    private static void UpgradeLegacyWorkspace(IDbConnection connection)
    {
        EnsureProjectWorkspaceTables(connection);
        EnsureColumn(connection, "api_documents", "project_id", "TEXT");
        EnsureColumn(connection, "request_cases", "project_id", "TEXT");
        EnsureColumn(connection, "api_endpoints", "request_body_mode", "TEXT NOT NULL DEFAULT 'None'");
        EnsureColumn(connection, "request_cases", "entry_type", "TEXT NOT NULL DEFAULT 'quick-request'");
        EnsureColumn(connection, "request_cases", "folder_path", "TEXT NOT NULL DEFAULT ''");
        EnsureColumn(connection, "request_cases", "parent_id", "TEXT NOT NULL DEFAULT ''");
        EnsureColumn(connection, "request_cases", "source_project_id", "TEXT NOT NULL DEFAULT ''");
        EnsureColumn(connection, "request_cases", "source_id", "TEXT NOT NULL DEFAULT ''");
        // T168 接口树手工排序：随升级路径幂等补列，避免迁移重放报 duplicate column
        EnsureColumn(connection, "request_cases", "sort_order", "INTEGER NOT NULL DEFAULT 0");
        EnsureColumn(connection, "request_history", "project_id", "TEXT");
        EnsureColumn(connection, "environment_variables", "environment_id", "TEXT");
        EnsureColumn(connection, "environment_variables", "environment_name", "TEXT NOT NULL DEFAULT ''");
        EnsureColumn(connection, "project_environments", "source_project_id", "TEXT NOT NULL DEFAULT ''");
        EnsureColumn(connection, "project_environments", "source_id", "TEXT NOT NULL DEFAULT ''");
        EnsureProjectHttpSettingsTable(connection);
        EnsureColumn(connection, "project_http_settings", "basic_username", "TEXT NOT NULL DEFAULT ''");
        EnsureColumn(connection, "project_http_settings", "basic_password", "TEXT NOT NULL DEFAULT ''");
        EnsureProjectExportSettingsTable(connection);

        connection.Execute("DROP INDEX IF EXISTS ux_request_cases_group_name;");
        connection.Execute("DROP INDEX IF EXISTS ux_request_cases_project_group_name;");
        connection.Execute("DROP INDEX IF EXISTS ux_environment_variables_name_key;");
        connection.Execute("CREATE UNIQUE INDEX IF NOT EXISTS ux_request_cases_project_entry_scope_name ON request_cases(project_id, entry_type, group_name, folder_path, parent_id, name);");
        connection.Execute("CREATE UNIQUE INDEX IF NOT EXISTS ux_environment_variables_environment_key ON environment_variables(environment_id, key);");
        connection.Execute("CREATE UNIQUE INDEX IF NOT EXISTS ux_projects_name ON projects(name);");
        connection.Execute("CREATE UNIQUE INDEX IF NOT EXISTS ux_projects_default ON projects(is_default) WHERE is_default = 1;");
        connection.Execute("CREATE UNIQUE INDEX IF NOT EXISTS ux_project_environments_project_name ON project_environments(project_id, name);");
        connection.Execute("CREATE UNIQUE INDEX IF NOT EXISTS ux_project_environments_project_active ON project_environments(project_id, is_active) WHERE is_active = 1;");
        connection.Execute("CREATE INDEX IF NOT EXISTS ix_api_documents_project_imported_at ON api_documents(project_id, imported_at DESC);");
        connection.Execute("CREATE INDEX IF NOT EXISTS ix_api_endpoints_document_id ON api_endpoints(document_id);");
        connection.Execute("CREATE INDEX IF NOT EXISTS ix_api_endpoints_method_path ON api_endpoints(method, path);");
        connection.Execute("CREATE INDEX IF NOT EXISTS ix_request_parameters_endpoint_id ON request_parameters(endpoint_id);");
        connection.Execute("CREATE INDEX IF NOT EXISTS ix_request_cases_project_parent_id ON request_cases(project_id, parent_id);");
        connection.Execute("CREATE INDEX IF NOT EXISTS ix_request_cases_project_listing ON request_cases(project_id, entry_type, folder_path, updated_at DESC);");
        connection.Execute("CREATE INDEX IF NOT EXISTS ix_request_cases_project_folder_order ON request_cases(project_id, entry_type, folder_path, sort_order);");
        connection.Execute("CREATE INDEX IF NOT EXISTS ix_request_cases_source ON request_cases(source_project_id, source_id);");
        connection.Execute("CREATE INDEX IF NOT EXISTS ix_project_environments_source ON project_environments(source_project_id, source_id);");

        connection.Execute("update request_cases set entry_type = 'quick-request' where ifnull(entry_type, '') = ''");
        connection.Execute("update request_cases set folder_path = '' where folder_path is null");
        connection.Execute("update request_cases set parent_id = '' where parent_id is null");
    }

    private static void EnsureProjectHttpSettingsTable(IDbConnection connection)
    {
        connection.Execute(
            """
            create table if not exists project_http_settings (
                project_id text primary key,
                auth_mode text not null default 'none',
                bearer_token text not null default '',
                basic_username text not null default '',
                basic_password text not null default '',
                updated_at text not null,
                foreign key(project_id) references projects(id) on delete cascade
            )
            """);
    }

    private static void EnsureProjectExportSettingsTable(IDbConnection connection)
    {
        connection.Execute(
            """
            create table if not exists project_export_settings (
                project_id text primary key,
                format text not null default 'backup',
                include_interfaces integer not null default 1,
                include_request_cases integer not null default 1,
                include_environments integer not null default 1,
                include_request_history integer not null default 0,
                last_output_directory text not null default '',
                updated_at text not null,
                foreign key(project_id) references projects(id) on delete cascade
            )
            """);
    }

    private static void MigrateLegacyWorkspaceData(IDbConnection connection)
    {
        var hasLegacyData = CountRows(connection, "api_documents") > 0
                            || CountRows(connection, "request_cases") > 0
                            || CountRows(connection, "request_history") > 0
                            || CountRows(connection, "environment_variables") > 0;
        var projectCount = CountRows(connection, "projects");

        if (projectCount == 0 && hasLegacyData)
        {
            CreateDefaultProjectForLegacyData(connection);
        }

        EnsureDefaultProject(connection);
        AssignLegacyRowsToDefaultProject(connection);
        EnsureActiveEnvironment(connection);
        connection.Execute("delete from environment_variables where lower(key) = 'baseurl'");
    }

    private static void CreateDefaultProjectForLegacyData(IDbConnection connection)
    {
        var projectId = Guid.NewGuid().ToString("N");
        var environmentId = Guid.NewGuid().ToString("N");
        var baseUrl = ResolveLegacyBaseUrl(connection);
        var now = DateTime.UtcNow;

        using var transaction = connection.BeginTransaction();
        connection.Execute(
            """
            insert into projects (id, name, description, is_default, created_at, updated_at)
            values (@Id, @Name, @Description, 1, @CreatedAt, @UpdatedAt)
            """,
            new SqlParams()
                .Add("@Id", projectId)
                .Add("@Name", "默认项目")
                .Add("@Description", "从旧版单项目工作区自动迁移")
                .Add("@CreatedAt", now)
                .Add("@UpdatedAt", now),
            transaction);
        connection.Execute(
            """
            insert into project_environments (id, project_id, name, base_url, is_active, sort_order, created_at, updated_at)
            values (@Id, @ProjectId, @Name, @BaseUrl, 1, 1, @CreatedAt, @UpdatedAt)
            """,
            new SqlParams()
                .Add("@Id", environmentId)
                .Add("@ProjectId", projectId)
                .Add("@Name", "默认环境")
                .Add("@BaseUrl", baseUrl)
                .Add("@CreatedAt", now)
                .Add("@UpdatedAt", now),
            transaction);
        connection.Execute("update api_documents set project_id = @ProjectId where ifnull(project_id, '') = ''", new SqlParams().Add("@ProjectId", projectId), transaction);
        connection.Execute("update request_cases set project_id = @ProjectId where ifnull(project_id, '') = ''", new SqlParams().Add("@ProjectId", projectId), transaction);
        connection.Execute("update request_history set project_id = @ProjectId where ifnull(project_id, '') = ''", new SqlParams().Add("@ProjectId", projectId), transaction);
        connection.Execute(
            "update environment_variables set environment_id = @EnvironmentId, environment_name = @EnvironmentName where ifnull(environment_id, '') = ''",
            new SqlParams().Add("@EnvironmentId", environmentId).Add("@EnvironmentName", "默认环境"),
            transaction);
        connection.Execute("delete from environment_variables where lower(key) = 'baseurl'", null, transaction);
        transaction.Commit();
    }

    private static void EnsureDefaultProject(IDbConnection connection)
    {
        if (CountRows(connection, "projects") == 0
            || connection.SelectScalar<long>("select count(1) from projects where is_default = 1") > 0)
        {
            return;
        }

        var firstProjectId = connection.SelectScalar<string>("select id from projects order by updated_at desc, name limit 1");
        if (!string.IsNullOrWhiteSpace(firstProjectId))
        {
            connection.Execute("update projects set is_default = case when id = @Id then 1 else 0 end", new SqlParams().Add("@Id", firstProjectId));
        }
    }

    private static void AssignLegacyRowsToDefaultProject(IDbConnection connection)
    {
        var defaultProjectId = ResolveDefaultProjectId(connection);
        if (string.IsNullOrWhiteSpace(defaultProjectId))
        {
            return;
        }

        connection.Execute("update api_documents set project_id = @ProjectId where ifnull(project_id, '') = ''", new SqlParams().Add("@ProjectId", defaultProjectId));
        connection.Execute("update request_cases set project_id = @ProjectId where ifnull(project_id, '') = ''", new SqlParams().Add("@ProjectId", defaultProjectId));
        connection.Execute("update request_history set project_id = @ProjectId where ifnull(project_id, '') = ''", new SqlParams().Add("@ProjectId", defaultProjectId));
    }

    private static void EnsureActiveEnvironment(IDbConnection connection)
    {
        var defaultProjectId = ResolveDefaultProjectId(connection);
        if (string.IsNullOrWhiteSpace(defaultProjectId))
        {
            return;
        }

        var activeEnvironmentId = connection.SelectScalar<string?>(
            "select id from project_environments where project_id = @ProjectId and is_active = 1 order by sort_order, name limit 1",
            new SqlParams().Add("@ProjectId", defaultProjectId));

        if (string.IsNullOrWhiteSpace(activeEnvironmentId))
        {
            activeEnvironmentId = Guid.NewGuid().ToString("N");
            connection.Execute(
                """
                insert into project_environments (id, project_id, name, base_url, is_active, sort_order, created_at, updated_at)
                values (@Id, @ProjectId, @Name, @BaseUrl, 1, 1, @CreatedAt, @UpdatedAt)
                """,
                new SqlParams()
                    .Add("@Id", activeEnvironmentId)
                    .Add("@ProjectId", defaultProjectId)
                    .Add("@Name", "默认环境")
                    .Add("@BaseUrl", ResolveLegacyBaseUrl(connection))
                    .Add("@CreatedAt", DateTime.UtcNow)
                    .Add("@UpdatedAt", DateTime.UtcNow));
        }

        connection.Execute(
            "update environment_variables set environment_id = @EnvironmentId, environment_name = @EnvironmentName where ifnull(environment_id, '') = ''",
            new SqlParams().Add("@EnvironmentId", activeEnvironmentId).Add("@EnvironmentName", "默认环境"));

        var legacyBaseUrl = ResolveLegacyBaseUrl(connection);
        if (!string.IsNullOrWhiteSpace(legacyBaseUrl))
        {
            connection.Execute(
                "update project_environments set base_url = @BaseUrl where id = @EnvironmentId and ifnull(base_url, '') = ''",
                new SqlParams().Add("@BaseUrl", legacyBaseUrl).Add("@EnvironmentId", activeEnvironmentId));
        }
    }

    private static string? ResolveDefaultProjectId(IDbConnection connection)
    {
        return connection.SelectScalar<string?>(
            "select id from projects where is_default = 1 order by updated_at desc limit 1")
            ?? connection.SelectScalar<string?>(
                "select id from projects order by updated_at desc, name limit 1");
    }

    private static void EnsureColumn(IDbConnection connection, string tableName, string columnName, string columnDefinition)
    {
        if (!TableExists(connection, tableName))
        {
            return;
        }

        var columns = connection.Query($"pragma table_info('{tableName}')", static reader => reader.GetText("name") ?? string.Empty);
        if (columns.Any(item => string.Equals(item, columnName, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        connection.Execute($"alter table {tableName} add column {columnName} {columnDefinition}");
    }

    private static bool HasExistingWorkspace(IDbConnection connection)
    {
        return TableExists(connection, "api_documents")
               || TableExists(connection, "request_cases")
               || TableExists(connection, "request_history")
               || TableExists(connection, "environment_variables");
    }

    private static bool TableExists(IDbConnection connection, string tableName)
    {
        return connection.SelectScalar<long>(
            "select count(1) from sqlite_master where type = 'table' and name = @Name",
            new SqlParams().Add("@Name", tableName)) > 0;
    }

    private static void EnsureProjectWorkspaceTables(IDbConnection connection)
    {
        connection.Execute(
            """
            create table if not exists projects (
                id text primary key,
                name text not null,
                description text not null default '',
                is_default integer not null default 0,
                created_at text not null,
                updated_at text not null
            )
            """);

        connection.Execute(
            """
            create table if not exists project_environments (
                id text primary key,
                project_id text not null,
                name text not null,
                base_url text not null default '',
                is_active integer not null default 0,
                sort_order integer not null default 0,
                created_at text not null,
                updated_at text not null
            )
            """);
    }

    private static long CountRows(IDbConnection connection, string tableName)
    {
        return connection.SelectScalar<long>($"select count(1) from {tableName}");
    }

    private static string ResolveLegacyBaseUrl(IDbConnection connection)
    {
        var environmentBaseUrl = connection.SelectScalar<string?>(
            "select value from environment_variables where lower(key) = 'baseurl' order by rowid desc limit 1");
        if (!string.IsNullOrWhiteSpace(environmentBaseUrl))
        {
            return environmentBaseUrl;
        }

        return connection.SelectScalar<string?>(
                   "select base_url from api_documents where ifnull(base_url, '') <> '' order by imported_at desc limit 1")
               ?? string.Empty;
    }
}
