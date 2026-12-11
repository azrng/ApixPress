using System.Net;
using System.Text;
using ApixPress.App.Models.DTOs;
using ApixPress.App.Services.Interfaces;
using Azrng.Core.DependencyInjection;

namespace ApixPress.App.Services.Implementations;

/// <summary>生成自包含静态 HTML 接口文档：内嵌样式、按目录分组、接口定义与请求用例示例。</summary>
public sealed class ProjectDataHtmlRenderer : IProjectDataHtmlRenderer, ITransientDependency
{
    public string Render(ProjectDataDocumentModelDto model)
    {
        var builder = new StringBuilder();
        builder.AppendLine("<!DOCTYPE html>");
        builder.AppendLine("<html lang=\"zh-CN\">");
        builder.AppendLine("<head>");
        builder.AppendLine("<meta charset=\"utf-8\" />");
        builder.AppendLine("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\" />");
        builder.Append("<title>").Append(Escape(model.ProjectName)).AppendLine(" · 接口文档</title>");
        builder.AppendLine("""
                           <style>
                             :root { color-scheme: light; }
                             body { font-family: "Segoe UI", "Microsoft YaHei", sans-serif; margin: 0; background: #f6f7f9; color: #1f2328; }
                             .layout { display: flex; min-height: 100vh; }
                             .sidebar { width: 300px; flex: none; background: #fff; border-right: 1px solid #d8dee4; padding: 20px 0 32px; position: sticky; top: 0; height: 100vh; overflow: auto; box-sizing: border-box; }
                             .sidebar h1 { font-size: 16px; margin: 0 16px 4px; }
                             .sidebar .meta { color: #59636e; font-size: 12px; margin: 0 16px 14px; line-height: 1.5; }
                             .nav { font-size: 13px; }
                             .nav-group { margin: 10px 0 2px; }
                             .nav-group > .nav-title { font-weight: 600; color: #1f2328; padding: 4px 16px; }
                             .nav a { display: flex; align-items: baseline; gap: 6px; color: #57606a; text-decoration: none; padding: 4px 16px 4px 28px; border-left: 2px solid transparent; line-height: 1.5; }
                             .nav a:hover { background: #f6f7f9; color: #1f2328; }
                             .nav a.active { background: #ddf4ff; border-left-color: #0969da; color: #0969da; }
                             .nav .method { flex: none; font-size: 11px; font-weight: 700; width: 44px; }
                             .nav .api-name { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
                             .content { flex: 1; min-width: 0; padding: 32px clamp(16px, 4vw, 48px) 64px; }
                             .content-inner { max-width: 960px; }
                             .panel-title { display: flex; align-items: center; flex-wrap: wrap; gap: 8px; font-size: 18px; margin: 0 0 4px; }
                             .panel-path { color: #59636e; font-size: 13px; margin: 0 0 16px; }
                             .panel { display: none; background: #fff; border: 1px solid #d8dee4; border-radius: 8px; padding: 16px 20px; }
                             .panel.active { display: block; }
                             .empty-hint { color: #59636e; }
                             h2 { font-size: 18px; margin: 32px 0 8px; border-bottom: 1px solid #d8dee4; padding-bottom: 6px; }
                             .panel > h2.panel-title { margin-top: 0; border-bottom: none; }
                             h3 { font-size: 15px; margin: 20px 0 6px; }
                             .meta { color: #59636e; font-size: 13px; }
                             .badge { display: inline-block; font-size: 12px; font-weight: 600; border-radius: 4px; padding: 2px 8px; color: #fff; background: #59636e; }
                             .badge.get { background: #1a7f37; }
                             .badge.post { background: #0969da; }
                             .badge.put, .badge.patch { background: #9a6700; }
                             .badge.delete { background: #cf222e; }
                             .path { font-family: Consolas, monospace; font-size: 13px; }
                             table { border-collapse: collapse; width: 100%; margin: 8px 0 12px; font-size: 13px; }
                             th, td { border: 1px solid #d8dee4; text-align: left; padding: 6px 10px; vertical-align: top; }
                             th { background: #f6f7f9; }
                             pre { background: #f6f7f9; border: 1px solid #d8dee4; border-radius: 6px; padding: 12px; overflow: auto; font-size: 12px; line-height: 1.6; }
                             .empty { color: #59636e; }
                             .case { border-left: 3px solid #d8dee4; padding-left: 12px; margin: 12px 0; }
                             .case-title { font-weight: 600; font-size: 13px; margin-bottom: 4px; }
                             .note { color: #59636e; font-size: 12px; }
                           </style>
                           """);
        builder.AppendLine("</head>");
        builder.Append("<body data-project=\"").Append(Escape(model.ProjectName)).AppendLine("\">");
        builder.AppendLine("<div class=\"layout\">");
        builder.AppendLine("<aside class=\"sidebar\">");
        builder.Append("<h1>").Append(Escape(model.ProjectName)).AppendLine("</h1>");
        builder.AppendLine("<div class=\"meta\">");
        builder.Append("导出时间：").Append(model.ExportedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"));
        if (!string.IsNullOrWhiteSpace(model.ProjectDescription))
        {
            builder.Append(" · ").Append(Escape(model.ProjectDescription));
        }
        builder.AppendLine("</div>");

        if (model.Interfaces.Count == 0)
        {
            builder.AppendLine("</aside>");
            builder.AppendLine("<main class=\"content\"><div class=\"content-inner\">");
            builder.AppendLine("<p class=\"empty\">当前项目暂无接口。</p>");
        }
        else
        {
            builder.AppendLine("<nav class=\"nav\">");
            var sectionIndex = 0;
            foreach (var group in GroupByFolder(model))
            {
                builder.Append("<div class=\"nav-group\"><div class=\"nav-title\">").Append(Escape(group.Key)).AppendLine("</div>");
                foreach (var item in group)
                {
                    builder.Append("<a href=\"#api-").Append(sectionIndex).Append("\" data-target=\"api-").Append(sectionIndex).AppendLine("\">");
                    builder.Append("<span class=\"method\">").Append(Escape(item.Snapshot.Method.ToUpperInvariant())).AppendLine("</span>");
                    builder.Append("<span class=\"api-name\">").Append(Escape(item.Name)).AppendLine("</span>");
                    builder.AppendLine("</a>");
                    sectionIndex++;
                }

                builder.AppendLine("</div>");
            }

            builder.AppendLine("</nav>");
            builder.AppendLine("</aside>");
            builder.AppendLine("<main class=\"content\"><div class=\"content-inner\">");
            sectionIndex = 0;
            foreach (var group in GroupByFolder(model))
            {
                foreach (var item in group)
                {
                    AppendInterface(builder, item, $"api-{sectionIndex++}", group.Key);
                }
            }
        }

        builder.AppendLine("<p class=\"note\">本文档由 ApixPress 生成，仅供阅读与复制参考；请求用例的可恢复导入请使用请求用例交付包。</p>");
        builder.AppendLine("</div></main>");
        builder.AppendLine("</div>");
        builder.AppendLine(PanelSwitcherScript);
        builder.AppendLine("</body>");
        builder.AppendLine("</html>");
        return builder.ToString();
    }

    private static void AppendInterface(StringBuilder builder, ProjectDataDocumentInterfaceDto item, string anchor, string folder)
    {
        builder.Append("<section class=\"panel\" id=\"").Append(anchor).Append("\" data-title=\"").Append(Escape(item.Name)).AppendLine("\">");
        builder.Append("<h2 class=\"panel-title\">");
        builder.Append(MethodBadge(item.Snapshot.Method));
        builder.Append("<span>").Append(Escape(item.Name)).AppendLine("</span>");
        builder.AppendLine("</h2>");
        builder.Append("<p class=\"panel-path\"><span class=\"path\">").Append(Escape(item.Snapshot.Method.ToUpperInvariant())).Append(' ').Append(Escape(item.Snapshot.Url));
        builder.Append("</span> · ").Append(Escape(folder)).AppendLine("</p>");
        if (!string.IsNullOrWhiteSpace(item.Description))
        {
            builder.Append("<p>").Append(Escape(item.Description)).AppendLine("</p>");
        }

        AppendParametersTable(builder, "查询参数", item.Snapshot.QueryParameters);
        AppendParametersTable(builder, "路径参数", item.Snapshot.PathParameters);
        AppendParametersTable(builder, "请求头", item.Snapshot.Headers);
        AppendBody(builder, item.Snapshot);

        foreach (var testCase in item.Cases)
        {
            builder.AppendLine("<div class=\"case\">");
            builder.Append("<div class=\"case-title\">请求用例示例：").Append(Escape(testCase.Name)).AppendLine("</div>");
            if (!string.IsNullOrWhiteSpace(testCase.Description))
            {
                builder.Append("<p class=\"note\">").Append(Escape(testCase.Description)).AppendLine("</p>");
            }

            builder.Append("<div class=\"path\">").Append(Escape(testCase.Snapshot.Method.ToUpperInvariant())).Append(' ').Append(Escape(testCase.Snapshot.Url)).AppendLine("</div>");
            AppendParametersTable(builder, "查询参数", testCase.Snapshot.QueryParameters);
            AppendParametersTable(builder, "路径参数", testCase.Snapshot.PathParameters);
            AppendParametersTable(builder, "请求头", testCase.Snapshot.Headers);
            AppendBody(builder, testCase.Snapshot);
            builder.AppendLine("</div>");
        }

        builder.AppendLine("</section>");
    }

    private static void AppendParametersTable(StringBuilder builder, string title, List<RequestKeyValueDto> parameters)
    {
        var enabled = parameters.Where(item => item.IsEnabled).ToList();
        if (enabled.Count == 0)
        {
            return;
        }

        builder.Append("<table><thead><tr><th>").Append(title).AppendLine("</th><th>值</th></tr></thead><tbody>");
        foreach (var parameter in enabled)
        {
            builder.Append("<tr><td>").Append(Escape(parameter.Name));
            builder.Append("</td><td>").Append(Escape(string.IsNullOrWhiteSpace(parameter.Value) ? "-" : parameter.Value));
            builder.AppendLine("</td></tr>");
        }

        builder.AppendLine("</tbody></table>");
    }

    private static void AppendBody(StringBuilder builder, RequestSnapshotDto snapshot)
    {
        switch (snapshot.BodyMode)
        {
            case BodyModes.RawJson:
            case BodyModes.RawXml:
            case BodyModes.RawText:
                if (!string.IsNullOrWhiteSpace(snapshot.BodyContent))
                {
                    builder.Append("<pre>").Append(Escape(snapshot.BodyContent)).AppendLine("</pre>");
                }
                break;
            case BodyModes.FormData:
            case BodyModes.FormUrlEncoded:
                AppendParametersTable(builder, "表单字段", snapshot.FormFields.Select(field => new RequestKeyValueDto
                {
                    Name = field.Name,
                    Value = field.Value,
                    IsEnabled = field.IsEnabled
                }).ToList());
                break;
            case BodyModes.Binary:
                builder.AppendLine("<p class=\"note\">二进制请求体不在文档中展示。</p>");
                break;
        }
    }

    private static string MethodBadge(string method)
    {
        var normalized = method.Trim().ToUpperInvariant();
        var cssClass = normalized switch
        {
            "GET" => "get",
            "POST" => "post",
            "PUT" or "PATCH" => "put",
            "DELETE" => "delete",
            _ => ""
        };
        return $"<span class=\"badge {cssClass}\">{WebUtility.HtmlEncode(normalized)}</span>";
    }

    private static IEnumerable<IGrouping<string, ProjectDataDocumentInterfaceDto>> GroupByFolder(ProjectDataDocumentModelDto model)
    {
        return model.Interfaces.GroupBy(item => string.IsNullOrWhiteSpace(item.FolderPath) ? "根目录" : item.FolderPath);
    }

    /// <summary>左侧目录点击后切换右侧接口面板的脚本（无外部依赖，file:// 离线可用）。</summary>
    private const string PanelSwitcherScript = """
        <script>
        (function () {
          var links = Array.prototype.slice.call(document.querySelectorAll('.nav a[data-target]'));
          var panels = Array.prototype.slice.call(document.querySelectorAll('.panel'));
          function show(id, push) {
            var matched = false;
            panels.forEach(function (panel) {
              var on = panel.id === id;
              panel.classList.toggle('active', on);
              if (on) matched = true;
            });
            links.forEach(function (link) {
              link.classList.toggle('active', link.getAttribute('data-target') === id);
            });
            if (matched) {
              if (push && location.hash !== '#' + id) history.pushState(null, '', '#' + id);
              var main = document.querySelector('.content');
              if (main) main.scrollTop = 0;
              window.scrollTo(0, 0);
              document.title = document.body.getAttribute('data-project') + ' · ' + document.getElementById(id).getAttribute('data-title');
            }
          }
          links.forEach(function (link) {
            link.addEventListener('click', function (event) {
              event.preventDefault();
              show(link.getAttribute('data-target'), true);
            });
          });
          window.addEventListener('popstate', function () {
            var id = decodeURIComponent(location.hash.replace(/^#/, ''));
            show(document.getElementById(id) ? id : (panels[0] && panels[0].id), false);
          });
          var initial = decodeURIComponent(location.hash.replace(/^#/, ''));
          show(document.getElementById(initial) ? initial : (panels[0] && panels[0].id), false);
        })();
        </script>
        """;

    private static string Escape(string? text)
    {
        return WebUtility.HtmlEncode(text ?? string.Empty);
    }
}
