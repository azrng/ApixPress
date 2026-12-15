using ApixPress.App.Models.DTOs;
using ApixPress.App.Theming;
using ApixPress.App.ViewModels;
using ApixPress.App.Views.Controls;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace ApixPress.App.Views.Preview;

public partial class WorkbenchPreviewWindow : Window
{
    private readonly FakeWorkbenchToolsService _data = new();
    private ProjectTabViewModel _http = null!;
    private ProjectTabViewModel _quick = null!;
    private ProjectTabViewModel Project => (ProjectTabViewModel)DataContext!;
    private WorkbenchToolsViewModel Tools => Project.Tools!;

    public WorkbenchPreviewWindow() => InitializeComponent();

    internal WorkbenchPreviewWindow(Application application, string? skin) : this()
    {
        new AppSkinPalette(application).Apply(AppSkins.Resolve(skin ?? "classic-dark"), "skin-default");
        var data = new FakeAppearancePreviewData(skin);
        _http = CreateProject(data, true);
        _quick = CreateProject(data, false);
        DataContext = _http;
        WorkspaceTypes.SelectionChanged += async (_, _) =>
        {
            DataContext = WorkspaceTypes.SelectedIndex == 0 ? _http : _quick;
            await RefreshAsync();
        };
        Scenario.SelectionChanged += async (_, _) => await RefreshAsync();
        Update.SelectionChanged += (_, _) => UpdateHint();
        AddHandler(Button.ClickEvent, OnClick, RoutingStrategies.Bubble);
        // 预览不创建正式主窗口，按钮挂载时改用模拟命令。
        _buttonSubscription = Button.LoadedEvent.AddClassHandler<Button>((button, _) =>
        {
            if (GetTopLevel(button) != this) return;
            if (button.Classes.Contains("WorkspaceTreeNodeButton") || button.Classes.Contains("HttpSaveButton")
                || button.Classes.Contains("HttpSendButton") || button.Classes.Contains("BinaryFilePicker"))
            {
                button.Command = new CommunityToolkit.Mvvm.Input.RelayCommand(() => { });
            }
        });
        Closed += (_, _) =>
        {
            _buttonSubscription.Dispose();
            _data.Dispose();
        };
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, OnHover, RoutingStrategies.Tunnel);
        Opened += async (_, _) =>
        {
            UpdateHint();
            await RefreshAsync();
        };
    }

    private ProjectTabViewModel CreateProject(IAppearancePreviewData data, bool http)
    {
        var project = PreviewWorkspaceFactory.Create(data, http);
        var environment = _data.Environment;
        var selected = new ProjectEnvironmentItemViewModel
            { Id = environment.Id, ProjectId = environment.ProjectId, Name = environment.Name, BaseUrl = environment.BaseUrl };
        selected.SetSavedState(environment, []);
        project.EnvironmentPanel.Environments.Add(selected);
        project.EnvironmentPanel.SelectedEnvironment = selected;
        project.Editor.HttpMethods = [.. project.Editor.HttpMethods, "HEAD", "OPTIONS"];
        project.Tools = new WorkbenchToolsViewModel(project, _data);
        project.Editor.SelectedMethod = "POST";
        project.Editor.RequestUrl = http ? _data.Url : "https://api.example.test" + _data.Url;
        project.ConfigTab.GetBinaryFileLength = _data.GetBinaryFileLength;
        project.ConfigTab.SelectedTabIndex = 2;
        project.ConfigTab.RequestBody = _data.RequestBody;
        project.ConfigTab.QueryParameters.Add(new RequestParameterItemViewModel
            { ParameterType = RequestParameterKind.Query, Name = "team", Value = "{{tenant}}", Description = "团队编号" });
        project.ConfigTab.Headers.Add(new RequestParameterItemViewModel
            { ParameterType = RequestParameterKind.Header, Name = "X-Token", Value = "{{token}}", Description = "访问令牌" });
        return project;
    }

    private void UpdateHint()
    {
        UpdateDot.IsVisible = Update.SelectedIndex > 0;
        ToolTip.SetTip(SettingsButton, Update.SelectedIndex switch
        {
            1 => "更新已就绪 · 前往关于页重启安装",
            2 => "更新下载失败 · 前往关于页重试",
            _ => "设置"
        });
    }

    private void ShowSettings(object? sender, RoutedEventArgs e) =>
        Notice.Text = Update.SelectedIndex switch
        {
            1 => "设置 → 关于   ·   更新已就绪，可重启安装",
            2 => "设置 → 关于   ·   下载失败，请重新检查更新",
            _ => "设置 → 关于   ·   已是最新版本"
        };

    private async void Reload(object? sender, RoutedEventArgs e) => await RefreshAsync();

    private async Task RefreshAsync()
    {
        _data.Scenario = Scenario.SelectedIndex;
        var response = Project.ResponseSection;
        response.HasResponse = _data.Scenario != 2;
        response.ShowPlaceholder = !response.HasResponse;
        response.StatusText = "200 OK";
        Notice.Text = "";
        response.Attachment = null;
        if (_data.Scenario == 1) Tools.Response.Show(_data.Html, _data.Html, _data.HtmlHeading, _data.HtmlBody);
        else if (_data.Scenario == 4)
        {
            Tools.Response.Show(_data.Json[..45], _data.Raw[..30]);
            Notice.Text = "当前为截断预览，字段操作不可用";
        }
        else if (_data.Attachment is { } file)
        {
            Tools.Response.Show("", "");
            response.Attachment = new ResponseFileViewModel(file, () => _data.SaveAttachmentAsync(file), _data.GetPreview());
        }
        else Tools.Response.Show(_data.Json, _data.Raw);
        await Tools.LoadAsync();
    }

    private readonly IDisposable? _buttonSubscription;

    private void OnClick(object? sender, RoutedEventArgs e)
    {
        if (e.Source is not Button button) return;
        if (button.Classes.Contains("HttpSaveButton"))
        {
            e.Handled = true;
            if (button.Content as string == "保存用例") Tools.EditCaseCommand.Execute(null);
            else Notice.Text = "预览模式 · 未写入项目";
        }
        else if (button.Classes.Contains("BinaryFilePicker"))
        {
            e.Handled = true;
            _data.SelectSampleFile(Project.ConfigTab);
            Notice.Text = "预览模式 · 已选择模拟文件";
        }
        else if (button.Classes.Contains("HttpSendButton"))
        {
            e.Handled = true;
            Notice.Text = _data.Scenario == 3 ? "JSON 注释未闭合 · 第 2 行" : "模拟发送完成 · JSON 注释已忽略";
        }
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.Key is Key.Left or Key.Right && e.Source is Control { DataContext: ExplorerItemViewModel { HasChildren: true } node })
        {
            node.IsExpanded = e.Key == Key.Right;
            e.Handled = true;
        }
        if (e.Key == Key.Escape)
        {
            if (Tools.Response.EditingVariable) Tools.Response.EditingVariable = false;
            else if (Tools.HistoryResponse.EditingVariable) Tools.HistoryResponse.EditingVariable = false;
            else if (Tools.EditingCase) Tools.EditingCase = false;
            else Tools.CloseDrawerCommand.Execute(null);
            e.Handled = true;
        }
        if (e.Key == Key.Enter && (e.KeyModifiers.HasFlag(KeyModifiers.Control)
            || e.Source is TextBox { Name: "RequestUrlInput" })) e.Handled = true;
        if (e.Key == Key.F1 && e.Source is Visual source) ShowHint(source, true);
    }

    private void OnHover(object? sender, PointerEventArgs e)
    {
        if (e.Source is Visual source) ShowHint(source, false);
    }

    private void ShowHint(Visual source, bool keyboard)
    {
        Control? input = source.FindAncestorOfType<RequestBodyEditor>(true)
            ?? (Control?)source.FindAncestorOfType<TextBox>(true);
        string? text = input switch { TextBox box => box.Text, RequestBodyEditor editor => editor.Text, _ => null };
        if (text == null || input == null) return;
        int start = text.IndexOf("{{", StringComparison.Ordinal);
        if (start < 0) return;
        var end = text.IndexOf("}}", start, StringComparison.Ordinal);
        if (end <= start) return;
        var tip = Tools.VariableHint(text[(start + 2)..end]);
        if (ToolTip.GetTip(input) as string != tip) ToolTip.SetTip(input, tip);
        if (keyboard) Notice.Text = tip;
        else if (!ToolTip.GetIsOpen(input)) ToolTip.SetIsOpen(input, true);
    }
}
