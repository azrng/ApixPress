using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using ApixPress.App.Models.DTOs;
using ApixPress.App.Models.Entities;
using Azrng.Core.Exceptions;

namespace ApixPress.App.Helpers;

public static class OpenApiJsonParser
{
    private static readonly HashSet<string> SupportedMethods =
    [
        "get", "post", "put", "delete", "patch", "options", "head"
    ];

    // 复用序列化选项：System.Text.Json 按 options 缓存元数据，循环内每次 new 会反复重建缓存
    private static readonly JsonSerializerOptions IndentedJsonOptions = new(AppDocumentJsonSerializerContext.Default.Options)
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly AppDocumentJsonSerializerContext IndentedJsonContext = new(IndentedJsonOptions);

    public static ParsedDocumentGraph Parse(string json, string sourceType, string sourceValue)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        if (!root.TryGetProperty("paths", out var pathsElement) || pathsElement.ValueKind != JsonValueKind.Object)
        {
            throw new ParameterException("导入失败，文档中未找到有效的 paths 节点。");
        }

        var documentId = Guid.NewGuid().ToString("N");
        var apiDocument = new ApiDocumentEntity
        {
            Id = documentId,
            Name = ResolveDocumentName(root, sourceValue),
            SourceType = sourceType,
            SourceValue = sourceValue,
            BaseUrl = ResolveBaseUrl(root, sourceType, sourceValue),
            RawJson = json,
            ImportedAt = DateTime.UtcNow
        };

        var endpoints = new List<ApiEndpointEntity>();
        var parameters = new List<RequestParameterEntity>();

        foreach (var pathProperty in pathsElement.EnumerateObject())
        {
            var pathItem = pathProperty.Value;
            var sharedParameters = ReadParameters(pathItem, root);

            foreach (var operation in pathItem.EnumerateObject())
            {
                if (!SupportedMethods.Contains(operation.Name))
                {
                    continue;
                }

                var endpointId = Guid.NewGuid().ToString("N");
                var operationElement = operation.Value;
                var requestBody = ResolveRequestBody(operationElement, root);
                var endpoint = new ApiEndpointEntity
                {
                    Id = endpointId,
                    DocumentId = documentId,
                    GroupName = ResolveGroupName(operationElement, pathProperty.Name),
                    Name = ResolveOperationName(operationElement, pathProperty.Name, operation.Name),
                    Method = operation.Name.ToUpperInvariant(),
                    Path = pathProperty.Name,
                    Description = ResolveDescription(operationElement),
                    RequestBodyMode = requestBody.Mode,
                    RequestBodyTemplate = requestBody.Template
                };

                endpoints.Add(endpoint);

                var local = ReadParameters(operationElement, root);
                // 操作级参数覆盖路径级同位置同名参数，避免多发一行并显示错误说明。
                var inherited = sharedParameters.Where(shared => !local.Any(item =>
                    item.ParameterType == shared.ParameterType && string.Equals(item.Name, shared.Name,
                        item.ParameterType == RequestParameterKind.Header ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)));
                var all = inherited.Concat(local).ToList();
                if (requestBody.Mode == BodyModes.RawJson && !all.Any(item => item.ParameterType == RequestParameterKind.Header
                        && item.Name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)))
                {
                    all.Add(new ParameterSeed
                    {
                        ParameterType = RequestParameterKind.Header, Name = "Content-Type", DefaultValue = "application/json",
                        Description = "根据 OpenAPI requestBody 自动补充"
                    });
                }
                foreach (var parameter in all)
                    parameters.Add(parameter with { EndpointId = endpointId });
            }
        }

        return new ParsedDocumentGraph
        {
            Document = apiDocument,
            Endpoints = endpoints,
            Parameters = parameters
        };
    }

    private static string ResolveDocumentName(JsonElement root, string sourceValue)
    {
        if (root.TryGetProperty("info", out var info)
            && info.TryGetProperty("title", out var title)
            && title.ValueKind == JsonValueKind.String)
        {
            return title.GetString() ?? "未命名文档";
        }

        return Path.GetFileNameWithoutExtension(sourceValue) switch
        {
            { Length: > 0 } name => name,
            _ => "未命名文档"
        };
    }

    private static string ResolveBaseUrl(JsonElement root, string sourceType, string sourceValue)
    {
        if (root.TryGetProperty("servers", out var servers)
            && servers.ValueKind == JsonValueKind.Array
            && servers.GetArrayLength() > 0)
        {
            var first = servers[0];
            if (first.TryGetProperty("url", out var url) && url.ValueKind == JsonValueKind.String)
            {
                return url.GetString() ?? string.Empty;
            }
        }

        var scheme = "https";
        if (root.TryGetProperty("schemes", out var schemes)
            && schemes.ValueKind == JsonValueKind.Array
            && schemes.GetArrayLength() > 0
            && schemes[0].ValueKind == JsonValueKind.String)
        {
            scheme = schemes[0].GetString() ?? scheme;
        }

        if (root.TryGetProperty("host", out var host) && host.ValueKind == JsonValueKind.String)
        {
            var basePath = root.TryGetProperty("basePath", out var basePathElement) && basePathElement.ValueKind == JsonValueKind.String
                ? basePathElement.GetString() ?? string.Empty
                : string.Empty;
            return $"{scheme}://{host.GetString()}{basePath}";
        }

        return InferBaseUrlFromImportSource(sourceType, sourceValue);
    }

    public static string InferBaseUrlFromImportSource(string sourceType, string sourceValue)
    {
        if (!string.Equals(sourceType, "URL", StringComparison.OrdinalIgnoreCase)
            || !Uri.TryCreate(sourceValue, UriKind.Absolute, out var sourceUri))
        {
            return string.Empty;
        }

        var origin = sourceUri.GetLeftPart(UriPartial.Authority);
        var absolutePath = sourceUri.AbsolutePath;
        var markerIndex = absolutePath.IndexOf("/swagger/", StringComparison.OrdinalIgnoreCase);
        if (markerIndex >= 0)
        {
            return CombineBaseUrl(origin, absolutePath[..markerIndex]);
        }

        var knownSuffixes = new[]
        {
            "/swagger.json",
            "/openapi.json",
            "/v3/api-docs",
            "/v2/api-docs",
            "/api-docs"
        };

        foreach (var suffix in knownSuffixes)
        {
            if (absolutePath.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return CombineBaseUrl(origin, absolutePath[..^suffix.Length]);
            }
        }

        return origin;
    }

    private static string CombineBaseUrl(string origin, string prefixPath)
    {
        var normalizedPrefix = prefixPath.TrimEnd('/');
        return string.IsNullOrWhiteSpace(normalizedPrefix)
            ? origin
            : $"{origin}{normalizedPrefix}";
    }

    private static string ResolveGroupName(JsonElement operationElement, string path)
    {
        if (operationElement.TryGetProperty("tags", out var tags)
            && tags.ValueKind == JsonValueKind.Array
            && tags.GetArrayLength() > 0
            && tags[0].ValueKind == JsonValueKind.String)
        {
            return tags[0].GetString() ?? "默认分组";
        }

        return path.Split('/', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "默认分组";
    }

    private static string ResolveOperationName(JsonElement operationElement, string path, string method)
    {
        if (operationElement.TryGetProperty("summary", out var summary) && summary.ValueKind == JsonValueKind.String)
        {
            return summary.GetString() ?? $"{method.ToUpperInvariant()} {path}";
        }

        if (operationElement.TryGetProperty("operationId", out var operationId) && operationId.ValueKind == JsonValueKind.String)
        {
            return operationId.GetString() ?? $"{method.ToUpperInvariant()} {path}";
        }

        return $"{method.ToUpperInvariant()} {path}";
    }

    private static string ResolveDescription(JsonElement operationElement)
    {
        if (operationElement.TryGetProperty("description", out var description) && description.ValueKind == JsonValueKind.String)
        {
            return description.GetString() ?? string.Empty;
        }

        if (operationElement.TryGetProperty("summary", out var summary) && summary.ValueKind == JsonValueKind.String)
        {
            return summary.GetString() ?? string.Empty;
        }

        return string.Empty;
    }

    private static RequestBodySeed ResolveRequestBody(JsonElement operationElement, JsonElement root)
    {
        if (!operationElement.TryGetProperty("requestBody", out var requestBody)
            || requestBody.ValueKind != JsonValueKind.Object
            || !requestBody.TryGetProperty("content", out var content)
            || content.ValueKind != JsonValueKind.Object)
        {
            return RequestBodySeed.Empty;
        }

        if (content.TryGetProperty("application/json", out var jsonContent))
        {
            if (jsonContent.TryGetProperty("example", out var example))
            {
                return new RequestBodySeed(BodyModes.RawJson, JsonSerializer.Serialize(example, IndentedJsonContext.JsonElement));
            }

            if (jsonContent.TryGetProperty("examples", out var examples)
                && examples.ValueKind == JsonValueKind.Object)
            {
                foreach (var exampleItem in examples.EnumerateObject())
                {
                    if (exampleItem.Value.TryGetProperty("value", out var exampleValue))
                    {
                        return new RequestBodySeed(BodyModes.RawJson, JsonSerializer.Serialize(exampleValue, IndentedJsonContext.JsonElement));
                    }
                }
            }

            if (jsonContent.TryGetProperty("schema", out var jsonSchema))
            {
                var exampleValue = BuildSchemaExampleValue(jsonSchema, root, 0);
                if (exampleValue is not null)
                {
                    return new RequestBodySeed(BodyModes.RawJson, JsonSerializer.Serialize(exampleValue, IndentedJsonContext.JsonNode));
                }
            }
        }

        foreach (var contentType in new[] { "application/xml", "text/xml" })
        {
            if (!content.TryGetProperty(contentType, out var xmlContent))
            {
                continue;
            }

            var explicitExample = ResolveTextExample(xmlContent);
            if (!string.IsNullOrWhiteSpace(explicitExample))
            {
                return new RequestBodySeed(BodyModes.RawXml, explicitExample);
            }
        }

        if (content.TryGetProperty("multipart/form-data", out var formDataContent))
        {
            return new RequestBodySeed(BodyModes.FormData, BuildFormBodyTemplate(formDataContent, root));
        }

        if (content.TryGetProperty("application/x-www-form-urlencoded", out var formUrlEncodedContent))
        {
            return new RequestBodySeed(BodyModes.FormUrlEncoded, BuildFormBodyTemplate(formUrlEncodedContent, root));
        }

        return RequestBodySeed.Empty;
    }

    private static string ResolveTextExample(JsonElement content)
    {
        if (content.TryGetProperty("example", out var example)
            && example.ValueKind == JsonValueKind.String)
        {
            return example.GetString() ?? string.Empty;
        }

        if (content.TryGetProperty("examples", out var examples)
            && examples.ValueKind == JsonValueKind.Object)
        {
            foreach (var exampleItem in examples.EnumerateObject())
            {
                if (exampleItem.Value.TryGetProperty("value", out var value)
                    && value.ValueKind == JsonValueKind.String)
                {
                    return value.GetString() ?? string.Empty;
                }
            }
        }

        return string.Empty;
    }

    private static List<ParameterSeed> ReadParameters(JsonElement element, JsonElement root)
    {
        var result = new List<ParameterSeed>();
        if (element.TryGetProperty("parameters", out var parametersElement) && parametersElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var source in parametersElement.EnumerateArray())
            {
                var parameter = ResolveParameterReference(source, root);
                if (parameter.ValueKind != JsonValueKind.Object) continue;
                var name = parameter.TryGetProperty("name", out var nameElement) && nameElement.ValueKind == JsonValueKind.String
                    ? nameElement.GetString() ?? string.Empty
                    : string.Empty;
                var @in = parameter.TryGetProperty("in", out var inElement) && inElement.ValueKind == JsonValueKind.String
                    ? inElement.GetString() ?? string.Empty
                    : string.Empty;

                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(@in))
                {
                    continue;
                }

                var kind = @in.ToLowerInvariant() switch
                {
                    "query" => RequestParameterKind.Query,
                    "path" => RequestParameterKind.Path,
                    "header" => RequestParameterKind.Header,
                    _ => (RequestParameterKind?)null
                };

                if (kind is null)
                {
                    continue;
                }

                result.Add(new ParameterSeed
                {
                    EndpointId = string.Empty,
                    ParameterType = kind.Value,
                    Name = name,
                    DefaultValue = ResolveParameterDefaultValue(parameter),
                    Description = ReadParameterDescription(source, parameter, root),
                    Required = parameter.TryGetProperty("required", out var required)
                               && required.ValueKind == JsonValueKind.True
                });
            }
        }

        return result;
    }

    private static JsonElement ResolveParameterReference(JsonElement parameter, JsonElement root)
    {
        // 只解析本文档内的 Swagger 2 / OpenAPI 3 参数引用，限制循环引用的深度。
        for (var depth = 0; TryGetSchemaReference(parameter, out var reference); depth++)
        {
            if (depth >= 16) return default;
            const string prefix = "#/components/parameters/";
            const string legacy = "#/parameters/";
            var parent = root;
            string key;
            if (reference.StartsWith(prefix, StringComparison.Ordinal)
                && root.TryGetProperty("components", out parent))
                key = reference[prefix.Length..];
            else if (reference.StartsWith(legacy, StringComparison.Ordinal))
                key = reference[legacy.Length..];
            else return default;

            key = Uri.UnescapeDataString(key).Replace("~1", "/").Replace("~0", "~");
            if (parent.ValueKind != JsonValueKind.Object || !parent.TryGetProperty("parameters", out var definitions)
                || definitions.ValueKind != JsonValueKind.Object || !definitions.TryGetProperty(key, out parameter))
                return default;
        }
        return parameter;
    }

    private static string ReadParameterDescription(JsonElement source, JsonElement parameter, JsonElement root)
    {
        static string? Read(JsonElement item) =>
            item.ValueKind == JsonValueKind.Object && item.TryGetProperty("description", out var text)
            && text.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(text.GetString())
                ? text.GetString() : null;

        if ((Read(source) ?? Read(parameter)) is { } description) return description;
        if (!parameter.TryGetProperty("schema", out var schema)) return string.Empty;
        return Read(schema) ?? Read(ResolveSchemaReference(schema, root)) ?? string.Empty;
    }

    private static string BuildFormBodyTemplate(JsonElement content, JsonElement root)
    {
        if (!content.TryGetProperty("schema", out var schema))
        {
            return string.Empty;
        }

        schema = ResolveSchemaReference(schema, root);
        if (!schema.TryGetProperty("properties", out var properties) || properties.ValueKind != JsonValueKind.Object)
        {
            return string.Empty;
        }

        var parts = new List<string>();
        foreach (var property in properties.EnumerateObject())
        {
            var value = ResolveFormFieldExampleValue(property.Value, root);
            parts.Add($"{Uri.EscapeDataString(property.Name)}={Uri.EscapeDataString(value)}");
        }

        return string.Join("&", parts);
    }

    private static JsonNode? BuildSchemaExampleValue(JsonElement schema, JsonElement root, int depth, HashSet<string>? visitedRefs = null)
    {
        if (depth > 8 || schema.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        visitedRefs ??= new HashSet<string>(StringComparer.Ordinal);
        if (TryGetSchemaReference(schema, out var reference))
        {
            if (!visitedRefs.Add(reference))
            {
                return null;
            }

            var resolved = ResolveSchemaReferencePath(reference, root);
            if (resolved.ValueKind == JsonValueKind.Undefined)
            {
                visitedRefs.Remove(reference);
                return null;
            }

            var value = BuildSchemaExampleValue(resolved, root, depth, visitedRefs);
            visitedRefs.Remove(reference);
            return value;
        }

        if (schema.TryGetProperty("example", out var example))
        {
            return ToNode(example);
        }

        if (schema.TryGetProperty("default", out var defaultValue))
        {
            return ToNode(defaultValue);
        }

        if (schema.TryGetProperty("enum", out var enumValues)
            && enumValues.ValueKind == JsonValueKind.Array
            && enumValues.GetArrayLength() > 0)
        {
            return ToNode(enumValues[0]);
        }

        var type = ResolveSchemaType(schema);
        if (type == "array")
        {
            var array = new JsonArray();
            if (schema.TryGetProperty("items", out var items))
            {
                array.Add(BuildSchemaExampleValue(items, root, depth + 1, visitedRefs));
            }

            return array;
        }

        if (type == "object" || schema.TryGetProperty("properties", out _))
        {
            var result = new JsonObject();
            if (schema.TryGetProperty("properties", out var properties) && properties.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in properties.EnumerateObject())
                {
                    result[property.Name] = BuildSchemaExampleValue(property.Value, root, depth + 1, visitedRefs);
                }
            }

            return result;
        }

        return type switch
        {
            "integer" => JsonValue.Create(0),
            "number" => JsonValue.Create(0),
            "boolean" => JsonValue.Create(true),
            _ => JsonValue.Create("string")
        };
    }

    private static string ResolveFormFieldExampleValue(JsonElement schema, JsonElement root)
    {
        var value = BuildSchemaExampleValue(schema, root, 0);
        if (value is JsonArray array)
        {
            return array.Count == 0 ? string.Empty : ResolveScalarExampleText(array[0]);
        }

        return ResolveScalarExampleText(value);
    }

    /// <summary>JsonElement 转 JsonNode；走源生成上下文的 JsonNode 元数据，不依赖反射。</summary>
    private static JsonNode? ToNode(JsonElement element)
        => element.Deserialize(AppDocumentJsonSerializerContext.Default.JsonNode);

    private static string ResolveScalarExampleText(JsonNode? value)
    {
        return value switch
        {
            null => string.Empty,
            JsonValue jsonValue when jsonValue.TryGetValue(out string? text) => text ?? string.Empty,
            JsonValue jsonValue when jsonValue.TryGetValue(out bool boolean) => boolean ? "true" : "false",
            _ => value.ToJsonString()
        };
    }

    private static JsonElement ResolveSchemaReference(JsonElement schema, JsonElement root)
    {
        if (!TryGetSchemaReference(schema, out var reference))
        {
            return schema;
        }

        var resolved = ResolveSchemaReferencePath(reference, root);
        return resolved.ValueKind != JsonValueKind.Undefined ? resolved : schema;
    }

    private static bool TryGetSchemaReference(JsonElement schema, out string reference)
    {
        reference = string.Empty;
        if (schema.ValueKind != JsonValueKind.Object
            || !schema.TryGetProperty("$ref", out var refElement)
            || refElement.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        reference = refElement.GetString() ?? string.Empty;
        return !string.IsNullOrWhiteSpace(reference);
    }

    private static JsonElement ResolveSchemaReferencePath(string reference, JsonElement root)
    {
        const string openApi3Prefix = "#/components/schemas/";
        if (reference.StartsWith(openApi3Prefix, StringComparison.Ordinal))
        {
            var schemaName = reference[openApi3Prefix.Length..];
            return root.TryGetProperty("components", out var components)
                   && components.TryGetProperty("schemas", out var schemas)
                   && schemas.TryGetProperty(schemaName, out var resolved)
                ? resolved
                : default;
        }

        const string swagger2Prefix = "#/definitions/";
        if (reference.StartsWith(swagger2Prefix, StringComparison.Ordinal))
        {
            var definitionName = reference[swagger2Prefix.Length..];
            return root.TryGetProperty("definitions", out var definitions)
                   && definitions.TryGetProperty(definitionName, out var resolved)
                ? resolved
                : default;
        }

        return default;
    }

    private static string ResolveSchemaType(JsonElement schema)
    {
        if (schema.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String)
        {
            return type.GetString() ?? string.Empty;
        }

        return string.Empty;
    }

    private static string ResolveParameterDefaultValue(JsonElement parameter)
    {
        if (parameter.TryGetProperty("example", out var example))
        {
            return example.ValueKind switch
            {
                JsonValueKind.String => example.GetString() ?? string.Empty,
                JsonValueKind.Number => example.GetRawText(),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                _ => example.GetRawText()
            };
        }

        if (parameter.TryGetProperty("schema", out var schema)
            && schema.ValueKind == JsonValueKind.Object
            && schema.TryGetProperty("default", out var defaultValue))
        {
            return defaultValue.ValueKind switch
            {
                JsonValueKind.String => defaultValue.GetString() ?? string.Empty,
                JsonValueKind.Number => defaultValue.GetRawText(),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                _ => defaultValue.GetRawText()
            };
        }

        return string.Empty;
    }

    private sealed record ParameterSeed
    {
        public string EndpointId { get; init; } = string.Empty;
        public RequestParameterKind ParameterType { get; init; }
        public string Name { get; init; } = string.Empty;
        public string DefaultValue { get; init; } = string.Empty;
        public string Description { get; init; } = string.Empty;
        public bool Required { get; init; }

        public static implicit operator RequestParameterEntity(ParameterSeed seed)
        {
            return new RequestParameterEntity
            {
                Id = Guid.NewGuid().ToString("N"),
                EndpointId = seed.EndpointId,
                ParameterType = seed.ParameterType.ToString(),
                Name = seed.Name,
                DefaultValue = seed.DefaultValue,
                Description = seed.Description,
                Required = seed.Required
            };
        }
    }

    private readonly record struct RequestBodySeed(string Mode, string Template)
    {
        public static RequestBodySeed Empty { get; } = new(BodyModes.None, string.Empty);
    }
}
