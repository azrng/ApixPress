using System.Windows.Input;
using ApixPress.App.Data.Context;
using ApixPress.App.Models.DTOs;
using ApixPress.App.Repositories.Implementations;
using ApixPress.App.Services.Implementations;
using ApixPress.App.ViewModels;
using Azrng.Core.Json;
using Microsoft.Extensions.Options;

namespace ApixPress.App.Tests.Services;

/// <summary>T168：接口树拖拽移动/重排、导入保留手动目录、树按 sort_order 排序。</summary>
public sealed class RequestCaseServiceMoveTests
{
    [Fact]
    public async Task MoveInterfaceAsync_ShouldMoveInterfaceAndItsCasesToFolder()
    {
        using var factory = CreateFactory();
        var projectId = await CreateProjectAsync(factory);
        var service = CreateService(factory);

        var interfaceResult = await service.SaveAsync(NewInterface(projectId, "登录"), CancellationToken.None);
        Assert.True(interfaceResult.IsSuccess);
        var interfaceId = interfaceResult.Data!.Id;
        var caseResult = await service.SaveAsync(new RequestCaseDto
        {
            ProjectId = projectId,
            EntryType = ProjectTabRequestEntryTypes.HttpCase,
            Name = "默认用例",
            ParentId = interfaceId,
            RequestSnapshot = new RequestSnapshotDto()
        }, CancellationToken.None);
        Assert.True(caseResult.IsSuccess);

        var move = await service.MoveInterfaceAsync(projectId, interfaceId, "用户模块", null, false, CancellationToken.None);
        Assert.True(move.IsSuccess, move.Message);

        var cases = await service.GetCaseDetailsAsync(projectId, CancellationToken.None);
        var moved = cases.Single(item => item.Id == interfaceId);
        Assert.Equal("用户模块", moved.FolderPath);
        Assert.True(moved.SortOrder > 0);
        // 用例随接口一起进入目标目录
        Assert.Equal("用户模块", cases.Single(item => item.Id == caseResult.Data!.Id).FolderPath);
    }

    [Fact]
    public async Task MoveInterfaceAsync_ShouldReorderWithinSameFolder()
    {
        using var factory = CreateFactory();
        var projectId = await CreateProjectAsync(factory);
        var service = CreateService(factory);

        var a = await service.SaveAsync(NewInterface(projectId, "a接口"), CancellationToken.None);
        var b = await service.SaveAsync(NewInterface(projectId, "b接口"), CancellationToken.None);
        var c = await service.SaveAsync(NewInterface(projectId, "c接口"), CancellationToken.None);

        // a 拖到 c 之后 → 顺序应为 b, c, a
        var move = await service.MoveInterfaceAsync(
            projectId, a.Data!.Id, string.Empty, c.Data!.Id, insertAfter: true, CancellationToken.None);
        Assert.True(move.IsSuccess, move.Message);

        var treeRoot = ProjectWorkspaceTreeBuilder.BuildInterfaceRoot(
            (await service.GetCasesAsync(projectId, CancellationToken.None))
                .Select(item => new RequestCaseItemViewModel { Id = item.Id, Name = item.Name, SourceCase = item }),
            CreateCommands());

        Assert.Equal(["b接口", "c接口", "a接口"], treeRoot.Children.Select(child => child.Title));
        // b、c 未被手工拖动过：保持未排序态（0），只有参与重排的接口写入序号
        var stored = await service.GetCaseDetailsAsync(projectId, CancellationToken.None);
        Assert.Equal(3, stored.Single(item => item.Id == a.Data.Id).SortOrder);
    }

    [Fact]
    public async Task MoveInterfaceAsync_ShouldReorderAcrossTruncatedImportedFolders()
    {
        using var factory = CreateFactory();
        var projectId = await CreateProjectAsync(factory);
        var service = CreateService(factory);

        var moving = await service.SaveAsync(NewInterface(projectId, "移动接口"), CancellationToken.None);
        var first = await service.SaveAsync(NewInterface(projectId, "第一项", "api/v1/deep"), CancellationToken.None);
        var anchor = await service.SaveAsync(NewInterface(projectId, "锚点", "api/v1/other"), CancellationToken.None);
        Assert.True(moving.IsSuccess);
        Assert.True(first.IsSuccess);
        Assert.True(anchor.IsSuccess);

        var move = await service.MoveInterfaceAsync(
            projectId, moving.Data!.Id, "api/v1", anchor.Data!.Id, insertAfter: false, CancellationToken.None);

        Assert.True(move.IsSuccess, move.Message);
        var cases = await service.GetCaseDetailsAsync(projectId, CancellationToken.None);
        Assert.Equal("api/v1", cases.Single(item => item.Id == moving.Data.Id).FolderPath);
        Assert.Equal("api/v1/other", cases.Single(item => item.Id == anchor.Data.Id).FolderPath);
        Assert.Equal(2, cases.Single(item => item.Id == moving.Data!.Id).SortOrder);
        Assert.Equal(1, cases.Single(item => item.Id == first.Data!.Id).SortOrder);
        Assert.Equal(3, cases.Single(item => item.Id == anchor.Data!.Id).SortOrder);
    }

    [Fact]
    public async Task MoveInterfaceAsync_ShouldPreserveChildCaseUpdatedAt()
    {
        using var factory = CreateFactory();
        var projectId = await CreateProjectAsync(factory);
        var service = CreateService(factory);

        var interfaceResult = await service.SaveAsync(NewInterface(projectId, "接口"), CancellationToken.None);
        var caseResult = await service.SaveAsync(new RequestCaseDto
        {
            ProjectId = projectId,
            EntryType = ProjectTabRequestEntryTypes.HttpCase,
            Name = "最近编辑的用例",
            ParentId = interfaceResult.Data!.Id,
            UpdatedAt = new DateTime(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc),
            RequestSnapshot = new RequestSnapshotDto()
        }, CancellationToken.None);
        var originalUpdatedAt = caseResult.Data!.UpdatedAt;

        var move = await service.MoveInterfaceAsync(
            projectId, interfaceResult.Data.Id, "目标目录", null, false, CancellationToken.None);

        Assert.True(move.IsSuccess, move.Message);
        var movedCase = (await service.GetCaseDetailsAsync(projectId, CancellationToken.None))
            .Single(item => item.Id == caseResult.Data.Id);
        Assert.Equal("目标目录", movedCase.FolderPath);
        Assert.Equal(originalUpdatedAt, movedCase.UpdatedAt);
    }

    [Fact]
    public async Task MoveInterfaceAsync_ShouldRejectSameNameInTargetFolder()
    {
        using var factory = CreateFactory();
        var projectId = await CreateProjectAsync(factory);
        var service = CreateService(factory);

        await service.CreateFolderAsync(projectId, string.Empty, "目标", CancellationToken.None);
        await service.SaveAsync(NewInterface(projectId, "重名", folderPath: "目标"), CancellationToken.None);
        await service.SaveAsync(NewInterface(projectId, "重名", folderPath: "来源"), CancellationToken.None);
        var source = (await service.GetCasesAsync(projectId, CancellationToken.None))
            .Single(item => item.FolderPath == "来源");

        var move = await service.MoveInterfaceAsync(projectId, source.Id, "目标", null, false, CancellationToken.None);

        Assert.False(move.IsSuccess);
        Assert.Equal("request_case_unique_conflict", move.Code);
        // 失败后接口仍在原目录
        var after = await service.GetCasesAsync(projectId, CancellationToken.None);
        Assert.Equal("来源", after.Single(item => item.Id == source.Id).FolderPath);
    }

    [Fact]
    public async Task MoveInterfaceAsync_ShouldRejectFolderAndDepthBeyondTwo()
    {
        using var factory = CreateFactory();
        var projectId = await CreateProjectAsync(factory);
        var service = CreateService(factory);

        var folder = await service.CreateFolderAsync(projectId, string.Empty, "目录", CancellationToken.None);
        // 目录不能被移动
        var moveFolder = await service.MoveInterfaceAsync(projectId, folder.Data!.Id, string.Empty, null, false, CancellationToken.None);
        Assert.False(moveFolder.IsSuccess);
        Assert.Equal("request_case_move_invalid_target", moveFolder.Code);

        var interfaceResult = await service.SaveAsync(NewInterface(projectId, "接口"), CancellationToken.None);
        // 目标目录超过两级
        var moveDeep = await service.MoveInterfaceAsync(projectId, interfaceResult.Data!.Id, "a/b/c", null, false, CancellationToken.None);
        Assert.False(moveDeep.IsSuccess);
        Assert.Equal("request_case_folder_depth_exceeded", moveDeep.Code);
    }

    [Fact]
    public async Task MoveFolderAsync_ShouldMoveNestedFolderAndUpdateInterfacePaths()
    {
        using var factory = CreateFactory();
        var projectId = await CreateProjectAsync(factory);
        var service = CreateService(factory);
        await service.CreateFolderAsync(projectId, string.Empty, "A", CancellationToken.None);
        await service.CreateFolderAsync(projectId, string.Empty, "B", CancellationToken.None);
        var child = await service.CreateFolderAsync(projectId, "A", "Child", CancellationToken.None);
        var endpoint = await service.SaveAsync(NewInterface(projectId, "接口", "A/Child"), CancellationToken.None);
        var savedCase = await service.SaveAsync(new RequestCaseDto
        {
            ProjectId = projectId,
            EntryType = ProjectTabRequestEntryTypes.HttpCase,
            Name = "用例",
            ParentId = endpoint.Data!.Id,
            FolderPath = "A/Child",
            RequestSnapshot = new RequestSnapshotDto()
        }, CancellationToken.None);

        var move = await service.MoveFolderAsync(
            projectId, child.Data!.Id, "B", null, insertAfter: false, CancellationToken.None);

        Assert.True(move.IsSuccess, move.Message);
        var cases = await service.GetCaseDetailsAsync(projectId, CancellationToken.None);
        Assert.Equal("B", cases.Single(item => item.Id == child.Data.Id).FolderPath);
        Assert.Equal("B/Child", cases.Single(item => item.Id == endpoint.Data.Id).FolderPath);
        Assert.Equal("B/Child", cases.Single(item => item.Id == savedCase.Data!.Id).FolderPath);
    }

    [Fact]
    public async Task GetFolderMoveScopeAsync_ShouldReturnOnlySourceSubtreeAndTargetSiblings()
    {
        using var factory = CreateFactory();
        var projectId = await CreateProjectAsync(factory);
        var service = CreateService(factory);
        var repository = new RequestCaseRepository(factory);
        var source = await service.CreateFolderAsync(projectId, string.Empty, "A%_", CancellationToken.None);
        var child = await service.CreateFolderAsync(projectId, "A%_", "Child", CancellationToken.None);
        var endpoint = await service.SaveAsync(NewInterface(projectId, "源接口", "A%_"), CancellationToken.None);
        var target = await service.CreateFolderAsync(projectId, string.Empty, "Target", CancellationToken.None);
        var sibling = await service.CreateFolderAsync(projectId, "Target", "Sibling", CancellationToken.None);
        var unrelated = await service.CreateFolderAsync(projectId, string.Empty, "AxxY", CancellationToken.None);
        await service.CreateFolderAsync(projectId, "AxxY", "UnrelatedChild", CancellationToken.None);

        var scope = await repository.GetFolderMoveScopeAsync(
            projectId, source.Data!.Id, "A%_", "Target", CancellationToken.None);

        var ids = scope.Select(item => item.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Contains(source.Data.Id, ids);
        Assert.Contains(child.Data!.Id, ids);
        Assert.Contains(endpoint.Data!.Id, ids);
        Assert.Contains(sibling.Data!.Id, ids);
        Assert.Equal(4, scope.Count);
        Assert.DoesNotContain(scope, item => item.Id == unrelated.Data!.Id);
        Assert.DoesNotContain(scope, item => item.Name == "UnrelatedChild");
    }

    [Fact]
    public async Task MoveFolderAsync_ShouldRejectMovingSubtreeBeyondMaximumDepth()
    {
        using var factory = CreateFactory();
        var projectId = await CreateProjectAsync(factory);
        var service = CreateService(factory);
        var target = await service.CreateFolderAsync(projectId, string.Empty, "Target", CancellationToken.None);
        var moving = await service.CreateFolderAsync(projectId, string.Empty, "Moving", CancellationToken.None);
        await service.CreateFolderAsync(projectId, "Moving", "Child", CancellationToken.None);
        await service.CreateFolderAsync(projectId, "Target", "Nested", CancellationToken.None);

        var move = await service.MoveFolderAsync(
            projectId, moving.Data!.Id, "Target/Nested", null, insertAfter: false, CancellationToken.None);

        Assert.False(move.IsSuccess);
        Assert.Equal("request_case_folder_depth_exceeded", move.Code);
    }

    [Fact]
    public async Task MoveFolderAsync_ShouldRejectMovingIntoItsOwnSubtree()
    {
        using var factory = CreateFactory();
        var projectId = await CreateProjectAsync(factory);
        var service = CreateService(factory);
        var parent = await service.CreateFolderAsync(projectId, string.Empty, "Parent", CancellationToken.None);
        var child = await service.CreateFolderAsync(projectId, "Parent", "Child", CancellationToken.None);

        var move = await service.MoveFolderAsync(
            projectId, parent.Data!.Id, "Parent/Child", null, insertAfter: false, CancellationToken.None);

        Assert.False(move.IsSuccess);
        Assert.Equal("request_case_folder_move_cycle", move.Code);
    }

    [Fact]
    public async Task SyncImported_ShouldKeepUserMovedFolderAndSortOrder()
    {
        using var factory = CreateFactory();
        var projectId = await CreateProjectAsync(factory);
        var service = CreateService(factory);

        var endpoint = new ApiEndpointDto
        {
            Name = "查询用户",
            Method = "GET",
            Path = "/users",
            GroupName = "用户控制器"
        };
        var first = Assert.Single((await service.SyncImportedHttpInterfacesAsync(projectId, [endpoint], CancellationToken.None)).UpsertedCases);
        Assert.Equal("用户控制器", first.FolderPath);

        // 用户手工把接口移到"手动分组"
        var move = await service.MoveInterfaceAsync(projectId, first.Id, "手动分组", null, false, CancellationToken.None);
        Assert.True(move.IsSuccess, move.Message);

        // swagger 再次同步（分组没变也不应把接口拉回 GroupName 目录，序号保留）
        var second = Assert.Single((await service.SyncImportedHttpInterfacesAsync(projectId, [endpoint], CancellationToken.None)).UpsertedCases);
        Assert.Equal(first.Id, second.Id);
        Assert.Equal("手动分组", second.FolderPath);
        Assert.Equal(1, second.SortOrder);
    }

    private static WorkspaceTreeItemCommands CreateCommands() =>
        new(new FakeCommand(), new FakeCommand(), new FakeCommand(), new FakeCommand(), new FakeCommand());

    private static RequestCaseDto NewInterface(string projectId, string name, string folderPath = "") => new()
    {
        ProjectId = projectId,
        EntryType = ProjectTabRequestEntryTypes.HttpInterface,
        Name = name,
        GroupName = "接口",
        FolderPath = folderPath,
        RequestSnapshot = new RequestSnapshotDto()
    };

    private static TestSqliteConnectionFactory CreateFactory()
    {
        var factory = new TestSqliteConnectionFactory();
        new DatabaseInitializer(factory).Initialize();
        return factory;
    }

    private static RequestCaseService CreateService(TestSqliteConnectionFactory factory)
    {
        var serializer = new SysTextJsonSerializer(Options.Create(new DefaultJsonSerializerOptions()));
        return new RequestCaseService(new RequestCaseRepository(factory), serializer);
    }

    private static async Task<string> CreateProjectAsync(TestSqliteConnectionFactory factory)
    {
        var service = new ProjectWorkspaceService(new ProjectWorkspaceRepository(factory), new ProjectEnvironmentRepository(factory));
        var result = await service.SaveAsync(new ProjectWorkspaceDto { Name = $"移动测试项目-{Guid.NewGuid():N}" }, CancellationToken.None);
        Assert.True(result.IsSuccess);
        return result.Data!.Id;
    }

    private sealed class FakeCommand : ICommand
    {
        public event EventHandler? CanExecuteChanged
        {
            add { }
            remove { }
        }

        public bool CanExecute(object? parameter) => true;

        public void Execute(object? parameter)
        {
        }
    }
}
