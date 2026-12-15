using ApixPress.App.Models.DTOs;
using ApixPress.App.Models.Entities;
using ApixPress.App.Services.Implementations;
using ApixPress.App.ViewModels;
using CommunityToolkit.Mvvm.Messaging;
using static ApixPress.App.Tests.ViewModels.ViewModelSharedTestDoubles;

namespace ApixPress.App.Tests.Repositories;

public sealed partial class WorkspacePersistenceTests
{
    [Fact]
    public async Task SkipImport_ShouldAbortIfAnotherWriterHasAlreadyInsertedTheEndpoint()
    {
        using var data = new PackageWorkspace();
        await data.InitializeAsync();
        var first = await data.Service.ImportPackageAsync(data.TargetId, data.Path, default);
        Assert.True(first.IsSuccess, first.Message);
        var existing = Assert.Single(await data.Documents.GetEndpointDetailsByProjectIdAsync(data.TargetId, default));
        var document = new ApiDocumentEntity { Id = "later-import", ProjectId = data.TargetId };
        var incoming = new ApiEndpointEntity
        {
            Id = "conflict", DocumentId = document.Id, Method = existing.Method, Path = existing.Path
        };
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            data.Documents.SaveDocumentGraphAsync(document, [incoming], [], default, requireNewEndpoints: true));
        Assert.Contains("重新预览", error.Message);
        Assert.Equal(first.Data!.Id, Assert.Single(await data.Documents.GetDocumentsAsync(data.TargetId, default)).Id);
        Assert.Equal(existing.Id, Assert.Single(await data.Documents.GetEndpointDetailsByProjectIdAsync(data.TargetId, default)).Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SkipImport_ShouldPreserveExistingPackageInterfaceAndCasesAndImportOnlyNewBranch(bool reparentCase)
    {
        using var data = new PackageWorkspace();
        await data.InitializeAsync();
        var initial = await data.Service.ImportPackageAsync(data.TargetId, data.Path, default);
        Assert.True(initial.IsSuccess, initial.Message);
        var before = await data.Cases.GetCaseDetailsAsync(data.TargetId, default);
        var package = await data.ReadPackageAsync();
        var interfaces = package["Interfaces"]!.AsArray();
        var cases = package["TestCases"]!.AsArray();
        interfaces[0]!["Name"] = "不能覆盖原接口";
        cases[0]!["Name"] = "不能覆盖原用例";
        var newParent = interfaces[0]!.DeepClone();
        newParent["Id"] = "new-parent";
        newParent["Name"] = "新接口";
        newParent["RequestSnapshot"]!["Url"] = "/new";
        interfaces.Add(newParent);
        var newChild = cases[0]!.DeepClone();
        newChild["Id"] = "new-child";
        newChild["Name"] = "新用例";
        newChild["ParentId"] = "new-parent";
        newChild["RequestSnapshot"]!["Url"] = "/new";
        cases.Add(newChild);
        if (reparentCase)
        {
            cases[0]!["ParentId"] = "new-parent";
        }
        await File.WriteAllTextAsync(data.Path, package.ToJsonString());

        using var import = CreateSkippingImport(data, new ApiWorkspaceService(data.Documents));
        await import.ImportProjectDataPackageFileCommand.ExecuteAsync(null);
        await WaitForSkipAsync(import);
        await import.LoadImportedDocumentsAsync();
        var after = await data.Cases.GetCaseDetailsAsync(data.TargetId, default);
        Assert.Equal(4, after.Count);
        foreach (var original in before)
        {
            var saved = Assert.Single(after, item => item.Id == original.Id);
            Assert.Equal(original.Name, saved.Name);
            Assert.Equal(original.ParentId, saved.ParentId);
            Assert.Equal(original.UpdatedAt, saved.UpdatedAt);
        }

        var parent = Assert.Single(after, item => item.Name == "新接口");
        Assert.Equal(parent.Id, Assert.Single(after, item => item.Name == "新用例").ParentId);
        var documents = await data.Documents.GetDocumentsAsync(data.TargetId, default);
        Assert.Equal(2, documents.Count);
        Assert.Contains(documents, item => item.Id == initial.Data!.Id);

        await import.ImportProjectDataPackageFileCommand.ExecuteAsync(null);
        await WaitForSkipAsync(import);
        Assert.Contains("跳过", import.ImportDataStatusText);
        Assert.Equal(documents.Select(item => item.Id).Order(),
            (await data.Documents.GetDocumentsAsync(data.TargetId, default)).Select(item => item.Id).Order());
    }

    [Theory]
    [InlineData("file")]
    [InlineData("url")]
    [InlineData("postman")]
    public async Task SkipImport_ShouldKeepPersistedEndpointAndParametersAfterRefresh(string source)
    {
        using var data = new PackageWorkspace();
        await data.InitializeAsync();
        const string original = """
            {"openapi":"3.0.0","info":{"title":"旧文档","version":"1"},"paths":{"/orders":{
                "get":{"summary":"旧接口","parameters":[{"name":"old","in":"query","schema":{"type":"string"}}],"responses":{}}
            }}}
            """;
        const string openApi = """
            {"openapi":"3.0.0","info":{"title":"新文档","version":"1"},"servers":[{"url":"https://example.test"}],
            "paths":{"/orders":{
                "get":{"summary":"不可覆盖","parameters":[{"name":"wrong","in":"query","schema":{"type":"string"}}],"responses":{}},
                "post":{"summary":"新接口","parameters":[{"name":"added","in":"query","schema":{"type":"string"}}],"responses":{}}
            }}}
            """;
        const string postman = """
            {"info":{"name":"新文档","schema":"https://schema.getpostman.com/json/collection/v2.1.0/collection.json"},
            "variable":[{"key":"baseUrl","value":"https://example.test"}],
            "item":[
                {"name":"不可覆盖","request":{"method":"GET","url":"{{baseUrl}}/orders?wrong=1"}},
                {"name":"新接口","request":{"method":"POST","url":"{{baseUrl}}/orders?added=2"}}
            ]}
            """;
        var json = source == "postman" ? postman : openApi;
        var api = new ApiWorkspaceService(data.Documents, (_, _) => Task.FromResult(json));
        var path = data.Path + ".json";
        try
        {
            await File.WriteAllTextAsync(path, original);
            var first = await api.ImportFromFileAsync(data.TargetId, path, default);
            Assert.True(first.IsSuccess, first.Message);
            var endpoint = Assert.Single(await api.GetProjectEndpointsAsync(data.TargetId, default));
            var appliedUrls = new List<string>();
            using var import = CreateSkippingImport(data, api, appliedUrls);
            await import.LoadImportedDocumentsAsync();
            await File.WriteAllTextAsync(path, json);
            import.SelectedImportFilePath = path;
            import.ImportUrl = "https://example.test/openapi.json";
            var command = source == "url" ? import.ImportSwaggerUrlCommand : import.ImportSwaggerFileCommand;
            for (var attempt = 0; attempt < 2; attempt++)
            {
                await command.ExecuteAsync(null);
                await WaitForSkipAsync(import);
                if (attempt == 1)
                {
                    Assert.Contains("跳过", import.ImportDataStatusText);
                }

                await import.LoadImportedDocumentsAsync();
                var endpoints = await api.GetProjectEndpointsAsync(data.TargetId, default);
                var old = Assert.Single(endpoints, item => item.Method == "GET");
                Assert.Equal(endpoint.Id, old.Id);
                Assert.Equal("old", Assert.Single(old.Parameters).Name);
                var added = Assert.Single(endpoints, item => item.Method == "POST");
                Assert.Equal("added", Assert.Single(added.Parameters).Name);
                Assert.Equal(2, import.ImportedApiDocuments.Count);
                var saved = await data.Cases.GetCasesAsync(data.TargetId, default);
                Assert.Equal("旧接口", Assert.Single(saved, item => item.RequestSnapshot.Method == "GET").Name);
            }

            Assert.Single(appliedUrls);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static ProjectImportViewModel CreateSkippingImport(PackageWorkspace data, ApiWorkspaceService api,
        List<string>? appliedUrls = null)
    {
        var dialog = new FakeDialogService
        {
            OnShow = request => Assert.IsType<ImportOverwriteConfirmDialogViewModel>(request.DataContext)
                .Import.ChooseSkipSameNameInterfacesCommand.Execute(null)
        };
        return new ProjectImportViewModel(data.TargetId, api,
            new FakeFilePickerService { PickProjectDataPackageFileResult = data.Path },
            new FakeAppNotificationService(), data.Service, () => new ProjectWorkspaceItemViewModel { Id = data.TargetId },
            (endpoints, preserved) => data.Cases.SyncImportedHttpInterfacesAsync(data.TargetId, endpoints, default, preserved),
            () => Task.CompletedTask, url =>
            {
                appliedUrls?.Add(url);
                return Task.FromResult(true);
            }, new WeakReferenceMessenger(), dialog);
    }

    private static async Task WaitForSkipAsync(ProjectImportViewModel import)
    {
        // 覆盖确认弹窗与初次预览命令分开执行，等确认操作结束后再查库。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (import.HasPendingImportPreview || import.IsImportDataBusy)
        {
            await Task.Delay(10, timeout.Token);
        }

        Assert.False(import.ShowImportStatusError, import.ImportDataStatusText);
    }
}
