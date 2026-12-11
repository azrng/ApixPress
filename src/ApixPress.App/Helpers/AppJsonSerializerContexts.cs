using System.Text.Json;
using System.Text.Json.Serialization;
using ApixPress.App.Models.DTOs;

namespace ApixPress.App.Helpers;

/// <summary>
/// Azrng <c>IJsonSerializer</c> 持久化链路的源生成上下文：快照/标签 JSON 列的读写。
/// 生成选项必须与 Azrng 默认序列化选项一致（camelCase、大小写不敏感、保留 null、非 ASCII 不转义），
/// 否则 <see cref="DefaultJsonSerializerOptionsPrepender"/> 插入解析链后会改变既有 DB 数据的读写格式。
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.Never)]
[JsonSerializable(typeof(RequestSnapshotDto))]
[JsonSerializable(typeof(ResponseSnapshotDto))]
[JsonSerializable(typeof(List<string>))]
public sealed partial class AppPersistedJsonSerializerContext : JsonSerializerContext;

/// <summary>
/// 应用自有 JSON 文档读写（设置文件、导出/导入包、交付包、表单字段、更新清单）的源生成上下文。
/// 属性名保持 .NET 默认 PascalCase，与已发布文件格式一致；缩进/转义/大小写容忍由调用点运行时选项复制派生。
/// </summary>
[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(AppShellSettingsDto))]
[JsonSerializable(typeof(ProjectDataExportPackageDto))]
[JsonSerializable(typeof(RequestSnapshotDto))]
[JsonSerializable(typeof(List<string>))]
[JsonSerializable(typeof(RequestCaseDeliveryPackageDto))]
[JsonSerializable(typeof(List<FormFieldDto>))]
[JsonSerializable(typeof(IEnumerable<FormFieldDto>))]
[JsonSerializable(typeof(List<AppUpdateManifestItemDto>))]
[JsonSerializable(typeof(AppUpdateStagedPackageDto))]
[JsonSerializable(typeof(JsonElement))]
[JsonSerializable(typeof(System.Text.Json.Nodes.JsonNode))]
public sealed partial class AppDocumentJsonSerializerContext : JsonSerializerContext;
