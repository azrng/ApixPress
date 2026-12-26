using ApixPress.App.Models.DTOs;
using ApixPress.App.Models.Entities;
using ApixPress.App.Repositories.Implementations;
using ApixPress.App.Services.Implementations;
using ApixPress.App.Tests.ViewModels;
using ApixPress.App.ViewModels;
using Azrng.Core.Json;
using Microsoft.Extensions.Options;

namespace ApixPress.App.Tests.Repositories;

public sealed partial class WorkspacePersistenceTests
{
    private static SysTextJsonSerializer CreateSerializer()
    {
        return new SysTextJsonSerializer(Options.Create(new DefaultJsonSerializerOptions()));
    }

    [Fact]
    public async Task EnvironmentManagerPersistsVariablesAndActivatesOnlySavedConfiguration()
    {
        using var factory = new TestSqliteConnectionFactory();
        await factory.InitializeAsync();
        var environmentRepository = new ProjectEnvironmentRepository(factory);
        var workspaceService = new ProjectWorkspaceService(new ProjectWorkspaceRepository(factory), environmentRepository);
        var environmentService = new EnvironmentVariableService(new EnvironmentVariableRepository(factory), environmentRepository);
        var created = await workspaceService.SaveAsync(new ProjectWorkspaceDto { Name = "环境管理联调" }, CancellationToken.None);
        var project = Assert.IsType<ProjectWorkspaceDto>(created.Data);

        using var panel = new EnvironmentPanelViewModel(environmentService);
        await panel.LoadProjectAsync(project.Id);
        var initial = Assert.IsType<ProjectEnvironmentItemViewModel>(panel.SelectedEnvironment);
        var manager = new EnvironmentManagerViewModel(panel, new ViewModelSharedTestDoubles.FakeClipboardService());
        manager.PrepareToOpen();
        initial.BaseUrl = "https://dev.example.test";
        await manager.AddEnvironmentCommand.ExecuteAsync(null);
        var qa = Assert.IsType<ProjectEnvironmentItemViewModel>(manager.EditingEnvironment);
        qa.Name = "测试";
        qa.BaseUrl = "https://qa.example.test";
        panel.AddVariableCommand.Execute(qa);
        var token = Assert.Single(qa.Variables);
        token.Key = "access_token";
        token.Value = "test-fixture";

        await manager.SaveAllCommand.ExecuteAsync(null);
        Assert.False(initial.HasUnsavedChanges);
        Assert.False(qa.HasUnsavedChanges);
        Assert.Equal(initial.Id, panel.GetSelectedEnvironmentDto()?.Id);

        qa.BaseUrl = "http://127..0.2:5182";
        await manager.SaveCommand.ExecuteAsync(null);
        Assert.Contains("主机名", qa.BaseUrlError);
        await manager.SaveAllCommand.ExecuteAsync(null);
        Assert.Same(qa, manager.EditingEnvironment);
        Assert.True(qa.HasUnsavedChanges);
        var stored = await environmentService.GetEnvironmentsAsync(project.Id, CancellationToken.None);
        Assert.Equal("https://qa.example.test", stored.Single(item => item.Id == qa.Id).BaseUrl);
        qa.BaseUrl = "https://draft.example.test";
        Assert.Empty(qa.BaseUrlError);
        token.Value = "unsaved-fixture";
        manager.CloseCommand.Execute(null);
        manager.PrepareToOpen();
        Assert.Same(qa, manager.EditingEnvironment);
        await manager.ActivateCommand.ExecuteAsync(null);
        var active = Assert.IsType<ProjectEnvironmentDto>(panel.GetSelectedEnvironmentDto());
        Assert.Equal(qa.Id, active.Id);
        Assert.Equal("https://qa.example.test", active.BaseUrl);
        Assert.Equal("test-fixture", Assert.Single(active.ExecutionVariables!).Value);

        using var freshPanel = new EnvironmentPanelViewModel(environmentService);
        await freshPanel.LoadProjectAsync(project.Id);
        Assert.Equal(qa.Id, freshPanel.GetSelectedEnvironmentDto()?.Id);

        await manager.RemoveEnvironmentCommand.ExecuteAsync(null);
        Assert.Equal(initial.Id, panel.GetSelectedEnvironmentDto()?.Id);
        await freshPanel.LoadProjectAsync(project.Id);
        Assert.Equal(initial.Id, freshPanel.GetSelectedEnvironmentDto()?.Id);
        Assert.Single(freshPanel.Environments);
    }

    [Fact]
    public async Task ProjectWorkspaceService_ShouldCreateDefaultProjectAndInitialEnvironment()
    {
        using var factory = new TestSqliteConnectionFactory();
        await factory.InitializeAsync();

        var projectRepository = new ProjectWorkspaceRepository(factory);
        var environmentRepository = new ProjectEnvironmentRepository(factory);
        var service = new ProjectWorkspaceService(projectRepository, environmentRepository);
        var environmentService = new EnvironmentVariableService(new EnvironmentVariableRepository(factory), environmentRepository);

        var saveResult = await service.SaveAsync(new ProjectWorkspaceDto
        {
            Name = "支付中心",
            Description = "默认项目"
        }, CancellationToken.None);

        Assert.True(saveResult.IsSuccess);
        Assert.NotNull(saveResult.Data);
        Assert.True(saveResult.Data!.IsDefault);

        var startupProject = await service.GetStartupProjectAsync(CancellationToken.None);
        Assert.NotNull(startupProject);
        Assert.Equal(saveResult.Data.Id, startupProject!.Id);

        var environments = await environmentService.GetEnvironmentsAsync(saveResult.Data.Id, CancellationToken.None);
        var environment = Assert.Single(environments);
        Assert.Equal("开发", environment.Name);
        Assert.True(environment.IsActive);
    }

    [Fact]
    public async Task ProjectWorkspaceService_ShouldPersistCustomProjectOrder()
    {
        using var factory = new TestSqliteConnectionFactory();
        await factory.InitializeAsync();

        var projectRepository = new ProjectWorkspaceRepository(factory);
        var service = new ProjectWorkspaceService(projectRepository, new ProjectEnvironmentRepository(factory));
        var first = (await service.SaveAsync(new ProjectWorkspaceDto { Name = "项目一" }, CancellationToken.None)).Data!;
        var second = (await service.SaveAsync(new ProjectWorkspaceDto { Name = "项目二" }, CancellationToken.None)).Data!;
        var third = (await service.SaveAsync(new ProjectWorkspaceDto { Name = "项目三" }, CancellationToken.None)).Data!;

        var reorderResult = await service.SetProjectOrderAsync(
            [third.Id, first.Id, second.Id],
            CancellationToken.None);

        Assert.True(reorderResult.IsSuccess);
        Assert.Equal(
            new[] { third.Id, first.Id, second.Id },
            (await service.GetProjectsAsync(CancellationToken.None)).Select(item => item.Id));

        var updateResult = await service.SaveAsync(new ProjectWorkspaceDto
        {
            Id = first.Id,
            Name = "项目一更新",
            Description = "更新项目信息"
        }, CancellationToken.None);

        Assert.True(updateResult.IsSuccess);
        Assert.Equal(
            new[] { third.Id, first.Id, second.Id },
            (await service.GetProjectsAsync(CancellationToken.None)).Select(item => item.Id));
    }

    [Fact]
    public async Task RequestCaseDeliveryRepository_ShouldRollbackEnvironmentWhenCaseInsertFails()
    {
        using var factory = new TestSqliteConnectionFactory();
        await factory.InitializeAsync();

        var projectService = new ProjectWorkspaceService(
            new ProjectWorkspaceRepository(factory),
            new ProjectEnvironmentRepository(factory));
        var project = (await projectService.SaveAsync(new ProjectWorkspaceDto
        {
            Name = "交付回滚项目"
        }, CancellationToken.None)).Data!;
        var repository = new RequestCaseDeliveryRepository(factory);
        var now = DateTime.UtcNow;

        await Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(() => repository.ImportAsync(
            new RequestCaseDeliveryImportPlan
            {
                ProjectId = project.Id,
                Environments =
                [
                    new ProjectEnvironmentEntity
                    {
                        Id = "delivery-env", ProjectId = project.Id, Name = "交付环境",
                        BaseUrl = "https://delivery.example.com", SortOrder = 2,
                        SourceProjectId = "source-project", SourceId = "source-env", CreatedAt = now, UpdatedAt = now
                    }
                ],
                RequestCases =
                [
                    new RequestCaseEntity
                    {
                        Id = "delivery-case-1", ProjectId = project.Id, EntryType = "http-case",
                        Name = "成功", GroupName = "用例", ParentId = "delivery-parent", TagsJson = "[]",
                        RequestSnapshotJson = "{}", UpdatedAt = now
                    },
                    new RequestCaseEntity
                    {
                        Id = "delivery-case-2", ProjectId = project.Id, EntryType = "http-case",
                        Name = "成功", GroupName = "用例", ParentId = "delivery-parent", TagsJson = "[]",
                        RequestSnapshotJson = "{}", UpdatedAt = now
                    }
                ]
            },
            CancellationToken.None));

        var environmentRepository = new ProjectEnvironmentRepository(factory);
        Assert.Null(await environmentRepository.GetByNameAsync(project.Id, "交付环境", CancellationToken.None));
        var requestCases = await new RequestCaseRepository(factory).GetCasesAsync(project.Id, CancellationToken.None);
        Assert.Empty(requestCases);
    }

    [Fact]
    public async Task EnvironmentVariableService_ShouldSwitchActiveEnvironmentBeforeSavingAnotherActiveEnvironment()
    {
        using var factory = new TestSqliteConnectionFactory();
        await factory.InitializeAsync();

        var projectRepository = new ProjectWorkspaceRepository(factory);
        var environmentRepository = new ProjectEnvironmentRepository(factory);
        var projectService = new ProjectWorkspaceService(projectRepository, environmentRepository);
        var environmentService = new EnvironmentVariableService(new EnvironmentVariableRepository(factory), environmentRepository);
        var project = (await projectService.SaveAsync(new ProjectWorkspaceDto
        {
            Name = "环境切换项目"
        }, CancellationToken.None)).Data!;

        var saveResult = await environmentService.SaveEnvironmentAsync(new ProjectEnvironmentDto
        {
            ProjectId = project.Id,
            Name = "测试",
            BaseUrl = "https://test.example.com",
            IsActive = true,
            SortOrder = 2
        }, CancellationToken.None);

        Assert.True(saveResult.IsSuccess);
        var environments = await environmentService.GetEnvironmentsAsync(project.Id, CancellationToken.None);
        Assert.Equal(2, environments.Count);
        var active = Assert.Single(environments, item => item.IsActive);
        Assert.Equal("测试", active.Name);
    }

    [Fact]
    public async Task EnvironmentVariableService_ShouldFillEmptyActiveEnvironmentBaseUrlFromImport()
    {
        using var factory = new TestSqliteConnectionFactory();
        await factory.InitializeAsync();

        var projectRepository = new ProjectWorkspaceRepository(factory);
        var environmentRepository = new ProjectEnvironmentRepository(factory);
        var projectService = new ProjectWorkspaceService(projectRepository, environmentRepository);
        var environmentService = new EnvironmentVariableService(new EnvironmentVariableRepository(factory), environmentRepository);
        var project = (await projectService.SaveAsync(new ProjectWorkspaceDto
        {
            Name = "BaseUrl 填充项目"
        }, CancellationToken.None)).Data!;

        var applied = await environmentService.ApplyImportedBaseUrlAsync(project.Id, "http://localhost:5000", CancellationToken.None);

        Assert.NotNull(applied);
        Assert.Equal("http://localhost:5000", applied!.BaseUrl);
        Assert.True(applied.IsActive);
        var environments = await environmentService.GetEnvironmentsAsync(project.Id, CancellationToken.None);
        Assert.Equal("http://localhost:5000", Assert.Single(environments).BaseUrl);
    }

    [Fact]
    public async Task EnvironmentVariableService_ShouldNotOverwriteConfiguredBaseUrlOnImport()
    {
        using var factory = new TestSqliteConnectionFactory();
        await factory.InitializeAsync();

        var projectRepository = new ProjectWorkspaceRepository(factory);
        var environmentRepository = new ProjectEnvironmentRepository(factory);
        var projectService = new ProjectWorkspaceService(projectRepository, environmentRepository);
        var environmentService = new EnvironmentVariableService(new EnvironmentVariableRepository(factory), environmentRepository);
        var project = (await projectService.SaveAsync(new ProjectWorkspaceDto
        {
            Name = "BaseUrl 保留项目"
        }, CancellationToken.None)).Data!;

        Assert.Null(await environmentService.ApplyImportedBaseUrlAsync(project.Id, string.Empty, CancellationToken.None));
        Assert.Null(await environmentService.ApplyImportedBaseUrlAsync(string.Empty, "http://localhost:5000", CancellationToken.None));

        var saveResult = await environmentService.SaveEnvironmentAsync(new ProjectEnvironmentDto
        {
            ProjectId = project.Id,
            Name = "预发",
            BaseUrl = "https://user-configured.example.com",
            IsActive = true,
            SortOrder = 2
        }, CancellationToken.None);
        Assert.True(saveResult.IsSuccess);

        Assert.Null(await environmentService.ApplyImportedBaseUrlAsync(project.Id, "http://localhost:5000", CancellationToken.None));
        var environments = await environmentService.GetEnvironmentsAsync(project.Id, CancellationToken.None);
        Assert.Equal(2, environments.Count);
        Assert.Equal("https://user-configured.example.com", Assert.Single(environments, item => item.IsActive).BaseUrl);
        Assert.Equal(string.Empty, Assert.Single(environments, item => !item.IsActive).BaseUrl);
    }

    [Fact]
    public async Task RequestCaseService_ShouldPersistAndLoadCaseWithinProject()
    {
        using var factory = new TestSqliteConnectionFactory();
        await factory.InitializeAsync();

        var projectRepository = new ProjectWorkspaceRepository(factory);
        var environmentRepository = new ProjectEnvironmentRepository(factory);
        var projectService = new ProjectWorkspaceService(projectRepository, environmentRepository);
        var serializer = CreateSerializer();
        var caseRepository = new RequestCaseRepository(factory);
        var caseService = new RequestCaseService(caseRepository, serializer);

        var projectA = (await projectService.SaveAsync(new ProjectWorkspaceDto
        {
            Name = "项目 A"
        }, CancellationToken.None)).Data!;
        var projectB = (await projectService.SaveAsync(new ProjectWorkspaceDto
        {
            Name = "项目 B"
        }, CancellationToken.None)).Data!;

        var saveResult = await caseService.SaveAsync(new RequestCaseDto
        {
            ProjectId = projectA.Id,
            EntryType = "quick-request",
            Name = "获取用户详情",
            GroupName = "用户",
            Tags = ["smoke", "demo"],
            Description = "保存当前 GET 请求",
            RequestSnapshot = new RequestSnapshotDto
            {
                Method = "GET",
                Url = "https://api.example.com/users/42"
            },
            UpdatedAt = DateTime.UtcNow
        }, CancellationToken.None);

        Assert.True(saveResult.IsSuccess);

        var projectACases = await caseService.GetCasesAsync(projectA.Id, CancellationToken.None);
        var saved = Assert.Single(projectACases);
        Assert.Equal("quick-request", saved.EntryType);
        Assert.Equal("获取用户详情", saved.Name);
        Assert.Equal("用户", saved.GroupName);
        Assert.Equal("https://api.example.com/users/42", saved.RequestSnapshot.Url);
        Assert.Equal(2, saved.Tags.Count);

        var projectBCases = await caseService.GetCasesAsync(projectB.Id, CancellationToken.None);
        Assert.Empty(projectBCases);
    }

    [Fact]
    public async Task RequestCaseService_ShouldDuplicateWithCopySuffixAndDeleteDuplicate()
    {
        using var factory = new TestSqliteConnectionFactory();
        await factory.InitializeAsync();

        var projectRepository = new ProjectWorkspaceRepository(factory);
        var environmentRepository = new ProjectEnvironmentRepository(factory);
        var projectService = new ProjectWorkspaceService(projectRepository, environmentRepository);
        var project = (await projectService.SaveAsync(new ProjectWorkspaceDto
        {
            Id = "project-1",
            Name = "用例复制项目"
        }, CancellationToken.None)).Data!;
        var serializer = CreateSerializer();
        var caseRepository = new RequestCaseRepository(factory);
        var caseService = new RequestCaseService(caseRepository, serializer);
        var source = (await caseService.SaveAsync(new RequestCaseDto
        {
            ProjectId = project.Id,
            EntryType = "http-case",
            ParentId = "interface-1",
            Name = "成功响应",
            RequestSnapshot = new RequestSnapshotDto
            {
                Method = "POST",
                Url = "/orders",
                BodyMode = BodyModes.RawJson,
                BodyContent = "{\"id\":1}"
            },
            UpdatedAt = DateTime.UtcNow
        }, CancellationToken.None)).Data!;

        var duplicateResult = await caseService.DuplicateAsync(project.Id, source.Id, CancellationToken.None);

        Assert.True(duplicateResult.IsSuccess);
        var duplicate = Assert.IsType<RequestCaseDto>(duplicateResult.Data);
        Assert.Equal("成功响应_copy", duplicate.Name);
        Assert.NotEqual(source.Id, duplicate.Id);
        Assert.Equal(source.ParentId, duplicate.ParentId);

        var deleteResult = await caseService.DeleteAsync(project.Id, duplicate.Id, CancellationToken.None);

        Assert.True(deleteResult.IsSuccess);
        var cases = await caseService.GetCasesAsync(project.Id, CancellationToken.None);
        Assert.Single(cases);
        Assert.Equal(source.Id, cases[0].Id);
    }

    [Fact]
    public async Task RequestCaseService_ShouldReturnSummaryWithoutBodyUntilDetailRequested()
    {
        using var factory = new TestSqliteConnectionFactory();
        await factory.InitializeAsync();

        var projectRepository = new ProjectWorkspaceRepository(factory);
        var environmentRepository = new ProjectEnvironmentRepository(factory);
        var projectService = new ProjectWorkspaceService(projectRepository, environmentRepository);
        var serializer = CreateSerializer();
        var caseRepository = new RequestCaseRepository(factory);
        var caseService = new RequestCaseService(caseRepository, serializer);

        var project = (await projectService.SaveAsync(new ProjectWorkspaceDto
        {
            Name = "详情按需项目"
        }, CancellationToken.None)).Data!;

        var saveResult = await caseService.SaveAsync(new RequestCaseDto
        {
            ProjectId = project.Id,
            EntryType = "http-interface",
            Name = "创建订单",
            GroupName = "接口",
            FolderPath = "订单",
            Description = "创建订单接口",
            RequestSnapshot = new RequestSnapshotDto
            {
                EndpointId = "swagger-import:POST /orders",
                Method = "POST",
                Url = "/orders",
                BodyMode = BodyModes.RawJson,
                BodyContent = "{\"customerId\":1,\"amount\":128}"
            },
            UpdatedAt = DateTime.UtcNow
        }, CancellationToken.None);

        Assert.True(saveResult.IsSuccess);
        Assert.NotNull(saveResult.Data);

        var summary = Assert.Single(await caseService.GetCasesAsync(project.Id, CancellationToken.None));
        Assert.False(summary.HasLoadedDetail);
        Assert.Equal("POST", summary.RequestSnapshot.Method);
        Assert.Equal("/orders", summary.RequestSnapshot.Url);
        Assert.Equal("swagger-import:POST /orders", summary.RequestSnapshot.EndpointId);
        Assert.Equal(string.Empty, summary.RequestSnapshot.BodyContent);

        var detail = await caseService.GetDetailAsync(project.Id, summary.Id, CancellationToken.None);
        Assert.NotNull(detail);
        Assert.True(detail!.HasLoadedDetail);
        Assert.Equal(BodyModes.RawJson, detail.RequestSnapshot.BodyMode);
        Assert.Equal("{\"customerId\":1,\"amount\":128}", detail.RequestSnapshot.BodyContent);
    }

    [Fact]
    public async Task RequestCaseService_SaveRangeAsync_ShouldRejectCasesWithoutProjectOrName()
    {
        using var factory = new TestSqliteConnectionFactory();
        await factory.InitializeAsync();

        var serializer = CreateSerializer();
        var caseRepository = new RequestCaseRepository(factory);
        var caseService = new RequestCaseService(caseRepository, serializer);

        var missingProjectResult = await caseService.SaveRangeAsync(
        [
            new RequestCaseDto
            {
                Name = "缺少项目",
                RequestSnapshot = new RequestSnapshotDto
                {
                    Method = "GET",
                    Url = "/missing-project"
                }
            }
        ], CancellationToken.None);
        var missingNameResult = await caseService.SaveRangeAsync(
        [
            new RequestCaseDto
            {
                ProjectId = "project-1",
                RequestSnapshot = new RequestSnapshotDto
                {
                    Method = "GET",
                    Url = "/missing-name"
                }
            }
        ], CancellationToken.None);

        Assert.False(missingProjectResult.IsSuccess);
        Assert.Contains("请先选择项目", missingProjectResult.Message, StringComparison.Ordinal);
        Assert.False(missingNameResult.IsSuccess);
        Assert.Contains("请输入用例名称", missingNameResult.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RequestHistoryRepository_ShouldProjectHistorySummaryFromSqlite()
    {
        using var factory = new TestSqliteConnectionFactory();
        await factory.InitializeAsync();

        var projectRepository = new ProjectWorkspaceRepository(factory);
        var environmentRepository = new ProjectEnvironmentRepository(factory);
        var projectService = new ProjectWorkspaceService(projectRepository, environmentRepository);
        var serializer = CreateSerializer();
        var requestHistoryRepository = new RequestHistoryRepository(factory);
        var requestHistoryService = new RequestHistoryService(requestHistoryRepository, serializer);

        var project = (await projectService.SaveAsync(new ProjectWorkspaceDto
        {
            Name = "请求历史项目"
        }, CancellationToken.None)).Data!;

        var addResult = await requestHistoryService.AddAsync(project.Id, new RequestSnapshotDto
        {
            Method = "POST",
            Url = "/users"
        }, new ResponseSnapshotDto
        {
            StatusCode = 201,
            DurationMs = 128,
            SizeBytes = 2048,
            ActualRequest = new() { Url = "http://example.test:5180/users?region=east" },
            Content = "{\"id\":1}"
        }, CancellationToken.None);

        Assert.True(addResult.IsSuccess);

        var items = await requestHistoryRepository.GetHistoryAsync(project.Id, 10, CancellationToken.None);
        var item = Assert.Single(items);

        Assert.True(item.HasResponse);
        Assert.Equal(201, item.StatusCode);
        Assert.Equal(128, item.DurationMs);
        Assert.Equal(2048, item.SizeBytes);
        // 摘要投影不携带响应快照原文（单条可达 MB 级，列表场景不使用），详情走单条查询
        Assert.Equal(string.Empty, item.ResponseSnapshotJson);

        foreach (var keyword in new[] { "/users", "EXAMPLE.test:5180", "region=east" })
        {
            var page = await requestHistoryService.GetHistoryPageAsync(project.Id, null, null, CancellationToken.None, keyword);
            Assert.Equal(item.Id, Assert.Single(page.Items).Id);
        }
        var bodySearch = await requestHistoryService.GetHistoryPageAsync(project.Id, null, null, CancellationToken.None, "\"id\":1");
        Assert.Empty(bodySearch.Items);
    }

    [Fact]
    public async Task RequestHistoryRepository_ShouldClearAllHistoryAcrossProjects()
    {
        using var factory = new TestSqliteConnectionFactory();
        await factory.InitializeAsync();

        var projectRepository = new ProjectWorkspaceRepository(factory);
        var environmentRepository = new ProjectEnvironmentRepository(factory);
        var projectService = new ProjectWorkspaceService(projectRepository, environmentRepository);
        var serializer = CreateSerializer();
        var requestHistoryRepository = new RequestHistoryRepository(factory);
        var requestHistoryService = new RequestHistoryService(requestHistoryRepository, serializer);

        var projectA = (await projectService.SaveAsync(new ProjectWorkspaceDto
        {
            Name = "历史项目 A"
        }, CancellationToken.None)).Data!;
        var projectB = (await projectService.SaveAsync(new ProjectWorkspaceDto
        {
            Name = "历史项目 B"
        }, CancellationToken.None)).Data!;

        await requestHistoryService.AddAsync(projectA.Id, new RequestSnapshotDto
        {
            Method = "GET",
            Url = "/a"
        }, null, CancellationToken.None);
        await requestHistoryService.AddAsync(projectB.Id, new RequestSnapshotDto
        {
            Method = "GET",
            Url = "/b"
        }, null, CancellationToken.None);

        await requestHistoryRepository.ClearAllAsync(CancellationToken.None);

        Assert.Empty(await requestHistoryRepository.GetHistoryAsync(projectA.Id, 10, CancellationToken.None));
        Assert.Empty(await requestHistoryRepository.GetHistoryAsync(projectB.Id, 10, CancellationToken.None));
    }

    [Fact]
    public async Task SystemDataRepository_ShouldClearProjectsAndRelatedConfiguration()
    {
        using var factory = new TestSqliteConnectionFactory();
        await factory.InitializeAsync();

        var projectRepository = new ProjectWorkspaceRepository(factory);
        var environmentRepository = new ProjectEnvironmentRepository(factory);
        var projectService = new ProjectWorkspaceService(projectRepository, environmentRepository);
        var serializer = CreateSerializer();
        var caseRepository = new RequestCaseRepository(factory);
        var caseService = new RequestCaseService(caseRepository, serializer);
        var historyRepository = new RequestHistoryRepository(factory);
        var historyService = new RequestHistoryService(historyRepository, serializer);
        var environmentService = new EnvironmentVariableService(new EnvironmentVariableRepository(factory), environmentRepository);
        var systemDataRepository = new SystemDataRepository(factory);

        var project = (await projectService.SaveAsync(new ProjectWorkspaceDto
        {
            Name = "系统数据清空项目"
        }, CancellationToken.None)).Data!;
        var environment = Assert.Single(await environmentService.GetEnvironmentsAsync(project.Id, CancellationToken.None));

        await environmentService.SaveVariableAsync(new EnvironmentVariableDto
        {
            EnvironmentId = environment.Id,
            Key = "token",
            Value = "secret",
            IsEnabled = true
        }, CancellationToken.None);
        await caseService.SaveAsync(new RequestCaseDto
        {
            ProjectId = project.Id,
            EntryType = "quick-request",
            Name = "保存请求",
            RequestSnapshot = new RequestSnapshotDto
            {
                Method = "GET",
                Url = "https://api.example.com/users"
            },
            UpdatedAt = DateTime.UtcNow
        }, CancellationToken.None);
        await historyService.AddAsync(project.Id, new RequestSnapshotDto
        {
            Method = "GET",
            Url = "/users"
        }, null, CancellationToken.None);

        await systemDataRepository.ClearAllAsync(CancellationToken.None);

        Assert.Empty(await projectService.GetProjectsAsync(CancellationToken.None));
        Assert.Empty(await environmentService.GetEnvironmentsAsync(project.Id, CancellationToken.None));
        Assert.Empty(await caseService.GetCasesAsync(project.Id, CancellationToken.None));
        Assert.Empty(await historyRepository.GetHistoryAsync(project.Id, 10, CancellationToken.None));
    }

    [Fact]
    public async Task SystemDataRepository_ShouldClearSingleProjectDataAndKeepProject()
    {
        using var factory = new TestSqliteConnectionFactory();
        await factory.InitializeAsync();

        var projectRepository = new ProjectWorkspaceRepository(factory);
        var environmentRepository = new ProjectEnvironmentRepository(factory);
        var projectService = new ProjectWorkspaceService(projectRepository, environmentRepository);
        var serializer = CreateSerializer();
        var caseRepository = new RequestCaseRepository(factory);
        var caseService = new RequestCaseService(caseRepository, serializer);
        var historyRepository = new RequestHistoryRepository(factory);
        var historyService = new RequestHistoryService(historyRepository, serializer);
        var environmentService = new EnvironmentVariableService(new EnvironmentVariableRepository(factory), environmentRepository);
        var systemDataRepository = new SystemDataRepository(factory);

        var projectA = (await projectService.SaveAsync(new ProjectWorkspaceDto
        {
            Name = "待清空项目"
        }, CancellationToken.None)).Data!;
        var projectB = (await projectService.SaveAsync(new ProjectWorkspaceDto
        {
            Name = "保留数据项目"
        }, CancellationToken.None)).Data!;
        var environmentA = Assert.Single(await environmentService.GetEnvironmentsAsync(projectA.Id, CancellationToken.None));

        await environmentService.SaveVariableAsync(new EnvironmentVariableDto
        {
            EnvironmentId = environmentA.Id,
            Key = "token",
            Value = "secret",
            IsEnabled = true
        }, CancellationToken.None);
        await caseService.SaveAsync(new RequestCaseDto
        {
            ProjectId = projectA.Id,
            EntryType = "quick-request",
            Name = "待清空请求",
            RequestSnapshot = new RequestSnapshotDto
            {
                Method = "GET",
                Url = "/a"
            },
            UpdatedAt = DateTime.UtcNow
        }, CancellationToken.None);
        await caseService.SaveAsync(new RequestCaseDto
        {
            ProjectId = projectB.Id,
            EntryType = "quick-request",
            Name = "保留请求",
            RequestSnapshot = new RequestSnapshotDto
            {
                Method = "GET",
                Url = "/b"
            },
            UpdatedAt = DateTime.UtcNow
        }, CancellationToken.None);
        await historyService.AddAsync(projectA.Id, new RequestSnapshotDto
        {
            Method = "GET",
            Url = "/a"
        }, null, CancellationToken.None);

        var cleared = await systemDataRepository.ClearProjectAsync(projectA.Id, CancellationToken.None);

        Assert.True(cleared);
        Assert.Contains(await projectService.GetProjectsAsync(CancellationToken.None), item => item.Id == projectA.Id);
        Assert.Empty(await caseService.GetCasesAsync(projectA.Id, CancellationToken.None));
        Assert.Empty(await historyRepository.GetHistoryAsync(projectA.Id, 10, CancellationToken.None));
        var resetEnvironment = Assert.Single(await environmentService.GetEnvironmentsAsync(projectA.Id, CancellationToken.None));
        Assert.Equal("开发", resetEnvironment.Name);
        Assert.Empty(await environmentService.GetVariablesAsync(resetEnvironment.Id, CancellationToken.None));
        Assert.Single(await caseService.GetCasesAsync(projectB.Id, CancellationToken.None));
    }

    [Fact]
    public async Task RequestCaseService_ShouldPersistHttpInterfaceHierarchy()
    {
        using var factory = new TestSqliteConnectionFactory();
        await factory.InitializeAsync();

        var projectRepository = new ProjectWorkspaceRepository(factory);
        var environmentRepository = new ProjectEnvironmentRepository(factory);
        var projectService = new ProjectWorkspaceService(projectRepository, environmentRepository);
        var serializer = CreateSerializer();
        var caseRepository = new RequestCaseRepository(factory);
        var caseService = new RequestCaseService(caseRepository, serializer);

        var project = (await projectService.SaveAsync(new ProjectWorkspaceDto
        {
            Name = "接口树项目"
        }, CancellationToken.None)).Data!;

        var interfaceResult = await caseService.SaveAsync(new RequestCaseDto
        {
            ProjectId = project.Id,
            EntryType = "http-interface",
            Name = "获取单个用户信息",
            GroupName = "接口",
            FolderPath = "用户",
            Description = "接口定义",
            RequestSnapshot = new RequestSnapshotDto
            {
                Method = "GET",
                Url = "/users/{id}"
            },
            UpdatedAt = DateTime.UtcNow
        }, CancellationToken.None);

        Assert.True(interfaceResult.IsSuccess);
        Assert.NotNull(interfaceResult.Data);

        var caseResult = await caseService.SaveAsync(new RequestCaseDto
        {
            ProjectId = project.Id,
            EntryType = "http-case",
            ParentId = interfaceResult.Data!.Id,
            Name = "成功",
            GroupName = "用例",
            FolderPath = "用户",
            Description = "成功响应",
            RequestSnapshot = new RequestSnapshotDto
            {
                Method = "GET",
                Url = "/users/{id}"
            },
            UpdatedAt = DateTime.UtcNow
        }, CancellationToken.None);

        Assert.True(caseResult.IsSuccess);

        var cases = await caseService.GetCasesAsync(project.Id, CancellationToken.None);
        var savedInterface = Assert.Single(cases, item => item.EntryType == "http-interface");
        var savedCase = Assert.Single(cases, item => item.EntryType == "http-case");

        Assert.Equal("用户", savedInterface.FolderPath);
        Assert.Equal("/users/{id}", savedInterface.RequestSnapshot.Url);
        Assert.Equal(savedInterface.Id, savedCase.ParentId);
        Assert.Equal("用户", savedCase.FolderPath);
    }

    [Fact]
    public async Task RequestCaseService_ShouldUpdateSavedHttpInterfaceNameById()
    {
        using var factory = new TestSqliteConnectionFactory();
        await factory.InitializeAsync();

        var projectRepository = new ProjectWorkspaceRepository(factory);
        var environmentRepository = new ProjectEnvironmentRepository(factory);
        var projectService = new ProjectWorkspaceService(projectRepository, environmentRepository);
        var serializer = CreateSerializer();
        var caseRepository = new RequestCaseRepository(factory);
        var caseService = new RequestCaseService(caseRepository, serializer);

        var project = (await projectService.SaveAsync(new ProjectWorkspaceDto
        {
            Name = "重命名项目"
        }, CancellationToken.None)).Data!;

        var created = await caseService.SaveAsync(new RequestCaseDto
        {
            ProjectId = project.Id,
            EntryType = "http-interface",
            Name = "获取用户列表",
            GroupName = "接口",
            FolderPath = "用户",
            Description = "初始接口名",
            RequestSnapshot = new RequestSnapshotDto
            {
                Method = "GET",
                Url = "/users"
            },
            UpdatedAt = DateTime.UtcNow
        }, CancellationToken.None);

        Assert.True(created.IsSuccess);
        Assert.NotNull(created.Data);

        var renamed = await caseService.SaveAsync(new RequestCaseDto
        {
            Id = created.Data!.Id,
            ProjectId = project.Id,
            EntryType = "http-interface",
            Name = "查询用户列表",
            GroupName = "接口",
            FolderPath = "用户",
            Description = "更新后的接口名",
            RequestSnapshot = new RequestSnapshotDto
            {
                Method = "GET",
                Url = "/users"
            },
            UpdatedAt = DateTime.UtcNow.AddMinutes(1)
        }, CancellationToken.None);

        Assert.True(renamed.IsSuccess);

        var cases = await caseService.GetCasesAsync(project.Id, CancellationToken.None);
        var savedInterface = Assert.Single(cases);

        Assert.Equal(created.Data.Id, savedInterface.Id);
        Assert.Equal("查询用户列表", savedInterface.Name);
        Assert.Equal("更新后的接口名", savedInterface.Description);
    }

    [Fact]
    public async Task RequestCaseService_ShouldSyncImportedHttpInterfacesByMethodAndPath()
    {
        using var factory = new TestSqliteConnectionFactory();
        await factory.InitializeAsync();

        var projectRepository = new ProjectWorkspaceRepository(factory);
        var environmentRepository = new ProjectEnvironmentRepository(factory);
        var projectService = new ProjectWorkspaceService(projectRepository, environmentRepository);
        var serializer = CreateSerializer();
        var caseRepository = new RequestCaseRepository(factory);
        var caseService = new RequestCaseService(caseRepository, serializer);

        var project = (await projectService.SaveAsync(new ProjectWorkspaceDto
        {
            Name = "导入同步项目"
        }, CancellationToken.None)).Data!;

        await caseService.SyncImportedHttpInterfacesAsync(project.Id,
        [
            new ApiEndpointDto
            {
                GroupName = "用户",
                Name = "查询用户列表",
                Method = "GET",
                Path = "/users"
            },
            new ApiEndpointDto
            {
                GroupName = "订单",
                Name = "创建订单",
                Method = "POST",
                Path = "/orders",
                Description = "从 Swagger 导入"
            }
        ], CancellationToken.None);

        var initialCases = await caseService.GetCasesAsync(project.Id, CancellationToken.None);
        Assert.Equal(2, initialCases.Count);
        var importedUserInterface = Assert.Single(initialCases, item => item.RequestSnapshot.Url == "/users");

        await caseService.SaveAsync(new RequestCaseDto
        {
            ProjectId = project.Id,
            EntryType = "http-case",
            ParentId = importedUserInterface.Id,
            Name = "成功",
            GroupName = "用例",
            FolderPath = "用户",
            RequestSnapshot = new RequestSnapshotDto
            {
                Method = "GET",
                Url = "/users"
            },
            UpdatedAt = DateTime.UtcNow
        }, CancellationToken.None);

        await caseService.SyncImportedHttpInterfacesAsync(project.Id,
        [
            new ApiEndpointDto
            {
                GroupName = "用户中心",
                Name = "获取用户列表",
                Method = "GET",
                Path = "/users",
                Description = "已更新"
            }
        ], CancellationToken.None);

        var syncedCases = await caseService.GetCasesAsync(project.Id, CancellationToken.None);
        var syncedInterface = Assert.Single(syncedCases, item => item.EntryType == "http-interface");

        Assert.Equal(importedUserInterface.Id, syncedInterface.Id);
        Assert.Equal("获取用户列表", syncedInterface.Name);
        // T168：同步导入保留接口已有目录（用户手动移动结果），swagger 分组改名不再搬运接口
        Assert.Equal("用户", syncedInterface.FolderPath);
        Assert.Equal("已更新", syncedInterface.Description);
        Assert.Equal("swagger-import:GET /users", syncedInterface.RequestSnapshot.EndpointId);
        Assert.DoesNotContain(syncedCases, item => item.RequestSnapshot.Url == "/orders");
        var syncedCase = Assert.Single(syncedCases, item => item.EntryType == "http-case");
        Assert.Equal(syncedInterface.Id, syncedCase.ParentId);
    }

    [Fact]
    public async Task EnvironmentVariableService_ShouldReturnEnabledDictionaryForActiveEnvironment()
    {
        using var factory = new TestSqliteConnectionFactory();
        await factory.InitializeAsync();

        var projectRepository = new ProjectWorkspaceRepository(factory);
        var environmentRepository = new ProjectEnvironmentRepository(factory);
        var projectService = new ProjectWorkspaceService(projectRepository, environmentRepository);
        var environmentService = new EnvironmentVariableService(new EnvironmentVariableRepository(factory), environmentRepository);

        var project = (await projectService.SaveAsync(new ProjectWorkspaceDto
        {
            Name = "环境测试"
        }, CancellationToken.None)).Data!;

        var environments = await environmentService.GetEnvironmentsAsync(project.Id, CancellationToken.None);
        var environment = Assert.Single(environments);

        await environmentService.SaveEnvironmentAsync(new ProjectEnvironmentDto
        {
            Id = environment.Id,
            ProjectId = project.Id,
            Name = environment.Name,
            BaseUrl = "https://api.example.com",
            IsActive = true,
            SortOrder = environment.SortOrder
        }, CancellationToken.None);

        await environmentService.SaveVariableAsync(new EnvironmentVariableDto
        {
            EnvironmentId = environment.Id,
            Key = "tenantId",
            Value = "demo",
            IsEnabled = true
        }, CancellationToken.None);

        await environmentService.SaveVariableAsync(new EnvironmentVariableDto
        {
            EnvironmentId = environment.Id,
            Key = "token",
            Value = "secret",
            IsEnabled = false
        }, CancellationToken.None);

        var active = await environmentService.GetActiveDictionaryAsync(environment.Id, CancellationToken.None);

        Assert.Single(active);
        Assert.Equal("demo", active["tenantId"]);
        Assert.False(active.ContainsKey("token"));
    }

    [Fact]
    public async Task EnvironmentConfiguration_ShouldSaveTogetherAndRemoveLastVariable()
    {
        using var factory = new TestSqliteConnectionFactory();
        await factory.InitializeAsync();
        var repository = new ProjectEnvironmentRepository(factory);
        var projects = new ProjectWorkspaceService(new ProjectWorkspaceRepository(factory), repository);
        var service = new EnvironmentVariableService(new EnvironmentVariableRepository(factory), repository);
        var project = (await projects.SaveAsync(new ProjectWorkspaceDto { Name = "配置事务" }, CancellationToken.None)).Data!;
        var original = Assert.Single(await service.GetEnvironmentsAsync(project.Id, CancellationToken.None));
        var draft = new ProjectEnvironmentDto { Id = original.Id, ProjectId = project.Id, Name = original.Name, BaseUrl = "https://saved.example", SortOrder = original.SortOrder };
        var saved = await service.SaveConfigurationAsync(draft, [new EnvironmentVariableDto { Key = "token", Value = "saved", IsEnabled = true }], CancellationToken.None);
        Assert.True(saved.IsSuccess);
        Assert.Equal("saved", (await service.GetActiveDictionaryAsync(original.Id, CancellationToken.None))["token"]);

        var invalid = await service.SaveConfigurationAsync(new ProjectEnvironmentDto { Id = original.Id, ProjectId = project.Id, Name = original.Name, BaseUrl = "https://invalid.example" },
            [new EnvironmentVariableDto { Key = "baseUrl", Value = "invalid" }], CancellationToken.None);
        Assert.False(invalid.IsSuccess);
        Assert.Equal("https://saved.example", (await service.GetEnvironmentsAsync(project.Id, CancellationToken.None)).Single().BaseUrl);
        Assert.Equal("saved", (await service.GetActiveDictionaryAsync(original.Id, CancellationToken.None))["token"]);

        Assert.True((await service.SaveConfigurationAsync(draft, [], CancellationToken.None)).IsSuccess);
        Assert.Empty(await service.GetVariablesAsync(original.Id, CancellationToken.None));
    }

    [Fact]
    public async Task EnvironmentConfigurationRepository_ShouldRollbackAddressWhenVariableInsertFails()
    {
        using var factory = new TestSqliteConnectionFactory();
        await factory.InitializeAsync();
        var repository = new ProjectEnvironmentRepository(factory);
        var projects = new ProjectWorkspaceService(new ProjectWorkspaceRepository(factory), repository);
        var project = (await projects.SaveAsync(new ProjectWorkspaceDto { Name = "事务回滚" }, CancellationToken.None)).Data!;
        var environment = Assert.Single(await repository.GetByProjectAsync(project.Id, CancellationToken.None));
        var previous = environment.BaseUrl;
        environment.BaseUrl = "https://rollback.example";
        var variables = new[]
        {
            new EnvironmentVariableEntity { Id = "duplicate", EnvironmentId = environment.Id, Key = "a", Value = "1" },
            new EnvironmentVariableEntity { Id = "duplicate", EnvironmentId = environment.Id, Key = "b", Value = "2" }
        };
        await Assert.ThrowsAnyAsync<Exception>(() => repository.UpsertConfigurationAsync(environment, variables, CancellationToken.None));
        Assert.Equal(previous, (await repository.GetByIdAsync(environment.Id, CancellationToken.None))!.BaseUrl);
        Assert.Empty(await new EnvironmentVariableRepository(factory).GetByEnvironmentAsync(environment.Id, CancellationToken.None));
    }

    [Fact]
    public async Task EnvironmentVariableService_ShouldTrimTrailingSlashWhenSavingBaseUrl()
    {
        using var factory = new TestSqliteConnectionFactory();
        await factory.InitializeAsync();

        var projectRepository = new ProjectWorkspaceRepository(factory);
        var environmentRepository = new ProjectEnvironmentRepository(factory);
        var projectService = new ProjectWorkspaceService(projectRepository, environmentRepository);
        var environmentService = new EnvironmentVariableService(new EnvironmentVariableRepository(factory), environmentRepository);

        var project = (await projectService.SaveAsync(new ProjectWorkspaceDto
        {
            Name = "BaseUrl 规整测试"
        }, CancellationToken.None)).Data!;

        var environment = Assert.Single(await environmentService.GetEnvironmentsAsync(project.Id, CancellationToken.None));

        var saved = (await environmentService.SaveEnvironmentAsync(new ProjectEnvironmentDto
        {
            Id = environment.Id,
            ProjectId = project.Id,
            Name = environment.Name,
            BaseUrl = " http://localhost:5172/ ",
            IsActive = true,
            SortOrder = environment.SortOrder
        }, CancellationToken.None)).Data!;

        Assert.Equal("http://localhost:5172", saved.BaseUrl);

        var reloaded = Assert.Single(await environmentService.GetEnvironmentsAsync(project.Id, CancellationToken.None));
        Assert.Equal("http://localhost:5172", reloaded.BaseUrl);
    }

    [Fact]
    public async Task EnvironmentVariableService_ShouldBatchSaveVariablesForEnvironment()
    {
        using var factory = new TestSqliteConnectionFactory();
        await factory.InitializeAsync();

        var projectRepository = new ProjectWorkspaceRepository(factory);
        var environmentRepository = new ProjectEnvironmentRepository(factory);
        var projectService = new ProjectWorkspaceService(projectRepository, environmentRepository);
        var environmentService = new EnvironmentVariableService(new EnvironmentVariableRepository(factory), environmentRepository);

        var project = (await projectService.SaveAsync(new ProjectWorkspaceDto
        {
            Name = "批量环境变量测试"
        }, CancellationToken.None)).Data!;

        var environment = Assert.Single(await environmentService.GetEnvironmentsAsync(project.Id, CancellationToken.None));
        var saveResult = await environmentService.SaveVariablesAsync(
            environment,
            [
                new EnvironmentVariableDto
                {
                    EnvironmentId = environment.Id,
                    Key = "tenantId",
                    Value = "demo",
                    IsEnabled = true
                },
                new EnvironmentVariableDto
                {
                    EnvironmentId = environment.Id,
                    Key = "region",
                    Value = "cn",
                    IsEnabled = true
                }
            ],
            CancellationToken.None);

        Assert.True(saveResult.IsSuccess);
        Assert.NotNull(saveResult.Data);
        Assert.Equal(2, saveResult.Data!.Count);

        var reloaded = await environmentService.GetVariablesAsync(environment.Id, CancellationToken.None);
        Assert.Equal(2, reloaded.Count);
        Assert.Contains(reloaded, item => item.Key == "tenantId" && item.Value == "demo");
        Assert.Contains(reloaded, item => item.Key == "region" && item.Value == "cn");
    }

}
