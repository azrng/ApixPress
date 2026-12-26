using ApixPress.App.Data.Context;
using ApixPress.App.Data.Ado;

namespace ApixPress.App.Tests.Repositories;

public sealed class DatabaseInitializerTests
{
    [Fact]
    public void Initialize_ShouldOnlyCleanSyncSnapshotsInItsOwnDataDirectory()
    {
        using var current = new TestSqliteConnectionFactory();
        using var other = new TestSqliteConnectionFactory();
        const string name = "sync-snapshot-20261226-120000.ape";
        var stale = Path.Combine(current.DataDirectory, name);
        var active = Path.Combine(other.DataDirectory, name);
        File.WriteAllText(stale, "stale");
        File.WriteAllText(active, "active");

        new DatabaseInitializer(current).Initialize();

        Assert.False(File.Exists(stale));
        Assert.Equal("active", File.ReadAllText(active));
    }

    [Fact]
    public void Initialize_ShouldApplyInitialMigrationWithoutCreatingProjectForEmptyDatabase()
    {
        using var factory = new TestSqliteConnectionFactory();
        var initializer = new DatabaseInitializer(factory);

        initializer.Initialize();

        using var connection = factory.CreateConnection();
        connection.Open();

        var schemaVersion = connection.SelectScalar<long>("select max(version) from schema_migrations");
        var projectCount = connection.SelectScalar<long>("select count(1) from projects");
        var environmentCount = connection.SelectScalar<long>("select count(1) from project_environments");
        var httpSettingsTableCount = connection.SelectScalar<long>(
            "select count(1) from sqlite_master where type = 'table' and name = 'project_http_settings'");
        var basicColumnCount = connection.SelectScalar<long>(
            "select count(1) from pragma_table_info('project_http_settings') where name in ('basic_username', 'basic_password')");
        var exportSettingsTableCount = connection.SelectScalar<long>(
            "select count(1) from sqlite_master where type = 'table' and name = 'project_export_settings'");
        var exportSettingsColumnCount = connection.SelectScalar<long>(
            "select count(1) from pragma_table_info('project_export_settings') where name in ('format', 'include_interfaces', 'include_request_cases', 'include_environments', 'include_request_history', 'last_output_directory')");
        var projectSortOrderColumnCount = connection.SelectScalar<long>(
            "select count(1) from pragma_table_info('projects') where name = 'sort_order'");
        var historyPagingIndexCount = connection.SelectScalar<long>(
            "select count(1) from sqlite_master where type = 'index' and name = 'ix_request_history_project_timestamp_id'");
        var requestCaseSortOrderColumnCount = connection.SelectScalar<long>(
            "select count(1) from pragma_table_info('request_cases') where name = 'sort_order'");
        var requestCaseFolderOrderIndexCount = connection.SelectScalar<long>(
            "select count(1) from sqlite_master where type = 'index' and name = 'ix_request_cases_project_folder_order'");

        Assert.Equal(DatabaseInitializer.CurrentSchemaVersion, schemaVersion);
        Assert.Equal(0, projectCount);
        Assert.Equal(0, environmentCount);
        Assert.Equal(1, httpSettingsTableCount);
        Assert.Equal(2, basicColumnCount);
        Assert.Equal(1, exportSettingsTableCount);
        Assert.Equal(6, exportSettingsColumnCount);
        Assert.Equal(1, projectSortOrderColumnCount);
        Assert.Equal(1, historyPagingIndexCount);
        Assert.Equal(1, requestCaseSortOrderColumnCount);
        Assert.Equal(1, requestCaseFolderOrderIndexCount);
    }

    [Fact]
    public void Initialize_ShouldUpgradeVersionOneDatabaseWithProjectHttpSettingsTable()
    {
        using var factory = new TestSqliteConnectionFactory();
        using (var connection = factory.CreateConnection())
        {
            connection.Open();
            connection.Execute(
                """
                create table schema_migrations (
                    version integer primary key,
                    applied_at text not null
                );

                insert into schema_migrations (version, applied_at)
                values (1, '2026-05-13T00:00:00Z');

                create table projects (
                    id text primary key,
                    name text not null,
                    description text not null default '',
                    is_default integer not null default 0,
                    created_at text not null,
                    updated_at text not null
                );

                create table project_environments (
                    id text primary key,
                    project_id text not null,
                    name text not null,
                    base_url text not null default '',
                    is_active integer not null default 0,
                    sort_order integer not null default 0,
                    created_at text not null,
                    updated_at text not null
                );

                create table api_documents (
                    id text primary key,
                    project_id text not null,
                    name text not null,
                    source_type text not null,
                    source_value text not null,
                    base_url text not null default '',
                    raw_json text not null,
                    imported_at text not null
                );

                create table api_endpoints (
                    id text primary key,
                    document_id text not null,
                    group_name text not null,
                    name text not null,
                    method text not null,
                    path text not null,
                    description text not null default '',
                    request_body_mode text not null default 'None',
                    request_body_template text not null default ''
                );

                create table request_parameters (
                    id text primary key,
                    endpoint_id text not null,
                    parameter_type text not null,
                    name text not null,
                    default_value text not null default '',
                    description text not null default '',
                    required integer not null default 0
                );

                create table request_cases (
                    id text primary key,
                    project_id text not null,
                    entry_type text not null default 'quick-request',
                    name text not null,
                    group_name text not null,
                    folder_path text not null default '',
                    parent_id text not null default '',
                    tags_json text not null default '[]',
                    description text not null default '',
                    request_snapshot_json text not null,
                    updated_at text not null
                );

                create table environment_variables (
                    id text primary key,
                    environment_id text not null,
                    environment_name text not null default '',
                    key text not null,
                    value text not null default '',
                    is_enabled integer not null default 1
                );

                create table request_history (
                    id text primary key,
                    project_id text not null,
                    timestamp text not null,
                    request_snapshot_json text not null,
                    response_snapshot_json text not null default '{}'
                );
                """);
        }

        var initializer = new DatabaseInitializer(factory);

        initializer.Initialize();

        using var verificationConnection = factory.CreateConnection();
        verificationConnection.Open();

        var schemaVersion = verificationConnection.SelectScalar<long>("select max(version) from schema_migrations");
        var httpSettingsTableCount = verificationConnection.SelectScalar<long>(
            "select count(1) from sqlite_master where type = 'table' and name = 'project_http_settings'");
        var basicColumnCount = verificationConnection.SelectScalar<long>(
            "select count(1) from pragma_table_info('project_http_settings') where name in ('basic_username', 'basic_password')");

        Assert.Equal(DatabaseInitializer.CurrentSchemaVersion, schemaVersion);
        Assert.Equal(1, httpSettingsTableCount);
        Assert.Equal(2, basicColumnCount);
    }

    [Fact]
    public async Task Initialize_ShouldPreserveLegacyProjectOrderWhenAddingSortOrder()
    {
        using var factory = new TestSqliteConnectionFactory();
        await factory.InitializeAsync();

        using (var connection = factory.CreateConnection())
        {
            connection.Open();
            connection.Execute(
                """
                insert into projects (id, name, description, is_default, created_at, updated_at, sort_order)
                values
                    ('project-default', '默认项目', '', 1, '2026-01-01', '2026-01-01', 0),
                    ('project-new', '较新项目', '', 0, '2026-01-01', '2026-03-01', 0),
                    ('project-old', '较早项目', '', 0, '2026-01-01', '2026-01-02', 0);

                alter table projects drop column sort_order;
                delete from schema_migrations where version >= 9;
                """);
        }

        new DatabaseInitializer(factory).Initialize();

        using var verificationConnection = factory.CreateConnection();
        verificationConnection.Open();
        var orderedIds = verificationConnection.Query("select id from projects order by sort_order", static reader => reader.GetText("id") ?? string.Empty).ToArray();

        Assert.Equal(new[] { "project-default", "project-new", "project-old" }, orderedIds);
    }

    [Fact]
    public void Initialize_ShouldFlattenLegacyDefaultModuleFolderPath()
    {
        using var factory = new TestSqliteConnectionFactory();
        var initializer = new DatabaseInitializer(factory);
        initializer.Initialize();

        // 模拟版本 3 的历史数据：未分组接口被归入"默认模块"虚拟目录
        using (var connection = factory.CreateConnection())
        {
            connection.Open();
            connection.Execute(
                """
                insert into projects (id, name, description, is_default, created_at, updated_at)
                values ('p-legacy', '历史项目', '', 0, '2026-01-01T00:00:00Z', '2026-01-01T00:00:00Z')
                """);
            connection.Execute(
                """
                insert into request_cases (
                    id, project_id, entry_type, name, group_name, folder_path,
                    parent_id, tags_json, description, request_snapshot_json, updated_at)
                values ('c-legacy', 'p-legacy', 'http-interface', 'get接口', '接口', '默认模块',
                        '', '[]', '', '{}', '2026-01-01T00:00:00Z')
                """);
            // 删除全部已应用的新版本记录，把版本回退到 3，强制最新迁移重跑（模拟从版本 3 升级）
            connection.Execute("delete from schema_migrations where version >= 4");
            connection.Execute("alter table projects drop column sort_order");
        }

        initializer.Initialize();

        using var verificationConnection = factory.CreateConnection();
        verificationConnection.Open();
        var folderPath = verificationConnection.SelectScalar<string>(
            "select folder_path from request_cases where id = 'c-legacy'");
        var schemaVersion = verificationConnection.SelectScalar<long>(
            "select max(version) from schema_migrations");

        Assert.Equal(string.Empty, folderPath);
        Assert.Equal(DatabaseInitializer.CurrentSchemaVersion, schemaVersion);
    }

    [Fact]
    public void Initialize_ShouldApplyFolderMoveIndexToVersionElevenDatabase()
    {
        using var factory = new TestSqliteConnectionFactory();
        new DatabaseInitializer(factory).Initialize();
        using (var connection = factory.CreateConnection())
        {
            connection.Open();
            connection.Execute("drop index ix_request_cases_project_folder_order");
            connection.Execute($"delete from schema_migrations where version >= {DatabaseInitializer.CurrentSchemaVersion}");
        }

        new DatabaseInitializer(factory).Initialize();

        using var verificationConnection = factory.CreateConnection();
        verificationConnection.Open();
        var schemaVersion = verificationConnection.SelectScalar<long>("select max(version) from schema_migrations");
        var indexCount = verificationConnection.SelectScalar<long>(
            "select count(1) from sqlite_master where type = 'index' and name = 'ix_request_cases_project_folder_order'");

        Assert.Equal(DatabaseInitializer.CurrentSchemaVersion, schemaVersion);
        Assert.Equal(1, indexCount);
    }

    [Fact]
    public void Initialize_ShouldApplyHistoryPagingIndexToAnExistingVersionNineDatabase()
    {
        using var factory = new TestSqliteConnectionFactory();
        new DatabaseInitializer(factory).Initialize();
        using (var connection = factory.CreateConnection())
        {
            connection.Open();
            connection.Execute("drop index ix_request_history_project_timestamp_id");
            // 回退到 v9，验证后续迁移仍会重建历史分页索引
            connection.Execute("delete from schema_migrations where version >= 10");
        }

        new DatabaseInitializer(factory).Initialize();

        using var verificationConnection = factory.CreateConnection();
        verificationConnection.Open();
        var schemaVersion = verificationConnection.SelectScalar<long>("select max(version) from schema_migrations");
        var indexCount = verificationConnection.SelectScalar<long>(
            "select count(1) from sqlite_master where type = 'index' and name = 'ix_request_history_project_timestamp_id'");

        Assert.Equal(DatabaseInitializer.CurrentSchemaVersion, schemaVersion);
        Assert.Equal(1, indexCount);
    }
}
