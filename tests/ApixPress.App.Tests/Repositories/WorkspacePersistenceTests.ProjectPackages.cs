using System.Text.Json.Nodes;
using ApixPress.App.Models.DTOs;
using ApixPress.App.Repositories.Implementations;
using ApixPress.App.Services.Implementations;

namespace ApixPress.App.Tests.Repositories;

public sealed partial class WorkspacePersistenceTests
{
    [Theory]
    [InlineData(false, "ignored", "local", "")]
    [InlineData(true, "", "", "")]
    [InlineData(null, "legacy", "legacy", "legacy")]
    public async Task DeliveryUpdate_ShouldDistinguishOmittedAndExplicitValues(
        bool? includesValues, string incoming, string expected, string expectedNew)
    {
        using var data = new PackageWorkspace();
        await data.InitializeAsync();
        var package = new RequestCaseDeliveryPackageDto
        {
            Source = new() { ProjectId = data.SourceId, ProjectName = "来源" },
            Environments =
            [
                new()
                {
                    SourceId = "qa", Name = "测试环境 QA", IncludesVariableValues = includesValues,
                    Variables = [new() { Key = "token", Value = incoming, IsEnabled = true }]
                }
            ]
        };
        var json = System.Text.Json.JsonSerializer.SerializeToNode(package)!;
        var env = json["Environments"]![0]!;
        if (includesValues is null) env.AsObject().Remove("IncludesVariableValues");
        await File.WriteAllTextAsync(data.Path, json.ToJsonString());
        var first = await data.Service.ImportRequestCaseDeliveryAsync(data.TargetId, data.Path, [], default);
        Assert.True(first.IsSuccess, first.Message);
        var environments = await new ProjectEnvironmentRepository(data.Factory).GetByProjectAsync(data.TargetId, default);
        var id = Assert.Single(environments, item => item.SourceId == "qa").Id;
        var repository = new EnvironmentVariableRepository(data.Factory);
        var token = Assert.Single(await repository.GetByEnvironmentAsync(id, default));
        token.Value = "local";
        await repository.UpsertAsync(token, default);

        env["Variables"]!.AsArray().Add(new JsonObject { ["Key"] = "new_key", ["Value"] = incoming });
        await File.WriteAllTextAsync(data.Path, json.ToJsonString());
        var second = await data.Service.ImportRequestCaseDeliveryAsync(data.TargetId, data.Path, [], default);
        Assert.True(second.IsSuccess, second.Message);
        var values = await repository.GetByEnvironmentAsync(id, default);
        Assert.Equal(expected, Assert.Single(values, item => item.Key == "token").Value);
        Assert.Equal(expectedNew, Assert.Single(values, item => item.Key == "new_key").Value);
    }

    [Fact]
    public async Task ProjectPackage_ShouldReuseOriginalRecordsWhenRestoringInPlace()
    {
        using var data = new PackageWorkspace();
        await data.InitializeAsync();
        var before = await data.Cases.GetCaseDetailsAsync(data.SourceId, default);
        var result = await data.Service.ImportPackageAsync(data.SourceId, data.Path, default);
        Assert.True(result.IsSuccess, result.Message);
        var after = await data.Cases.GetCaseDetailsAsync(data.SourceId, default);
        Assert.Equal(before.Select(item => item.Id).Order(), after.Select(item => item.Id).Order());
        Assert.Equal(Assert.Single(after, item => item.EntryType == "http-interface").Id,
            Assert.Single(after, item => item.Id == data.ChildId).ParentId);
    }

    [Fact]
    public async Task ProjectPackage_ShouldRejectCrossProjectKeyCollisionAndRollBackWholeBatch()
    {
        using var data = new PackageWorkspace();
        await data.InitializeAsync();
        var collision = new RequestCaseDto
        {
            ProjectId = data.TargetId, Id = data.ChildId, EntryType = "http-case", Name = "其他项目的主键"
        };
        Assert.False((await data.Cases.SaveAsync(collision, default)).IsSuccess);
        var result = await data.Cases.SaveRangeAsync(
            [new RequestCaseDto { ProjectId = data.TargetId, Name = "不应保留" }, collision], default);
        Assert.False(result.IsSuccess);
        Assert.Empty(await data.Cases.GetCaseDetailsAsync(data.TargetId, default));
        Assert.Equal("原用例", (await data.Cases.GetDetailAsync(data.SourceId, data.ChildId, default))!.Name);
    }

    [Fact]
    public async Task ProjectPackage_ShouldKeepSourceAndReuseOnlyTargetIdsOnRepeat()
    {
        using var data = new PackageWorkspace();
        await data.InitializeAsync();
        var first = await data.Service.ImportPackageAsync(data.TargetId, data.Path, default);
        Assert.True(first.IsSuccess, first.Message);
        var target = await data.Cases.GetCaseDetailsAsync(data.TargetId, default);
        var parent = Assert.Single(target, item => item.EntryType == "http-interface");
        var child = Assert.Single(target, item => item.EntryType == "http-case");
        Assert.NotEqual(data.ChildId, child.Id);
        Assert.Equal(parent.Id, child.ParentId);

        var package = await data.ReadPackageAsync();
        package["TestCases"]![0]!["Name"] = "更新后的用例";
        await File.WriteAllTextAsync(data.Path, package.ToJsonString());
        var repeat = await data.Service.ImportPackageAsync(data.TargetId, data.Path, default);
        Assert.True(repeat.IsSuccess, repeat.Message);
        var updated = await data.Cases.GetCaseDetailsAsync(data.TargetId, default);
        Assert.Equal(parent.Id, Assert.Single(updated, item => item.EntryType == "http-interface").Id);
        var updatedChild = Assert.Single(updated, item => item.EntryType == "http-case");
        Assert.Equal(child.Id, updatedChild.Id);
        Assert.Equal("更新后的用例", updatedChild.Name);
        var original = await data.Cases.GetCaseDetailsAsync(data.SourceId, default);
        Assert.Equal("原用例", Assert.Single(original, item => item.Id == data.ChildId).Name);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProjectPackage_ShouldRoundTripFormFieldsForInterfaceAndCase(bool delivery)
    {
        using var data = new PackageWorkspace();
        await data.InitializeAsync();
        if (delivery)
        {
            var export = await data.Service.ExportRequestCaseDeliveryAsync(new RequestCaseDeliveryRequestDto
            {
                ProjectId = data.SourceId,
                ProjectName = "来源",
                SelectedRequestCaseIds = new HashSet<string> { data.ChildId },
                OutputFilePath = data.Path
            }, default);
            Assert.True(export.IsSuccess, export.Message);
        }

        var package = await data.ReadPackageAsync();
        Assert.Equal(3, package[delivery ? "RequestCases" : "TestCases"]![0]!["RequestSnapshot"]!["FormFields"]!.AsArray().Count);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            if (delivery)
            {
                var preview = await data.Service.PreviewRequestCaseDeliveryAsync(data.TargetId, data.Path, default);
                Assert.True(preview.IsSuccess, preview.Message);
                var decisions = preview.Data!.Items.Select(item => new RequestCaseDeliveryDecisionDto
                {
                    Kind = item.Kind, SourceId = item.SourceId, Action = item.DefaultAction
                }).ToList();
                var result = await data.Service.ImportRequestCaseDeliveryAsync(data.TargetId, data.Path, decisions, default);
                Assert.True(result.IsSuccess, result.Message);
            }
            else
            {
                var result = await data.Service.ImportPackageAsync(data.TargetId, data.Path, default);
                Assert.True(result.IsSuccess, result.Message);
            }

            // 模拟导入页刷新：包内接口已持久化，不再用文档模板重新生成。
            await data.Cases.SyncImportedHttpInterfacesAsync(data.TargetId, [], default,
                new HashSet<string> { "swagger-import:POST /upload" });
            var records = await data.Cases.GetCaseDetailsAsync(data.TargetId, default);
            Assert.Equal(2, records.Count);
            foreach (var record in records)
            {
                var fields = record.RequestSnapshot.FormFields;
                Assert.Equal(3, fields.Count);
                Assert.Equal("123", fields[0].Value);
                Assert.False(fields[1].IsEnabled);
                Assert.Equal("456", fields[1].Value);
                Assert.Equal(FormFieldTypes.File, fields[2].FieldType);
                Assert.Equal("示例.txt", Assert.Single(fields[2].Files).Path);
            }
        }
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("no-version")]
    [InlineData("no-interfaces")]
    [InlineData("orphan")]
    [InlineData("duplicate")]
    [InlineData("no-snapshot")]
    [InlineData("bad-form")]
    public async Task ProjectPackage_ShouldRejectInvalidBackupBeforeWriting(string problem)
    {
        using var data = new PackageWorkspace();
        await data.InitializeAsync();
        var package = await data.ReadPackageAsync();
        switch (problem)
        {
            case "empty": package.Clear(); break;
            case "no-version": package.Remove("SchemaVersion"); break;
            case "no-interfaces": package["Interfaces"] = new JsonArray(); package["TestCases"] = new JsonArray(); break;
            case "orphan": package["TestCases"]![0]!["ParentId"] = "missing"; break;
            case "duplicate": package["TestCases"]!.AsArray().Add(package["TestCases"]![0]!.DeepClone()); break;
            case "no-snapshot": package["Interfaces"]![0]!.AsObject().Remove("RequestSnapshot"); break;
            case "bad-form": package["TestCases"]![0]!["RequestSnapshot"]!["FormFields"]![0] = null; break;
        }
        await File.WriteAllTextAsync(data.Path, package.ToJsonString());
        var preview = await data.Service.PreviewImportPackageAsync(data.TargetId, data.Path, default);
        var import = await data.Service.ImportPackageAsync(data.TargetId, data.Path, default);
        Assert.Empty(await data.Documents.GetDocumentsAsync(data.TargetId, default));
        Assert.Empty(await data.Documents.GetEndpointDetailsByProjectIdAsync(data.TargetId, default));
        Assert.Empty(await data.Cases.GetCaseDetailsAsync(data.TargetId, default));
        Assert.False(preview.IsSuccess);
        Assert.False(import.IsSuccess);
        Assert.Equal(preview.Code, import.Code);
    }

    [Fact]
    public async Task ProjectPackage_ShouldRollBackDocumentReplacementIfCaseWriteFails()
    {
        using var data = new PackageWorkspace();
        await data.InitializeAsync();
        var first = await data.Service.ImportPackageAsync(data.TargetId, data.Path, default);
        Assert.True(first.IsSuccess, first.Message);
        var before = Assert.Single(await data.Documents.GetEndpointDetailsByProjectIdAsync(data.TargetId, default));
        using var connection = data.Factory.CreateConnection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TRIGGER fail_case BEFORE INSERT ON request_cases WHEN NEW.entry_type = 'http-case'
            BEGIN SELECT RAISE(ABORT, '模拟用例写入失败'); END;
            """;
        command.ExecuteNonQuery();
        var package = await data.ReadPackageAsync();
        package["Interfaces"]![0]!["Name"] = "不应生效";
        await File.WriteAllTextAsync(data.Path, package.ToJsonString());

        var result = await data.Service.ImportPackageAsync(data.TargetId, data.Path, default);
        Assert.False(result.IsSuccess);
        Assert.Equal(first.Data!.Id, Assert.Single(await data.Documents.GetDocumentsAsync(data.TargetId, default)).Id);
        Assert.Equal(before.Id, Assert.Single(await data.Documents.GetEndpointDetailsByProjectIdAsync(data.TargetId, default)).Id);
        var records = await data.Cases.GetCaseDetailsAsync(data.TargetId, default);
        Assert.Equal("上传", Assert.Single(records, item => item.EntryType == "http-interface").Name);
        Assert.Single(records, item => item.EntryType == "http-case");
    }

    private sealed class PackageWorkspace : IDisposable
    {
        public TestSqliteConnectionFactory Factory { get; } = new();
        public string Path { get; } = System.IO.Path.GetTempFileName();
        public RequestCaseService Cases { get; }
        public ApiDocumentRepository Documents { get; }
        public ProjectDataExportService Service { get; }
        public string SourceId { get; private set; } = "";
        public string TargetId { get; private set; } = "";
        public string ChildId { get; private set; } = "";

        public PackageWorkspace()
        {
            Cases = new RequestCaseService(new RequestCaseRepository(Factory), CreateSerializer());
            Documents = new ApiDocumentRepository(Factory);
            Service = new ProjectDataExportService(Documents, Cases, new ProjectEnvironmentRepository(Factory),
                new EnvironmentVariableRepository(Factory), new RequestCaseDeliveryRepository(Factory));
        }

        public async Task InitializeAsync()
        {
            await Factory.InitializeAsync();
            var projects = new ProjectWorkspaceService(new ProjectWorkspaceRepository(Factory), new ProjectEnvironmentRepository(Factory));
            SourceId = (await projects.SaveAsync(new ProjectWorkspaceDto { Name = "来源" }, default)).Data!.Id;
            TargetId = (await projects.SaveAsync(new ProjectWorkspaceDto { Name = "目标" }, default)).Data!.Id;
            var snapshot = new RequestSnapshotDto
            {
                Method = "POST", Url = "/upload", BodyMode = BodyModes.FormData, BodyContent = "a=123",
                FormFields =
                [
                    new() { Name = "a", Value = "123" },
                    new() { Name = "off", Value = "456", IsEnabled = false },
                    new() { Name = "file", FieldType = FormFieldTypes.File, Files = [new() { Path = "示例.txt" }] }
                ]
            };
            var parent = await Cases.SaveAsync(new RequestCaseDto
            {
                ProjectId = SourceId, EntryType = "http-interface", Name = "上传", GroupName = "接口", RequestSnapshot = snapshot
            }, default);
            var child = await Cases.SaveAsync(new RequestCaseDto
            {
                ProjectId = SourceId, EntryType = "http-case", Name = "原用例", GroupName = "用例",
                ParentId = parent.Data!.Id, RequestSnapshot = snapshot
            }, default);
            ChildId = child.Data!.Id;
            var export = await Service.ExportAsync(new ProjectDataExportRequestDto
            {
                ProjectId = SourceId, ProjectName = "来源", OutputFilePath = Path
            }, default);
            Assert.True(export.IsSuccess, export.Message);
        }

        public async Task<JsonObject> ReadPackageAsync() => JsonNode.Parse(await File.ReadAllTextAsync(Path))!.AsObject();

        public void Dispose()
        {
            Factory.Dispose();
            File.Delete(Path);
        }
    }
}
