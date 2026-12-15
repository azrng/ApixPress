using ApixPress.App.Services.Interfaces;
using System.Collections.ObjectModel;

namespace ApixPress.App.Views.Preview;

internal sealed class FakeWorkbenchToolsService : IWorkbenchToolsService, IDisposable
{
    private readonly HashSet<string> _keys = new(StringComparer.OrdinalIgnoreCase) { "token", "tenant" };
    public int Scenario { get; set; }

    private Avalonia.Media.Imaging.Bitmap? _logo;
    public ResponseAttachment? Attachment => Scenario switch
    {
        5 => new("AppLogo.png", "image/png", "1.20 MB"),
        6 => new("联调报告.pdf", "application/pdf", "602 B"),
        7 => new("联调样例.zip", "application/zip", "432 B"),
        _ => null
    };

    public Avalonia.Media.IImage? GetPreview()
    {
        if (Scenario != 5) return null;
        if (_logo != null) return _logo;
        using var stream = Avalonia.Platform.AssetLoader.Open(new Uri("avares://ApixPress/Assets/AppLogo.png"));
        return _logo = Avalonia.Media.Imaging.Bitmap.DecodeToWidth(stream, 192);
    }

    public void Dispose() => _logo?.Dispose();

    public async Task<string> SaveAttachmentAsync(ResponseAttachment attachment)
    {
        await Pause();
        return "模拟另存为 · 未写入磁盘";
    }
    public long GetBinaryFileLength(string path) =>
        path.EndsWith("已移动.pdf", StringComparison.Ordinal) ? throw new FileNotFoundException() : 602;

    public void SelectSampleFile(ViewModels.RequestConfigTabViewModel config)
    {
        config.RequestBody = Scenario == 3
            ? @"C:\ApixPress-Preview\工程归档与接口联调测试报告-已移动.pdf"
            : @"C:\ApixPress-Preview\工程归档与接口联调测试报告-2026-12-12.pdf";
    }

    public string EnvironmentLabel => "示例项目  /  测试环境";
    public Models.DTOs.ProjectEnvironmentDto Environment => new()
        { Id = "test", Name = "测试环境", BaseUrl = "https://api.example.test", ProjectId = "preview" };
    public string HtmlHeading => "创建成功";
    public string HtmlBody => "已创建测试账号 Lin。";
    public string RequestBody => """
        {
          // 创建测试账号
          "name": "Lin",
          "team": "{{tenant}}"
        }
        """;
    public string Json => """
        {
          "data": {
            "id": 42,
            "name": "Lin",
            "token": "demo-92f1",
            "roles": ["editor", "reader"]
          },
          "success": true
        }
        """;
    public string Raw => """{"data":{"id":42,"name":"Lin","token":"demo-92f1","roles":["editor","reader"]},"success":true}""";
    public string Html => "<article><h1>创建成功</h1><p>已创建测试账号 Lin。</p></article>";
    public string Url => "/api/{{tenant}}/users";
    public string DescribeVariable(string name) => _keys.Contains(name)
        ? "{{" + name + "}}  ·  测试环境  ·  环境变量  ·  ••••••••"
        : "{{" + name + "}}  ·  测试环境  ·  未定义";

    public ResponseField? FieldAt(string text, int offset)
    {
        if (Scenario == 4 || offset < 0 || offset >= text.Length || text.StartsWith('<')) return null;
        foreach (var (key, value) in new[] { ("id", "42"), ("name", "Lin"), ("token", "demo-92f1"),
                     ("editor", "editor"), ("reader", "reader"), ("success", "true") })
        {
            int start = text.IndexOf('"' + key + '"', StringComparison.Ordinal);
            if (start < 0 || offset < start || offset > text.IndexOf(value, start, StringComparison.Ordinal) + value.Length) continue;
            string path = key switch
            {
                "success" => "$.success", "editor" => "$.data.roles[0]", "reader" => "$.data.roles[1]",
                _ => "$.data." + key
            };
            return new(path, key == value ? "" : key, value, true);
        }
        return null;
    }

    public Task CopyAsync(string text) => Task.Delay(220);
    public bool ContainsVariable(string name) => _keys.Contains(name);
    public async Task<string?> SaveVariableAsync(string name, string value, bool overwrite)
    {
        await Pause();
        if (Scenario == 3) return "保存失败，请重试";
        _keys.Add(name);
        return null;
    }

    private static Task Pause() => Task.Delay(Random.Shared.Next(260, 580));

    private readonly InterfaceSummary[] _items =
    [
        new("创建用户", "POST", "/api/{{tenant}}/users", new ObservableCollection<CaseSummary>
        {
            new("正常创建", "正向", "有效的名称和团队编号", "今天  10:26   ·   201   ·   86 ms"),
            new("缺少名称", "反向", "检查必填项提示", "今天  09:58   ·   400   ·   41 ms")
        }),
        new("根据所属团队和用户编号查询用户详细资料、成员权限与账号状态", "GET", "/api/users/:id", new ObservableCollection<CaseSummary>
        {
            new("用户详情", "正向", "读取账号信息", "昨天  17:32   ·   200   ·   52 ms")
        }),
        new("更新资料", "PATCH", "/api/users/:id", new ObservableCollection<CaseSummary>()),
        new("检查资源", "HEAD", "/api/files", new ObservableCollection<CaseSummary>()),
        new("查询可用方法", "OPTIONS", "/api/users", new ObservableCollection<CaseSummary>())
    ];

    public async Task<IReadOnlyList<InterfaceSummary>> GetInterfacesAsync()
    {
        await Pause();
        return Scenario == 2 ? [] : _items;
    }

    public async Task<IReadOnlyList<RunSummary>> GetRunsAsync(InterfaceSummary item, int limit)
    {
        await Pause();
        if (Scenario == 3) throw new InvalidOperationException("历史加载失败，请重试");
        if (item.Method == "HEAD") return [];
        RunSummary[] history = [
            Attachment is { } file
                ? new("今天  10:26", "测试", "200", "86 ms", "", file)
                : new("今天  10:26", "测试", "201", "86 ms", Json),
            new("今天  09:58", "测试", "400", "41 ms", """{"error":"缺少名称"}"""),
            new("昨天  17:32", "开发", "200", "52 ms", Json),
            new("昨天  16:05", "开发", "200", "75 ms", Json)
        ];
        return history.Take(limit).ToArray();
    }

    public async Task<string?> SaveCaseAsync(InterfaceSummary item, CaseSummary draft)
    {
        await Pause();
        if (Scenario == 3) return "保存失败，请重试";
        var cases = (ObservableCollection<CaseSummary>)item.Cases;
        var old = cases.FirstOrDefault(x => x.Name == draft.Name);
        if (old == null) cases.Add(draft);
        else cases[cases.IndexOf(old)] = draft with { LastRun = old.LastRun };
        return null;
    }
}
