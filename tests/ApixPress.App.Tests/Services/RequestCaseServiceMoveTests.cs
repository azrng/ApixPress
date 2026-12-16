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
