using ApixPress.App.Helpers;
using ApixPress.App.Models.DTOs;
using ApixPress.App.Repositories.Implementations;
using ApixPress.App.Services.Implementations;
using ApixPress.App.ViewModels;

namespace ApixPress.App.Tests.Repositories;

public sealed partial class WorkspacePersistenceTests
{
    [Fact]
    public async Task SwaggerParameterDescriptions_ShouldRoundTripAndPreserveLocalChangesOnRepeatedSync()
    {
        using var factory = new TestSqliteConnectionFactory();
        await factory.InitializeAsync();
        var projects = new ProjectWorkspaceService(new ProjectWorkspaceRepository(factory), new ProjectEnvironmentRepository(factory));
        var token = CancellationToken.None;
        var project = (await projects.SaveAsync(new ProjectWorkspaceDto { Name = "参数说明" }, token)).Data!;
        var api = new ApiWorkspaceService(new ApiDocumentRepository(factory));
        var cases = new RequestCaseService(new RequestCaseRepository(factory), CreateSerializer());
        var path = Path.Combine(Path.GetTempPath(), $"swagger-{Guid.NewGuid():N}.json");
        try
        {
            async Task<RequestCaseDto> ImportAsync(string version, string optionalDescription)
            {
                const string template = """
                    {
                      "openapi":"3.0.1", "info":{"title":"参数说明"},
                      "components":{"parameters":{"page":{"in":"query","name":"page","description":"页码@版本","schema":{"default":1}}}},
                      "paths":{"/users/{id}":{
                        "parameters":[{"name":"id","in":"path","description":"用户编号@版本","required":true}],
                        "get":{"summary":"查询用户","parameters":[
                          {"$ref":"#/components/parameters/page"},
                          {"name":"id","in":"query","description":"筛选条件@版本"},
                          {"name":"id","in":"header","description":"标识@版本"},
                          {"name":"extra","in":"query","description":"@附加说明"}
                        ]}
                      }}
                    }
                    """;
                await File.WriteAllTextAsync(path, template.Replace("@版本", version).Replace("@附加说明", optionalDescription), token);
                var imported = await api.ImportFromFileAsync(project.Id, path, token);
                Assert.True(imported.IsSuccess, imported.Message);
                var endpoints = await api.GetProjectEndpointsAsync(project.Id, token);
                var sync = await cases.SyncImportedHttpInterfacesAsync(project.Id, endpoints, token);
                var id = Assert.Single(sync.UpsertedCases).Id;
                return (await cases.GetDetailAsync(project.Id, id, token))!;
            }

            var first = await ImportAsync("一", "附加条件");
            using var tab = new RequestWorkspaceTabViewModel();
            tab.ApplySavedRequest(first);
            var config = tab.ConfigTab;
            Assert.Equal("用户编号一", Assert.Single(config.PathParameters).Description);
            Assert.Equal("标识一", Assert.Single(config.Headers).Description);
            var page = Assert.Single(config.QueryParameters, x => x.Name == "page");
            Assert.Equal("页码一", page.Description);
            Assert.Equal("1", page.Value);
            Assert.False(tab.HasUnsavedChanges);
            config.QueryParameters.Single(x => x.Name == "id").Description = "我的筛选备注";
            config.Headers[0].Description = "";
            Assert.True(tab.HasUnsavedChanges);
            var saved = await cases.SaveAsync(new RequestCaseDto
            {
                ProjectId = project.Id, EntryType = first.EntryType, Id = first.Id, Name = first.Name,
                FolderPath = first.FolderPath, ParentId = first.ParentId, RequestSnapshot = tab.BuildSnapshot()
            }, token);
            Assert.True(saved.IsSuccess, saved.Message);
            var copy = (await cases.DuplicateAsync(project.Id, first.Id, token)).Data!;
            Assert.Empty(copy.RequestSnapshot.EndpointId);
            Assert.Equal("我的筛选备注", copy.RequestSnapshot.QueryParameters.Single(x => x.Name == "id").Description);

            var second = await ImportAsync("二", "");
            Assert.Equal(first.Id, second.Id);
            Assert.Equal("附加条件", second.RequestSnapshot.QueryParameters.Single(x => x.Name == "extra").Description);
            var third = await ImportAsync("三", "新的附加条件");
            tab.ApplySavedRequest(third);
            Assert.Equal("用户编号三", config.PathParameters[0].Description);
            Assert.Equal("页码三", config.QueryParameters.Single(x => x.Name == "page").Description);
            Assert.Equal("新的附加条件", config.QueryParameters.Single(x => x.Name == "extra").Description);
            Assert.Equal("我的筛选备注", config.QueryParameters.Single(x => x.Name == "id").Description);
            Assert.Empty(config.Headers[0].Description);
            Assert.False(tab.HasUnsavedChanges);
            Assert.Equal("用户编号一", (await cases.GetDetailAsync(project.Id, copy.Id, token))!.RequestSnapshot.PathParameters[0].Description);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task ParameterDescriptions_ShouldFillLegacyRowsAndMatchRepeatedNamesByPosition()
    {
        using var factory = new TestSqliteConnectionFactory();
        await factory.InitializeAsync();
        var projects = new ProjectWorkspaceService(new ProjectWorkspaceRepository(factory), new ProjectEnvironmentRepository(factory));
        var token = CancellationToken.None;
        var project = (await projects.SaveAsync(new ProjectWorkspaceDto { Name = "旧接口" }, token)).Data!;
        var cases = new RequestCaseService(new RequestCaseRepository(factory), CreateSerializer());
        var endpoint = new ApiEndpointDto
        {
            Name = "旧接口", Method = "GET", Path = "/items",
            Parameters =
            [
                new() { Name = "tag", ParameterType = RequestParameterKind.Query, Description = "标签一" },
                new() { Name = "tag", ParameterType = RequestParameterKind.Query, Description = "标签二" },
                new() { Name = "X-Tag", ParameterType = RequestParameterKind.Header, Description = "请求头" }
            ]
        };
        var initial = Assert.Single((await cases.SyncImportedHttpInterfacesAsync(project.Id, [endpoint], token)).UpsertedCases);
        var saved = await cases.SaveAsync(new RequestCaseDto
        {
            ProjectId = project.Id, EntryType = initial.EntryType, Id = initial.Id, Name = initial.Name,
            ParentId = initial.ParentId, RequestSnapshot = new RequestSnapshotDto
            {
                EndpointId = initial.RequestSnapshot.EndpointId, Method = endpoint.Method, Url = endpoint.Path,
                QueryParameters = [new() { Name = "tag" }, new() { Name = "tag", Description = "第二项备注" }],
                Headers = [new() { Name = "x-tag", Description = "手写请求头说明" }]
            }
        }, token);
        Assert.True(saved.IsSuccess, saved.Message);
        var result = await cases.SyncImportedHttpInterfacesAsync(project.Id, [endpoint], token);
        var snapshot = Assert.Single(result.UpsertedCases).RequestSnapshot;
        Assert.Equal(["标签一", "第二项备注"], snapshot.QueryParameters.Select(x => x.Description));
        Assert.Equal("手写请求头说明", Assert.Single(snapshot.Headers).Description);
    }

    [Theory]
    [InlineData(RequestParameterKind.Query)]
    [InlineData(RequestParameterKind.Header)]
    [InlineData(RequestParameterKind.Path)]
    public void DescriptionEdit_ShouldMarkTabDirty_WithoutChangingRequest(RequestParameterKind kind)
    {
        using var tab = new RequestWorkspaceTabViewModel();
        tab.ConfigureAsHttpInterface();
        tab.ApplySnapshot(new RequestSnapshotDto
        {
            Url = "/items/{id}",
            QueryParameters = [new() { Name = "id", Value = "1" }],
            PathParameters = [new() { Name = "id", Value = "2" }],
            Headers = [new() { Name = "id", Value = "3" }]
        });
        var config = tab.ConfigTab;
        var row = kind switch
        {
            RequestParameterKind.Query => config.QueryParameters[0],
            RequestParameterKind.Header => config.Headers[0],
            _ => config.PathParameters[0]
        };
        row.Description = "仅作说明";
        Assert.True(tab.HasUnsavedChanges);
        var snapshot = tab.BuildSnapshot();
        Assert.Equal("https://example.test/items/2?id=1",
            RequestExecutionService.BuildUrl(snapshot, "https://example.test", new Dictionary<string, string>()));
        Assert.Equal("3", snapshot.Headers[0].Value);
        Assert.Single(snapshot.Headers.Concat(snapshot.PathParameters).Concat(snapshot.QueryParameters),
            item => item.Description == "仅作说明");
        tab.ApplySnapshot(snapshot);
        row.Description = "旧行";
        Assert.False(tab.HasUnsavedChanges);
    }

    [Fact]
    public void SwaggerParameterDescriptions_ShouldResolveLocalReferencesAndPreferOperationParameters()
    {
        const string doc = """
            {
              "swagger":"2.0",
              "parameters":{"Trace":{"name":"X-Trace","in":"header","description":"跟踪编号"}},
              "paths":{"/items":{
                "parameters":[{"in":"query","name":"page","description":"公共页码"}],
                "get":{"parameters":[
                  {"in":"query","name":"page","description":"本接口页码"},
                  {"$ref":"#/parameters/Trace"},
                  {"in":"query","name":"q","schema":{"description":"关键字"}},
                  {"$ref":"#/parameters/missing"}
                ]}
              }}
            }
            """;
        var parsed = OpenApiJsonParser.Parse(doc, "FILE", "parameters.json");
        Assert.Equal(3, parsed.Parameters.Count);
        Assert.Equal("本接口页码", parsed.Parameters.Single(item => item.Name == "page").Description);
        Assert.Equal("跟踪编号", parsed.Parameters.Single(item => item.Name == "X-Trace").Description);
        Assert.Equal("关键字", parsed.Parameters.Single(item => item.Name == "q").Description);
    }
}
