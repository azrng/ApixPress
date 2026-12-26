using System.Xml.Linq;

namespace ApixPress.App.Tests.Views;

public sealed class WorkbenchLayoutTests
{
    [Theory]
    [InlineData("ProjectWorkspaceToolbarView.axaml", "MenuDisplayName")]
    [InlineData("EnvironmentManagerView.axaml", "Name")]
    public void EnvironmentChoices_ShouldShowCompleteNames(string view, string property)
    {
        var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", view));
        var label = document.Descendants().Single(element => element.Name.LocalName == "TextBlock"
            && element.Attribute("Text")?.Value == $"{{Binding {property}}}");
        Assert.Equal("Wrap", label.Attribute("TextWrapping")?.Value);
        Assert.Null(label.Attribute("TextTrimming"));
    }

    [Fact]
    public void TreeTitle_ShouldUseAnIndependentWrappingToolTip()
    {
        var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", "ProjectWorkspaceSidebarView.axaml"));
        var title = document.Descendants().Single(element => HasClass(element, "InterfaceTreeTitle"));
        var tip = title.Descendants().Single(element => element.Name.LocalName == "TextBlock");
        Assert.Equal("{Binding SidebarDisplayText}", tip.Attribute("Text")?.Value);
        Assert.Equal("Wrap", tip.Attribute("TextWrapping")?.Value);
        Assert.Equal("None", tip.Attribute("TextTrimming")?.Value);
    }

    [Fact]
    public void MainWindow_ProjectWorkspaceHost_ShouldCacheWorkspaceViewPerTab()
    {
        var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "MainWindow.axaml"));
        var host = document.Descendants()
            .Single(element => element.Name.LocalName == "ProjectTabHostView"
                && HasClass(element, "ProjectWorkspaceHost"));

        Assert.Equal("Stretch", host.Attribute("HorizontalAlignment")?.Value);
        Assert.Equal("Stretch", host.Attribute("VerticalAlignment")?.Value);
        Assert.Equal("{Binding HasActiveProjectTab}", host.Attribute("IsVisible")?.Value);

        // 视图由 ProjectTabHostView 代码按 ActiveProjectTab 缓存复用，XAML 不允许回到 ContentTemplate 整树重建
        Assert.DoesNotContain(
            document.Descendants(),
            element => element.Name.LocalName == "ContentControl.ContentTemplate");
        Assert.DoesNotContain(
            document.Descendants(),
            element => element.Name.LocalName == "ItemsControl"
                && HasClass(element, "ProjectWorkspaceHost"));
    }

    [Theory]
    [InlineData("HttpInterfaceWorkbenchView.axaml")]
    [InlineData("QuickRequestWorkbenchView.axaml")]
    public void WorkbenchSplitter_ShouldResizeOnlyConfigAndResponseRows(string fileName)
    {
        var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", fileName));
        var splitter = document.Descendants()
            .Single(element => element.Name.LocalName == "GridSplitter"
                && HasClass(element, "HttpWorkbenchSplitter"));

        var splitterHost = splitter.Parent;

        Assert.NotNull(splitterHost);
        Assert.Equal("Grid", splitterHost!.Name.LocalName);
        var rowDefinitions = splitterHost.Elements()
            .Single(element => element.Name.LocalName == "Grid.RowDefinitions")
            .Elements()
            .Where(element => element.Name.LocalName == "RowDefinition")
            .ToArray();

        Assert.Equal(3, rowDefinitions.Length);
        Assert.Equal("*", rowDefinitions[0].Attribute("Height")?.Value);
        Assert.Equal("170", rowDefinitions[0].Attribute("MinHeight")?.Value);
        Assert.Equal("{Binding ConfigTab.ConfigPanelMaxHeight}", rowDefinitions[0].Attribute("MaxHeight")?.Value);
        Assert.Equal("6", rowDefinitions[1].Attribute("Height")?.Value);
        Assert.Equal("*", rowDefinitions[2].Attribute("Height")?.Value);
        Assert.Equal("332", rowDefinitions[2].Attribute("MinHeight")?.Value);
    }

    [Theory]
    [InlineData("HttpInterfaceWorkbenchView.axaml")]
    [InlineData("QuickRequestWorkbenchView.axaml")]
    public void WorkbenchConfigCard_ShouldMergeUrlRowWithConfigTabs(string fileName)
    {
        var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", fileName));
        var configCard = document.Descendants()
            .Single(element => element.Name.LocalName == "Border" && HasClass(element, "HttpWorkbenchConfigCard"));

        Assert.Contains(
            configCard.Descendants(),
            element => element.Name.LocalName == "HttpRequestUrlRowView");
        Assert.Contains(
            configCard.Descendants(),
            element => element.Name.LocalName == "TabControl" && HasClass(element, "HttpRequestTabs"));
    }

    [Fact]
    public void HttpCaseSave_ShouldUseNamingDialogInsteadOfInlineNameInput()
    {
        var requestRow = XDocument.Load(FindSourceFile(
            "src", "ApixPress.App", "Views", "Controls", "HttpRequestUrlRowView.axaml"));
        Assert.DoesNotContain(
            requestRow.Descendants(),
            element => element.Name.LocalName == "TextBox" && HasClass(element, "HttpCaseNameInput"));

        var dialog = XDocument.Load(FindSourceFile(
            "src", "ApixPress.App", "Views", "Controls", "HttpCaseSaveDialogView.axaml"));
        // 弹窗内容视图的 DataContext 即用例保存 VM，弹窗 chrome（遮罩/标题/关闭）由 Ursa StandardDialogControl 提供
        Assert.Contains(
            dialog.Descendants(),
            element => element.Name.LocalName == "TextBox"
                && (element.Attribute("Text")?.Value ?? string.Empty)
                    .Contains("{Binding DraftName}", StringComparison.Ordinal));
        Assert.Contains(
            dialog.Descendants(),
            element => element.Name.LocalName == "Button"
                && (element.Attribute("Command")?.Value ?? string.Empty)
                    .Contains("{Binding ConfirmSaveCommand}", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("HttpInterfaceWorkbenchView.axaml")]
    [InlineData("QuickRequestWorkbenchView.axaml")]
    public void ResponseBody_ShouldRenderInsideCodeCardWithVirtualizedEditor(string fileName)
    {
        var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", fileName));
        var bodyEditor = document.Descendants()
            .Single(element => element.Name.LocalName == "ResponseBodyEditor"
                 && element.Attribute("BodyViewState")?.Value == "{Binding ResponseSection.BodyViewState}");

        var bodyCard = bodyEditor.Ancestors().First(element => HasClass(element, "HttpResponseBodyCard"));
        Assert.NotNull(bodyCard);

        // 回归守卫：Body 查看器必须保持 AvaloniaEdit 可视区排版，不得回到 SelectableTextBlock 整页构建
        Assert.DoesNotContain(
            bodyCard.Descendants(),
            element => HasClass(element, "HttpResponseBodyViewer"));
    }

    [Fact]
    public void MainWindowTitleBar_ShouldHostWorkspaceToolbarInTitleBar()
    {
        var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", "MainWindowTitleBarView.axaml"));
        var toolbarHost = document.Descendants()
            .Single(element => element.Name.LocalName == "Border"
                && element.Elements().Any(child => child.Name.LocalName == "ProjectWorkspaceToolbarView"));

        Assert.Equal("{Binding HasActiveProjectTab}", toolbarHost.Attribute("IsVisible")?.Value);
        Assert.Equal(
            "{Binding ActiveProjectTab}",
            toolbarHost.Elements().Single(element => element.Name.LocalName == "ProjectWorkspaceToolbarView")
                .Attribute("DataContext")?.Value);
    }

    [Fact]
    public void Workspaces_ShouldNotEmbedStandaloneWorkspaceToolbar()
    {
        foreach (var fileName in new[]
                 {
                     "RequestEditorWorkspaceView.axaml",
                     "ProjectInterfaceRootWorkspaceView.axaml",
                     "WorkspaceLandingView.axaml"
                 })
        {
            var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", fileName));
            Assert.DoesNotContain(
                document.Descendants(),
                element => element.Name.LocalName == "ProjectWorkspaceToolbarView");
        }
    }

    [Fact]
    public void RequestTabs_ShouldKeepPrimaryForegroundWhenSelected()
    {
        var styles = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Assets", "Styles", "WorkspaceEditorStyles.axaml"));
        var selectedTabStyle = styles.Descendants()
            .Single(element => element.Name.LocalName == "Style"
                && element.Attribute("Selector")?.Value == "TabControl.HttpRequestTabs TabItem:selected");

        var foreground = selectedTabStyle.Elements()
            .Single(element => element.Name.LocalName == "Setter"
                && element.Attribute("Property")?.Value == "Foreground")
            .Attribute("Value")?.Value;

        Assert.Equal("{StaticResource Brush.Text.Primary}", foreground);
    }

    [Fact]
    public void InterfaceRootWorkspace_ShouldUseFullWidthWorkbenchTable()
    {
        var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", "ProjectInterfaceRootWorkspaceView.axaml"));

        var rootLayout = document.Root?.Elements().SingleOrDefault();
        Assert.NotNull(rootLayout);
        Assert.Equal("Grid", rootLayout!.Name.LocalName);
        // 工具栏并入标题栏后，根目录工作区不再需要工具栏行
        Assert.Equal("*", rootLayout.Attribute("RowDefinitions")?.Value);
        Assert.Null(rootLayout.Attribute("RowSpacing"));
        Assert.DoesNotContain(
            (rootLayout.Attribute("Classes")?.Value ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries),
            className => className is "PanelCard" or "ProjectWorkspaceCanvas");

        Assert.Contains(
            document.Descendants(),
            element => element.Name.LocalName == "Border"
                && HasClass(element, "InterfaceRootWorkbenchSurface"));
        Assert.Contains(
            document.Descendants(),
            element => element.Name.LocalName == "Border"
                && HasClass(element, "InterfaceRootAuthWorkbench"));
        Assert.DoesNotContain(
            document.Descendants(),
            element => element.Name.LocalName == "Border"
                && HasClass(element, "ProjectWorkspaceSettingsCard")
                && HasClass(element, "InterfaceRootAuthPanel"));
        Assert.DoesNotContain(
            document.Descendants(),
            element => element.Name.LocalName == "Border"
                && HasClass(element, "InterfaceRootAllPanel"));

        var styles = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Assets", "Styles", "WorkspaceEditorStyles.axaml"));
        var authPanelStyle = styles.Descendants()
            .SingleOrDefault(element => element.Name.LocalName == "Style"
                && element.Attribute("Selector")?.Value == "Border.InterfaceRootAuthPanel");

        Assert.Null(authPanelStyle);
        Assert.Contains(
            styles.Descendants(),
            element => element.Name.LocalName == "Style"
                && element.Attribute("Selector")?.Value == "Border.InterfaceRootAuthWorkbench");
    }

    [Fact]
    public void ProjectSettings_ShouldExposeIndependentRequestCaseDeliveryActions()
    {
        var settings = XDocument.Load(FindSourceFile(
            "src", "ApixPress.App", "Views", "Controls", "ProjectSettingsWorkspaceView.axaml"));

        Assert.Contains(
            settings.Descendants().Where(element => element.Name.LocalName == "Button"),
            element => element.Attribute("Command")?.Value == "{Binding Import.Delivery.OpenImportCommand}");
        Assert.Contains(
            settings.Descendants().Where(element => element.Name.LocalName == "Button"),
            element => element.Attribute("Command")?.Value == "{Binding Import.Delivery.OpenExportCommand}");

        var deliveryDialog = XDocument.Load(FindSourceFile(
            "src", "ApixPress.App", "Views", "Controls", "RequestCaseDeliveryDialogView.axaml"));
        Assert.Contains(
            deliveryDialog.Descendants().Where(element => element.Name.LocalName == "CheckBox"),
            element => (element.Attribute("IsChecked")?.Value ?? string.Empty).Contains("IsSelected", StringComparison.Ordinal));
        Assert.Contains(
            deliveryDialog.Descendants().Where(element => element.Name.LocalName == "ComboBox"),
            element => (element.Attribute("SelectedItem")?.Value ?? string.Empty).Contains("SelectedAction", StringComparison.Ordinal));
    }

    [Fact]
    public void ProjectSettings_ExportCard_ShouldExposeThreeFormatsAndBackupScopes()
    {
        var settings = XDocument.Load(FindSourceFile(
            "src", "ApixPress.App", "Views", "Controls", "ProjectSettingsWorkspaceView.axaml"));

        // 三格式切换按钮，各带格式 token 参数
        var formatToggles = settings.Descendants()
            .Where(element => element.Name.LocalName == "ToggleButton"
                && element.Attribute("Command")?.Value == "{Binding Import.SelectExportFormatCommand}")
            .ToList();
        Assert.Equal(3, formatToggles.Count);
        Assert.Contains(formatToggles, element => element.Attribute("CommandParameter")?.Value == "backup");
        Assert.Contains(formatToggles, element => element.Attribute("CommandParameter")?.Value == "html");
        Assert.Contains(formatToggles, element => element.Attribute("CommandParameter")?.Value == "markdown");

        // 备份四项范围勾选只出现在备份面板内
        var backupPanel = settings.Descendants()
            .Single(element => element.Name.LocalName == "StackPanel"
                && element.Attribute("IsVisible")?.Value == "{Binding Import.IsBackupExportFormat}");
        var scopeFlags = new[]
        {
            "Import.ExportIncludeInterfaces",
            "Import.ExportIncludeRequestCases",
            "Import.ExportIncludeEnvironments",
            "Import.ExportIncludeRequestHistory"
        };
        foreach (var scopeFlag in scopeFlags)
        {
            Assert.Contains(
                backupPanel.Descendants().Where(element => element.Name.LocalName == "CheckBox"),
                element => element.Attribute("IsChecked")?.Value == "{Binding " + scopeFlag + "}");
        }

        // 每个格式面板都有自己的导出按钮，动作文案随格式变化
        var exportButtons = settings.Descendants()
            .Where(element => element.Name.LocalName == "Button"
                && element.Attribute("Command")?.Value == "{Binding Import.ExportProjectDataCommand}")
            .ToList();
        Assert.Equal(3, exportButtons.Count);
        Assert.All(exportButtons, element =>
            Assert.Equal("{Binding Import.ExportActionButtonText}", element.Attribute("Content")?.Value));
    }

    [Fact]
    public void ProjectWorkspace_ShouldStretchLoadingHostAndMainGrid()
    {
        var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", "ProjectWorkspaceView.axaml"));
        var loadingContainer = document.Descendants()
            .Single(element => element.Name.LocalName == "LoadingContainer");
        var mainGrid = loadingContainer.Elements()
            .Single(element => element.Name.LocalName == "Grid");

        Assert.Equal("Stretch", loadingContainer.Attribute("HorizontalAlignment")?.Value);
        Assert.Equal("Stretch", loadingContainer.Attribute("VerticalAlignment")?.Value);
        Assert.Equal("Stretch", loadingContainer.Attribute("HorizontalContentAlignment")?.Value);
        Assert.Equal("Stretch", loadingContainer.Attribute("VerticalContentAlignment")?.Value);
        Assert.Equal("Stretch", mainGrid.Attribute("HorizontalAlignment")?.Value);
        Assert.Equal("Stretch", mainGrid.Attribute("VerticalAlignment")?.Value);
        Assert.Equal("0", mainGrid.Attribute("MinWidth")?.Value);
        Assert.Equal("0", mainGrid.Attribute("MinHeight")?.Value);
    }

    [Fact]
    public void QuickRequestWorkbench_ShouldCreateSharedConfigurationViewsOnSelection()
    {
        var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", "QuickRequestWorkbenchView.axaml"));
        var source = File.ReadAllText(FindSourceFile("src", "ApixPress.App", "Views", "Controls", "QuickRequestWorkbenchView.axaml.cs"));
        var requestTabs = document.Descendants().Single(element => element.Name.LocalName == "TabControl" && HasClass(element, "HttpRequestTabs"));

        Assert.Contains("RequestTabs.SelectionChanged += OnRequestTabSelectionChanged", source);
        Assert.Contains("RequestTabs.SelectedItem is not TabItem { Content: null }", source);
        Assert.Contains("new HttpInterfaceParamsTabView()", source);
        Assert.Contains("new HttpInterfaceQueryTabView()", source);
        Assert.Contains("new HttpInterfaceBodyTabView()", source);
        Assert.Contains("new HttpInterfaceHeadersTabView()", source);
        Assert.All(requestTabs.Elements(), tab => Assert.All(tab.Elements(), child => Assert.Equal("TabItem.Header", child.Name.LocalName)));
        Assert.DoesNotContain(document.Descendants(), element => element.Name.LocalName == "Border" && HasClass(element, "HttpRequestTableHeader"));
    }

    [Fact]
    public void HttpInterfaceHeadersTab_HeaderNameShouldOfferBuiltInSuggestions()
    {
        var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", "HttpInterfaceHeadersTabView.axaml"));

        // T124：Header 名 = 内置常用请求头候选 + 自由输入；Text 仍双向绑定 Name，包含匹配，空输入也能展开全部候选
        var headerName = document.Descendants()
            .Single(element => element.Name.LocalName == "AutoCompleteBox" && HasClass(element, "HeaderNameInput"));
        Assert.Equal("1", headerName.Attribute("Grid.Column")?.Value);
        Assert.Equal("{Binding Name, Mode=TwoWay}", headerName.Attribute("Text")?.Value);
        Assert.Equal("{x:Static helpers:CommonRequestHeaders.Names}", headerName.Attribute("ItemsSource")?.Value);
        Assert.Equal("Contains", headerName.Attribute("FilterMode")?.Value);
        Assert.Equal("0", headerName.Attribute("MinimumPrefixLength")?.Value);

        // 空输入点击展开、新增行聚焦由 code-behind 挂接，依赖 x:Name 定位
        var xName = XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml");
        Assert.Contains(document.Descendants(), element => element.Name.LocalName == "Button"
            && element.Attribute(xName)?.Value == "AddHeaderButton");
        Assert.Contains(document.Descendants(), element => element.Name.LocalName == "ListBox"
            && element.Attribute(xName)?.Value == "HeaderList"
            && element.Attribute("KeyboardNavigation.TabNavigation")?.Value == "Continue");

        // Semi 内部 TextBox 拿不到外层 Classes：必须经 ClassHelper 透传表格输入样式，外观与同行其他单元格一致
        var styles = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Assets", "Styles", "WorkspaceEditorStyles.axaml"));
        var popup = styles.Descendants().Single(element =>
            element.Attribute("Selector")?.Value == "AutoCompleteBox.HeaderNameInput /template/ Popup#PART_Popup");
        Assert.Contains(popup.Elements(), setter => setter.Attribute("Property")?.Value == "OverlayDismissEventPassThrough"
            && setter.Attribute("Value")?.Value == "True");
        var passthrough = styles.Descendants().Single(element => element.Name.LocalName == "Style"
            && element.Attribute("Selector")?.Value == "AutoCompleteBox.HeaderNameInput /template/ TextBox#PART_TextBox");
        Assert.Contains(passthrough.Elements(), setter => setter.Attribute("Property")?.Value == "iri:ClassHelper.Classes"
            && setter.Attribute("Value")?.Value == "ParameterInput HttpTableInput");
    }

    [Fact]
    public void HttpInterfaceBodyTab_ShouldReserveSpaceForTheActiveEditor()
    {
        var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", "HttpInterfaceBodyTabView.axaml"));
        var contentHost = document.Descendants()
            .Single(element => element.Name.LocalName == "Grid" && HasClass(element, "HttpBodyContentHost"));

        // 模式选择与提示合并为一行后，内容宿主位于第 1 行并占满剩余空间
        Assert.Equal("1", contentHost.Attribute("Grid.Row")?.Value);

        // 工具行按原型 body-modes 单行排布：芯片 Auto + 提示 *（省略号）+ 操作按钮 Auto，不再拆两行
        var toolbarGrid = document.Descendants()
            .Single(element => element.Name.LocalName == "SelectionList"
                && HasClass(element, "HttpBodyModeSelector")).Parent;
        Assert.NotNull(toolbarGrid);
        Assert.Equal("Auto,*,Auto", toolbarGrid.Attribute("ColumnDefinitions")?.Value);
        Assert.Null(toolbarGrid.Attribute("RowDefinitions"));
        var hint = document.Descendants()
            .Single(element => element.Name.LocalName == "TextBlock" && HasClass(element, "HttpBodyModeHintText"));
        Assert.Equal("1", hint.Attribute("Grid.Column")?.Value);
        Assert.Null(hint.Attribute("Grid.Row"));

        // 宿主最小高必须留在紧凑面板预算内（288 - URL行/页签行/边距/选择器 ≈ 剩 128），
        // 超预算会触发 Grid 亏空排列，空态向上叠住选择器行（T057 回归守卫）
        var styles = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Assets", "Styles", "WorkspaceEditorStyles.axaml"));
        var hostStyle = styles.Descendants().Single(element => element.Name.LocalName == "Style"
            && element.Attribute("Selector")?.Value == "Grid.HttpBodyContentHost");
        var minHeight = double.Parse(hostStyle.Elements()
            .Single(element => element.Name.LocalName == "Setter" && element.Attribute("Property")?.Value == "MinHeight")
            .Attribute("Value")?.Value ?? "0");
        Assert.True(minHeight <= 128, $"HttpBodyContentHost MinHeight={minHeight} 超出紧凑面板可用高度");
    }

    [Fact]
    public void RequestHistoryDetail_ShouldStretchLoadingHostAndContentGrid()
    {
        var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", "RequestHistoryDetailView.axaml"));
        var loadingContainer = document.Descendants()
            .Single(element => element.Name.LocalName == "LoadingContainer");
        var contentGrid = loadingContainer.Elements()
            .Single(element => element.Name.LocalName == "Grid");

        Assert.Equal("Stretch", loadingContainer.Attribute("HorizontalAlignment")?.Value);
        Assert.Equal("Stretch", loadingContainer.Attribute("VerticalAlignment")?.Value);
        Assert.Equal("Stretch", loadingContainer.Attribute("HorizontalContentAlignment")?.Value);
        Assert.Equal("Stretch", loadingContainer.Attribute("VerticalContentAlignment")?.Value);
        Assert.Equal("Stretch", contentGrid.Attribute("HorizontalAlignment")?.Value);
        Assert.Equal("Stretch", contentGrid.Attribute("VerticalAlignment")?.Value);
        Assert.Equal("0", contentGrid.Attribute("MinWidth")?.Value);
        Assert.Equal("0", contentGrid.Attribute("MinHeight")?.Value);
    }

    [Fact]
    public void RequestEditor_ShouldSeparateInterfaceContextFromRequestExecution()
    {
        var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", "RequestEditorWorkspaceView.axaml"));
        var contextBar = document.Descendants()
            .Single(element => element.Name.LocalName == "Border" && HasClass(element, "HttpEditorContextBar"));
        var contextGrid = contextBar.Elements()
            .Single(element => element.Name.LocalName == "Grid");

        // 模式上下文移到接口名后，并追加保存状态 chip，保持单行展示。
        Assert.Equal("Auto,*,Auto,Auto,Auto", contextGrid.Attribute("ColumnDefinitions")?.Value);
        Assert.Contains(
            contextGrid.Descendants(),
            element => element.Name.LocalName == "TextBox"
                && element.Attribute("Grid.Column")?.Value == "1"
                && HasClass(element, "HttpEditorTitleInput"));
        Assert.Contains(
            contextGrid.Descendants(),
            element => element.Name.LocalName == "Border"
                && HasClass(element, "HttpEditorContextChip")
                && element.Attribute("Grid.Column")?.Value == "2"
                && element.Descendants().Any(child => child.Name.LocalName == "TextBlock"
                    && child.Attribute("Text")?.Value == "{Binding Editor.CurrentHttpCaseContextText}"));
        Assert.Contains(
            contextGrid.Descendants(),
            element => element.Name.LocalName == "Border"
                && HasClass(element, "HttpEditorSaveStateChip")
                && element.Attribute("Grid.Column")?.Value == "3"
                && element.Descendants().Any(child => child.Name.LocalName == "TextBlock"
                    && child.Attribute("Text")?.Value == "{Binding Editor.CurrentHttpSaveStateText}"));
        Assert.Contains(
            contextGrid.Descendants(),
            element => element.Name.LocalName == "Border" && HasClass(element, "HttpEditorModeBar"));
        Assert.Contains(
            contextGrid.Descendants(),
            element => element.Name.LocalName == "Button"
                && HasClass(element, "HttpCodeIconButton")
                && element.Attribute("Grid.Column")?.Value == "4");
    }

    [Fact]
    public void RequestHistoryViews_ShouldUseSelectionDrivenPreviewAndContinueAction()
    {
        var sidebar = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", "ProjectWorkspaceSidebarView.axaml"));
        var historyList = sidebar.Descendants()
            .Single(element => element.Name.LocalName == "ListBox" && HasClass(element, "HistoryListBox"));

        Assert.Equal("{Binding HistoryPanel.SelectedHistoryItem, Mode=TwoWay}", historyList.Attribute("SelectedItem")?.Value);
        Assert.DoesNotContain(
            sidebar.Descendants(),
            element => element.Name.LocalName == "Button" && element.Attribute("Content")?.Value == "转存");

        var detail = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", "RequestHistoryDetailView.axaml"));
        Assert.Contains(
            detail.Descendants(),
            element => element.Name.LocalName == "Border" && HasClass(element, "HistoryRequestDetailCard"));
        Assert.Contains(
            detail.Descendants(),
            element => element.Name.LocalName == "Button"
                && element.Attribute("Content")?.Value == "继续请求"
                && element.Attribute("CommandParameter")?.Value == "{Binding HistoryPanel.SelectedHistoryItem}");
    }

    [Fact]
    public void ProjectWorkspaceSidebar_ShouldUseACompactTwoLevelCatalogHierarchy()
    {
        var sidebar = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", "ProjectWorkspaceSidebarView.axaml"));

        Assert.Contains(sidebar.Descendants(), element => element.Name.LocalName == "Border"
            && HasClass(element, "ProjectSidebarQuickSectionCard"));

        // 数据模型 / 组件库为无内容的占位目录，已按产品决策移除，不允许回归
        Assert.DoesNotContain(sidebar.Descendants(), element => element.Name.LocalName == "ToggleButton"
            && HasClass(element, "ProjectSidebarSecondaryCatalogButton"));
        Assert.DoesNotContain(sidebar.DescendantNodes().OfType<System.Xml.Linq.XText>(),
            element => element.Value.Contains("数据模型") || element.Value.Contains("组件库"));

        var styles = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Assets", "Styles", "WorkspaceSidebarStyles.axaml"));
        Assert.Contains(styles.Descendants(), element => element.Name.LocalName == "Style"
            && element.Attribute("Selector")?.Value == "Border.ProjectSidebarQuickSectionCard");
    }

    [Fact]
    public void EnvironmentManager_ShowsVariableValuesWithoutVisibilityToggle()
    {
        var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", "EnvironmentManagerView.axaml"));
        var value = Assert.Single(document.Descendants(), element => element.Name.LocalName == "TextBox"
            && element.Attribute("Text")?.Value == "{Binding Value}");
        Assert.Null(value.Attribute("PasswordChar"));
        Assert.Null(value.Attribute("RevealPassword"));
        Assert.DoesNotContain(document.Descendants(), element => element.Attribute("Content")?.Value == "显示变量值");
    }

    [Fact]
    public void EnvironmentManager_SeparatesEditingSelectionFromRequestEnvironment()
    {
        var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", "EnvironmentManagerView.axaml"));
        var environments = document.Descendants().Single(element => element.Name.LocalName == "ListBox");
        Assert.Equal("{Binding EditingEnvironment, Mode=TwoWay}", environments.Attribute("SelectedItem")?.Value);
        Assert.Contains(document.Descendants(), element => element.Name.LocalName == "Button"
            && element.Attribute("Command")?.Value == "{Binding ActivateCommand}");
        var save = Assert.Single(document.Descendants(), element => HasClass(element, "DialogPrimaryButton"));
        Assert.Equal("{Binding SaveCommand}", save.Attribute("Command")?.Value);
        Assert.Contains(document.Descendants(), element => element.Name.LocalName == "KeyBinding"
            && element.Attribute("Gesture")?.Value == "Ctrl+S"
            && element.Attribute("Command")?.Value == save.Attribute("Command")?.Value);
        Assert.Contains(document.Descendants(), element => element.Name.LocalName == "Button"
            && element.Attribute("Command")?.Value == "{Binding SaveAllCommand}");
        Assert.Contains(document.Descendants(), element => element.Name.LocalName == "PopConfirm"
            && element.Attribute("ConfirmCommand")?.Value == "{Binding RemoveEnvironmentCommand}");
    }

    [Fact]
    public void ProjectWorkspaceSidebar_QuickRequestArea_ShouldUseVirtualizedListBox()
    {
        var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", "ProjectWorkspaceSidebarView.axaml"));

        // 快捷请求是扁平列表：TreeView 默认面板不虚拟化（有 MaxHeight 也全量实例化），必须走 ListBox+VSP
        Assert.DoesNotContain(document.Descendants(), element => element.Name.LocalName == "TreeView");

        var quickList = document.Descendants()
            .Single(element => element.Name.LocalName == "ListBox" && HasClass(element, "QuickRequestSidebarTree"));
        Assert.Equal("{Binding Catalog.QuickRequestTreeItems}", quickList.Attribute("ItemsSource")?.Value);
        Assert.Contains(
            quickList.Descendants(),
            element => element.Name.LocalName == "VirtualizingStackPanel");
    }

    [Fact]
    public void UseCasesDrawerView_CaseList_ShouldVirtualizeInsideOwnViewport()
    {
        var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", "UseCasesDrawerView.axaml"));

        // 用例列表自身提供 ScrollViewer+VSP 并占据有界行（Grid * 行），不再外层整页滚动导致全量实例化
        var caseList = document.Descendants()
            .Single(element => element.Name.LocalName == "ItemsControl"
                && (element.Attribute("ItemsSource")?.Value ?? string.Empty).Contains("CurrentInterfaceCaseItems"));
        Assert.Contains(
            caseList.Descendants(),
            element => element.Name.LocalName == "VirtualizingStackPanel");
        Assert.Contains(
            caseList.Descendants(),
            element => element.Name.LocalName == "ScrollViewer");
        Assert.Equal("3", caseList.Attribute("Grid.Row")?.Value);
        Assert.DoesNotContain(
            document.Descendants(),
            element => element.Name.LocalName == "ScrollViewer" && element.Parent?.Name.LocalName == "UserControl");
    }

    [Fact]
    public void MainWindow_StatusBar_ShouldHostStatusMessageChannel()
    {
        var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "MainWindow.axaml"));

        // StatusMessage 通道的宿主：底部状态栏必须存在并绑定消息，否则保存/校验反馈全部不可见
        var statusBar = document.Descendants()
            .Single(element => element.Name.LocalName == "Border" && HasClass(element, "MainStatusBar"));
        Assert.Equal("2", statusBar.Attribute("Grid.Row")?.Value);

        var messageText = statusBar.Descendants()
            .Single(element => element.Name.LocalName == "TextBlock");
        Assert.Equal("{Binding StatusMessage}", messageText.Attribute("Text")?.Value);

        // 弹窗宿主横跨标题栏/内容/状态栏三行，防止状态栏行裁剪弹窗
        var dialogHost = document.Descendants()
            .Single(element => element.Name.LocalName == "OverlayDialogHost");
        Assert.Equal("3", dialogHost.Attribute("Grid.RowSpan")?.Value);
    }

    [Fact]
    public void DialogInteraction_AssistantShouldBeWiredIntoDialogServiceAndDangerConfirmExcluded()
    {
        // 弹层键盘交互（ESC/初始焦点/Enter 提交）必须在 DialogService 统一挂载，而非逐弹窗实现
        var dialogServiceSource = File.ReadAllText(FindSourceFile(
            "src", "ApixPress.App", "Services", "Implementations", "DialogService.cs"));
        Assert.Contains("DialogInteractionAssistant.Attach", dialogServiceSource);

        // 覆盖确认是破坏性操作：内容标 DialogNoDefaultSubmit 禁用 Enter 默认提交
        var overwriteConfirm = XDocument.Load(FindSourceFile(
            "src", "ApixPress.App", "Views", "Controls", "ImportOverwriteConfirmDialogView.axaml"));
        Assert.Contains(
            overwriteConfirm.Descendants(),
            element => HasClass(element, "DialogNoDefaultSubmit"));
    }

    [Theory]
    [InlineData("HttpInterfaceWorkbenchView.axaml")]
    [InlineData("QuickRequestWorkbenchView.axaml")]
    public void WorkbenchResponseHead_ShouldRenderMetaBadgesAfterStatusBadge(string fileName)
    {
        var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", fileName));

        // T123 徽标组：状态徽标后依次为耗时/大小/内容类型三枚中性等宽徽标（7 列布局，Light Tertiary 灰系）
        var headGrid = document.Descendants()
            .Single(element => element.Name.LocalName == "Grid"
                && element.Attribute("ColumnDefinitions")?.Value.Split(',').Length == 7
                && element.Descendants().Count(child => child.Name.LocalName == "Badge") == 4);

        var metaBadges = headGrid.Descendants()
            .Where(element => element.Name.LocalName == "Badge"
                && element.Attribute(XName.Get("ClassHelper.Classes", "https://irihi.tech/shared"))?.Value == "Light Tertiary")
            .ToArray();
        Assert.Equal(3, metaBadges.Length);
        Assert.All(metaBadges, badge =>
        {
            Assert.Equal("{StaticResource Font.Monospace}", badge.Attribute("FontFamily")?.Value);
            Assert.Equal("12", badge.Attribute("BadgeFontSize")?.Value);
        });
        Assert.Equal("{Binding ResponseSection.DurationText}", metaBadges[0].Attribute("Header")?.Value);
        Assert.Equal("{Binding ResponseSection.SizeText}", metaBadges[1].Attribute("Header")?.Value);
        Assert.Equal("{Binding ResponseSection.ContentTypeText}", metaBadges[2].Attribute("Header")?.Value);
        Assert.Equal("{Binding ResponseSection.HasContentTypeText}", metaBadges[2].Attribute("IsVisible")?.Value);

        // 状态徽标之后、内容类型徽标之前（列 3/4/5），复制按钮右移到列 6
        Assert.Equal("3", metaBadges[0].Attribute("Grid.Column")?.Value);
        Assert.Equal("4", metaBadges[1].Attribute("Grid.Column")?.Value);
        Assert.Equal("5", metaBadges[2].Attribute("Grid.Column")?.Value);
        var copyButton = headGrid.Descendants()
            .Single(element => element.Name.LocalName == "Button" && HasClass(element, "HttpResponseCopyButton"));
        Assert.Equal("6", copyButton.Attribute("Grid.Column")?.Value);
    }

    [Theory]
    [InlineData("HttpInterfaceWorkbenchView.axaml")]
    [InlineData("QuickRequestWorkbenchView.axaml")]
    public void WorkbenchSplitter_ShouldExposeNameForDoubleClickReset(string fileName)
    {
        var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", fileName));

        // T123 双击重置：code-behind 经 WorkbenchSplitterReset.Attach 挂接，依赖 x:Name 定位
        var splitter = document.Descendants()
            .Single(element => element.Name.LocalName == "GridSplitter"
                && HasClass(element, "HttpWorkbenchSplitter"));
        Assert.Equal("WorkbenchSplitter", splitter.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml"))?.Value);
    }

    [Theory]
    [InlineData("HttpInterfaceWorkbenchView.axaml")]
    [InlineData("QuickRequestWorkbenchView.axaml")]
    public void WorkbenchResponseCopyMenu_ShouldOfferBodyHeadersAndCurl(string fileName)
    {
        var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", fileName));

        // 响应头部行尾复制按钮 + MenuFlyout 三项；Command 必须走 DataContext 路径（Flyout 内 $parent 查找断链）
        var copyButton = document.Descendants()
            .Single(element => element.Name.LocalName == "Button" && HasClass(element, "HttpResponseCopyButton"));
        Assert.Equal("{Binding ResponseSection.HasResponse}", copyButton.Parent?.Attribute("IsVisible")?.Value);

        var menuItems = copyButton.Descendants()
            .Where(element => element.Name.LocalName == "MenuItem")
            .ToArray();
        Assert.Contains(menuItems, item => item.Attribute("Header")?.Value == "{Binding ResponseSection.CopyBodyLabel}"
            && item.Attribute("Command")?.Value == "{Binding Editor.CopyResponseBodyCommand}"
            && item.Attribute("CommandParameter")?.Value == "{Binding ResponseSection}");
        Assert.Contains(menuItems, item => item.Attribute("Header")?.Value == "复制 Headers"
            && item.Attribute("Command")?.Value == "{Binding Editor.CopyResponseHeadersCommand}"
            && item.Attribute("CommandParameter")?.Value == "{Binding ResponseSection}");
        Assert.Contains(menuItems, item => item.Attribute("Header")?.Value == "复制本次请求为 cURL"
            && item.Attribute("Command")?.Value == "{Binding Editor.CopyResponseCurlCommand}"
            && item.Attribute("CommandParameter")?.Value == "{Binding ResponseSection}");
    }

    [Theory]
    [InlineData("HttpInterfaceWorkbenchView.axaml")]
    [InlineData("QuickRequestWorkbenchView.axaml")]
    public void WorkbenchFailureBanner_ShouldOfferRetryAndSelectableErrorText(string fileName)
    {
        var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", fileName));
        var banner = document.Descendants()
            .Single(element => HasClass(element, "HttpResponseNoticeBanner"));

        // 错误文本必须可选中复制（SelectableTextBlock），失败/5xx 横幅挂重试按钮
        var noticeText = banner.Descendants()
            .Single(element => element.Name.LocalName == "SelectableTextBlock" && HasClass(element, "HttpResponseNoticeText"));
        Assert.Equal("{Binding ResponseSection.CompletedNoticeText}", noticeText.Attribute("Text")?.Value);

        var retryButton = banner.Descendants()
            .Single(element => element.Name.LocalName == "Button" && HasClass(element, "HttpResponseNoticeRetryButton"));
        Assert.Equal("{Binding ResponseSection.CanRetryRequest}", retryButton.Attribute("IsVisible")?.Value);
        Assert.Equal("{Binding SendRequestCommand}", retryButton.Attribute("Command")?.Value);
    }

    [Fact]
    public void HistoryDetailView_ResponseCopyAndBannerRetry_ShouldTargetSelectedHistory()
    {
        var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", "RequestHistoryDetailView.axaml"));

        // 历史详情的复制目标必须是所选记录的响应区，且不提供依赖编辑器状态的 cURL 项
        var copyButton = document.Descendants()
            .Single(element => element.Name.LocalName == "Button" && HasClass(element, "HttpResponseCopyButton"));
        var menuItems = copyButton.Descendants()
            .Where(element => element.Name.LocalName == "MenuItem")
            .ToArray();
        Assert.All(menuItems, item => Assert.Equal("{Binding HistoryPanel.SelectedResponseSection}", item.Attribute("CommandParameter")?.Value));
        Assert.DoesNotContain(menuItems, item => item.Attribute("Header")?.Value?.Contains("cURL") == true);

        // 横幅重试 = 重发该条历史记录
        var retryButton = document.Descendants()
            .Single(element => element.Name.LocalName == "Button" && HasClass(element, "HttpResponseNoticeRetryButton"));
        Assert.Equal("{Binding ResendHistoryRequestCommand}", retryButton.Attribute("Command")?.Value);
        Assert.Equal("{Binding HistoryPanel.SelectedHistoryItem}", retryButton.Attribute("CommandParameter")?.Value);
    }

    [Fact]
    public void SidebarHistorySection_ShouldDistinguishLoadErrorFromEmptyState()
    {
        var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", "ProjectWorkspaceSidebarView.axaml"));

        // 加载失败错误块：错误文本可选中复制 + 重试走 LoadHistoryCommand
        var errorCard = document.Descendants()
            .Single(element => element.Name.LocalName == "StackPanel" && HasClass(element, "HistoryLoadErrorCard"));
        Assert.Equal("{Binding HistoryPanel.HasHistoryLoadError}", errorCard.Attribute("IsVisible")?.Value);

        var errorText = errorCard.Descendants()
            .Single(element => element.Name.LocalName == "SelectableTextBlock");
        Assert.Equal("{Binding HistoryPanel.HistoryLoadErrorText}", errorText.Attribute("Text")?.Value);

        var retryButton = errorCard.Descendants()
            .Single(element => element.Name.LocalName == "Button" && HasClass(element, "HistoryRetryButton"));
        Assert.Equal("{Binding HistoryPanel.LoadHistoryCommand}", retryButton.Attribute("Command")?.Value);
    }

    [Fact]
    public void SidebarHistoryRow_ContextMenu_ShouldReuseRowActionCommands()
    {
        var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", "ProjectWorkspaceSidebarView.axaml"));
        var historyTemplate = document.Descendants()
            .Single(element => element.Name.LocalName == "Border" && HasClass(element, "HistoryItemCard"));

        // 右键菜单与行内悬停按钮同一批命令：注入式（行项 ResendCommand/DeleteCommand），不允许 $parent 查找
        var menuItems = historyTemplate.Descendants()
            .Where(element => element.Name.LocalName == "MenuItem")
            .ToArray();
        Assert.Contains(menuItems, item => item.Attribute("Header")?.Value == "重新发送"
            && item.Attribute("Command")?.Value == "{Binding ResendCommand}"
            && item.Attribute("CommandParameter")?.Value == "{Binding}");
        Assert.Contains(menuItems, item => item.Attribute("Header")?.Value == "删除"
            && item.Attribute("Command")?.Value == "{Binding DeleteCommand}"
            && item.Attribute("CommandParameter")?.Value == "{Binding}");
    }

    [Fact]
    public void UseCasesDrawer_CaseCard_ShouldOfferInlineLoadAndOverflowActions()
    {
        var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", "UseCasesDrawerView.axaml"));
        var caseCard = document.Descendants()
            .Single(element => element.Name.LocalName == "Border" && HasClass(element, "CaseCard"));

        var buttons = caseCard.Descendants()
            .Where(element => element.Name.LocalName == "Button")
            .ToArray();
        Assert.Contains(buttons, item => item.Attribute("Content")?.Value == "加载"
            && item.Attribute("Command")?.Value == "{Binding LoadCommand}");
        Assert.Contains(buttons, item => item.Attribute("Content")?.Value == "更多"
            && item.Elements().Any(child => child.Name.LocalName == "Button.Flyout"));

        var menuItems = caseCard.Descendants()
            .Where(element => element.Name.LocalName == "MenuItem")
            .ToArray();
        Assert.Contains(menuItems, item => item.Attribute("Header")?.Value == "改名"
            && item.Attribute("Command")?.Value == "{Binding RenameCommand}");
        Assert.Contains(menuItems, item => item.Attribute("Header")?.Value == "复制"
            && item.Attribute("Command")?.Value == "{Binding DuplicateCommand}");
        Assert.Contains(menuItems, item => item.Attribute("Header")?.Value == "删除"
            && item.Attribute("Command")?.Value == "{Binding DeleteCommand}");
    }

    [Fact]
    public void HomeProjectTile_ContextMenu_ShouldOfferOpenAndSettings()
    {
        var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", "MainWindowHomeView.axaml"));
        var tile = document.Descendants()
            .Single(element => element.Name.LocalName == "Button" && HasClass(element, "HomeProjectTileButton"));

        var menuItems = tile.Descendants()
            .Where(element => element.Name.LocalName == "MenuItem")
            .ToArray();
        Assert.Contains(menuItems, item => item.Attribute("Header")?.Value == "打开项目"
            && item.Attribute("Command")?.Value == "{Binding OpenProjectCommand}"
            && item.Attribute("CommandParameter")?.Value == "{Binding}");
        Assert.Contains(menuItems, item => item.Attribute("Header")?.Value == "打开项目设置"
            && item.Attribute("Command")?.Value == "{Binding OpenProjectSettingsCommand}"
            && item.Attribute("CommandParameter")?.Value == "{Binding}");
    }

    [Fact]
    public void HomeEmptyStates_ShouldAlignAtProjectListStartWithBrandMedallion()
    {
        var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", "MainWindowHomeView.axaml"));
        var styles = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Assets", "Styles", "WorkspaceShellStyles.axaml"));

        // 用户明确要求无项目时靠上左对齐，防止重新回到窗口中央。
        var emptyCardStyle = styles.Descendants().Single(element => element.Name.LocalName == "Style"
            && element.Attribute("Selector")?.Value == "Border.HomeBodyEmptyCard");
        Assert.Equal("Top", emptyCardStyle.Elements()
            .Single(element => element.Name.LocalName == "Setter"
                && element.Attribute("Property")?.Value == "VerticalAlignment")
            .Attribute("Value")?.Value);

        // 还没有项目：保留徽章与标题，创建入口降为次级，顶部新建仍是主操作。
        var listEmpty = document.Descendants().Single(element => element.Name.LocalName == "Border"
            && HasClass(element, "HomeBodyEmptyCard")
            && element.Attribute("IsVisible")?.Value == "{Binding ShowProjectListEmptyState}");
        Assert.Contains(listEmpty.Descendants(), element => HasClass(element, "HomeEmptyMedallion"));
        Assert.Contains(listEmpty.Descendants(), element => element.Name.LocalName == "TextBlock"
            && HasClass(element, "HomeEmptyTitle")
            && element.Attribute("Text")?.Value == "还没有项目");
        Assert.Contains(listEmpty.Descendants(), element => element.Name.LocalName == "Button"
            && HasClass(element, "SecondaryButton")
            && (element.Attribute("Command")?.Value ?? string.Empty).Contains("OpenCreateProjectDialogCommand"));
        Assert.DoesNotContain(listEmpty.Descendants(), element => element.Name.LocalName == "Badge");

        // 搜索无结果：扁平小徽章 + 次要按钮，视觉层级低于首用状态
        var searchEmpty = document.Descendants().Single(element => element.Name.LocalName == "Border"
            && HasClass(element, "HomeBodyEmptyCard")
            && element.Attribute("IsVisible")?.Value == "{Binding ShowProjectSearchEmptyState}");
        Assert.Contains(searchEmpty.Descendants(), element => HasClass(element, "HomeEmptySearchMedallion"));
        Assert.Contains(searchEmpty.Descendants(), element => element.Name.LocalName == "TextBlock"
            && HasClass(element, "HomeEmptyTitle")
            && element.Attribute("Text")?.Value == "没有找到匹配项目");
        Assert.Contains(searchEmpty.Descendants(), element => element.Name.LocalName == "Button"
            && HasClass(element, "SecondaryButton"));
    }

    [Fact]
    public void MainWindowProjectTab_ContextMenu_ShouldOfferCloseVariants()
    {
        var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", "MainWindowTitleBarView.axaml"));
        var tabCapsule = document.Descendants()
            .Single(element => element.Name.LocalName == "Border" && HasClass(element, "WorkspaceTabCapsule"));

        var menuItems = tabCapsule.Descendants()
            .Where(element => element.Name.LocalName == "MenuItem")
            .ToArray();
        Assert.Contains(menuItems, item => item.Attribute("Header")?.Value == "关闭项目标签"
            && item.Attribute("Command")?.Value == "{Binding ContextCloseTabCommand}"
            && item.Attribute("CommandParameter")?.Value == "{Binding}");
        Assert.Contains(menuItems, item => item.Attribute("Header")?.Value == "关闭其它项目标签"
            && item.Attribute("Command")?.Value == "{Binding ContextCloseOtherTabsCommand}");
        Assert.Contains(menuItems, item => item.Attribute("Header")?.Value == "关闭全部项目标签"
            && item.Attribute("Command")?.Value == "{Binding ContextCloseAllTabsCommand}");
    }

    [Theory]
    [InlineData("HttpInterfaceWorkbenchView.axaml")]
    [InlineData("QuickRequestWorkbenchView.axaml")]
    public void WorkbenchResponseCard_ContextMenu_ShouldOfferCopyActions(string fileName)
    {
        var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", fileName));
        var responseCard = document.Descendants()
            .Single(element => HasClass(element, "HttpResponseCard"));

        // 响应区右键与头部复制菜单同源（Editor 命令 + ResponseSection 参数，纯路径绑定）
        var menuItems = responseCard.Descendants()
            .Where(element => element.Name.LocalName == "MenuItem"
                && element.Parent is { } parent && parent.Name.LocalName == "ContextMenu")
            .ToArray();
        Assert.Equal(3, menuItems.Length);
        Assert.All(menuItems, item => Assert.StartsWith("{Binding Editor.", item.Attribute("Command")?.Value ?? string.Empty));
        Assert.Contains(menuItems, item => item.Attribute("Header")?.Value == "{Binding ResponseSection.CopyBodyLabel}"
            && item.Attribute("CommandParameter")?.Value == "{Binding ResponseSection}");
        Assert.Contains(menuItems, item => item.Attribute("Header")?.Value == "复制本次请求为 cURL"
            && item.Attribute("Command")?.Value == "{Binding Editor.CopyResponseCurlCommand}"
            && item.Attribute("CommandParameter")?.Value == "{Binding ResponseSection}");
    }

    [Fact]
    public void HistoryDetailView_ResponseCard_ContextMenu_ShouldTargetSelectedHistory()
    {
        var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", "RequestHistoryDetailView.axaml"));
        var responseCard = document.Descendants()
            .Single(element => HasClass(element, "ResponsePanelCard"));

        var menuItems = responseCard.Descendants()
            .Where(element => element.Name.LocalName == "MenuItem"
                && element.Parent is { } parent && parent.Name.LocalName == "ContextMenu")
            .ToArray();
        Assert.Equal(2, menuItems.Length);
        Assert.All(menuItems, item => Assert.Equal("{Binding HistoryPanel.SelectedResponseSection}", item.Attribute("CommandParameter")?.Value));
        Assert.DoesNotContain(menuItems, item => item.Attribute("Header")?.Value?.Contains("cURL") == true);
    }

    private static bool HasClass(XElement element, string className)
    {
        return (element.Attribute("Classes")?.Value ?? string.Empty)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Contains(className);
    }

    [Theory]
    [InlineData("HttpInterfaceWorkbenchView.axaml", "{Binding ResponseSection}")]
    [InlineData("QuickRequestWorkbenchView.axaml", "{Binding ResponseSection}")]
    [InlineData("RequestHistoryDetailView.axaml", "{Binding HistoryPanel.SelectedResponseSection}")]
    public void ResponseTabs_ShouldExposeActualRequestTab(string fileName, string expectedDataContext)
    {
        var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", fileName));
        var responseTabs = document.Descendants()
            .Single(element => element.Name.LocalName == "TabControl"
                && HasClass(element, "ResponseTabs"));

        var actualRequestTab = responseTabs.Descendants()
            .Single(element => element.Name.LocalName == "TabItem"
                && (element.Attribute("Header")?.Value == "实际请求"));

        var panel = actualRequestTab.Descendants()
            .Single(element => element.Name.LocalName == "ActualRequestPanelView");
        Assert.Equal(expectedDataContext, panel.Attribute("DataContext")?.Value);
    }

    [Fact]
    public void HistoryDetail_ShouldSeparateOriginalConfigurationFromActualRequest()
    {
        var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", "RequestHistoryDetailView.axaml"));
        var tabs = document.Descendants().Where(element => element.Name.LocalName == "TabItem").ToList();
        var config = Assert.Single(tabs, tab => tab.Attribute("Header")?.Value == "请求配置");
        Assert.Contains("SelectedHistoryItem.Url", config.ToString());
        var actual = Assert.Single(tabs, tab => tab.Attribute("Header")?.Value == "实际请求");
        Assert.Contains("ActualRequestPanelView", actual.ToString());
    }

    [Theory]
    [InlineData("RequestHistoryDetailView.axaml", "{Binding HistoryPanel.SelectedHistoryItem.Url}")]
    [InlineData("ActualRequestPanelView.axaml", "{Binding ActualRequestUrl}")]
    public void RequestUrl_ShouldWrapInRemainingWidthAndAllowSelection(string fileName, string binding)
    {
        var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", fileName));
        var url = Assert.Single(document.Descendants(), element => element.Name.LocalName == "SelectableTextBlock"
            && element.Attribute("Text")?.Value == binding);
        Assert.Equal("Auto,*", url.Parent?.Attribute("ColumnDefinitions")?.Value);
        Assert.Equal("1", url.Attribute("Grid.Column")?.Value);
        Assert.Equal("ActualRequestUrlText", url.Attribute("Classes")?.Value);
    }

    [Fact]
    public void ActualRequestPanel_ShouldKeepUrlHeaderBodySections()
    {
        var document = XDocument.Load(FindSourceFile(
            "src", "ApixPress.App", "Views", "Controls", "ActualRequestPanelView.axaml"));

        Assert.Equal("vm:ResponseSectionViewModel", document.Root?.Attribute("{http://schemas.microsoft.com/winfx/2006/xaml}DataType")?.Value);
        var source = File.ReadAllText(FindSourceFile(
            "src", "ApixPress.App", "Views", "Controls", "ActualRequestPanelView.axaml"));

        // 面板必须覆盖 URL / Header / Body 三段与无数据兜底，防止后续重写丢段
        Assert.Contains("请求 URL", source);
        Assert.Contains("ActualRequestHeaderRows", source);
        Assert.Contains("ActualRequestBodyText", source);
        Assert.Contains("暂无实际请求数据", source);
    }

    [Theory]
    [InlineData("QuickRequestSaveDialogView.axaml")]
    [InlineData("HttpCaseSaveDialogView.axaml")]
    [InlineData("WorkspaceCreateFolderDialogView.axaml")]
    [InlineData("CreateProjectDialogView.axaml")]
    public void SmallFormDialogs_ShouldLayFormDirectlyWithSeparatedFooter(string fileName)
    {
        var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", fileName));

        // 对齐原型 modal-body：表单直接铺放在正文上，禁止回到内层卡片嵌套（CreateProjectFormShell 已删除）
        Assert.DoesNotContain(
            document.Descendants(),
            element => HasClass(element, "CreateProjectFormShell"));
        Assert.DoesNotContain(
            document.Descendants(),
            element => element.Name.LocalName == "Form");
        // 底栏带分隔线（对齐原型 modal-foot border-top）
        Assert.Contains(
            document.Descendants(),
            element => HasClass(element, "DialogFooter"));
        Assert.Contains(
            document.Descendants(),
            element => element.Name.LocalName == "TextBlock" && HasClass(element, "DialogFormLabel"));
    }

    [Fact]
    public void RequestCodeDialog_ShouldProvideCopyAndCloseFooter()
    {
        var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", "RequestCodeDialogView.axaml"));

        // 对齐原型 10 modal-foot：此前弹窗 showCloseButton:false 且无 footer，用户没有任何复制/关闭途径
        Assert.Contains(
            document.Descendants(),
            element => HasClass(element, "DialogFooter"));
        Assert.Contains(
            document.Descendants(),
            element => element.Name.LocalName == "Button"
                && (element.Attribute("Content")?.Value ?? string.Empty) == "复制代码"
                && (element.Attribute("Command")?.Value ?? string.Empty).Contains("CopyRequestCodeCommand"));
        Assert.Contains(
            document.Descendants(),
            element => element.Name.LocalName == "Button"
                && (element.Attribute("Content")?.Value ?? string.Empty) == "关闭"
                && (element.Attribute("Command")?.Value ?? string.Empty).Contains("CloseRequestCodeDialogCommand"));
        Assert.Contains(
            document.Descendants(),
            element => (element.Attribute("Text")?.Value ?? string.Empty).Contains("RequestCodeCopiedHint"));
    }

    [Fact]
    public void HttpRequestUrlRow_ShouldExposeSaveAndSaveCaseButtonsWithoutFlyout()
    {
        var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", "HttpRequestUrlRowView.axaml"));
        var styles = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Assets", "Styles", "WorkspaceEditorStyles.axaml"));

        // 用户决策：caret 下拉交互繁琐，保存与保存用例平铺两按钮；用例管理入口收敛到侧栏计数芯片与用例抽屉
        Assert.Contains(
            document.Descendants(),
            element => element.Name.LocalName == "Button"
                && (element.Attribute("Content")?.Value ?? string.Empty) == "保存"
                && (element.Attribute("Command")?.Value ?? string.Empty).Contains("SaveCaseCommand"));
        Assert.Contains(
            document.Descendants(),
            element => element.Name.LocalName == "Button"
                && (element.Attribute("Content")?.Value ?? string.Empty) == "保存用例"
                && (element.Attribute("Command")?.Value ?? string.Empty).Contains("SaveHttpCaseCommand"));
        Assert.DoesNotContain(document.Descendants(), element => element.Name.LocalName == "Flyout");
        Assert.DoesNotContain(
            styles.Descendants(), element => element.Name.LocalName == "Style"
                && (element.Attribute("Selector")?.Value ?? string.Empty).Contains("HttpSplit"));
        Assert.DoesNotContain(
            document.Descendants(),
            element => HasClass(element, "HttpUseCasesButton"));
        Assert.DoesNotContain(styles.Descendants(), element => element.Name.LocalName == "Style"
            && (element.Attribute("Selector")?.Value ?? string.Empty).Contains("HttpUseCasesButton"));
    }

    [Theory]
    [InlineData("HttpInterfaceWorkbenchView.axaml")]
    [InlineData("QuickRequestWorkbenchView.axaml")]
    public void RequestConfigurationTabs_ShouldExposeParameterCountBadges(string fileName)
    {
        var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", fileName));

        // 页签拆分后徽标各自独立：Params=路径参数、Query=查询参数、Headers=请求头
        Assert.Contains(document.Descendants(), element => element.Name.LocalName == "Badge"
            && (element.Attribute("Header")?.Value ?? string.Empty).Contains("PathParameterCountText"));
        Assert.Contains(document.Descendants(), element => element.Name.LocalName == "Badge"
            && (element.Attribute("Header")?.Value ?? string.Empty).Contains("QueryParameterCountText"));
        Assert.Contains(document.Descendants(), element => element.Name.LocalName == "Badge"
            && (element.Attribute("Header")?.Value ?? string.Empty).Contains("HeaderCountText"));
    }

    [Fact]
    public void HttpInterfaceParamsTab_ShouldExposePathParameterEditingAndValidation()
    {
        var document = XDocument.Load(FindSourceFile(
            "src", "ApixPress.App", "Views", "Controls", "HttpInterfaceParamsTabView.axaml"));
        var markup = document.ToString(SaveOptions.DisableFormatting);

        Assert.Contains("ConfigTab.PathParameters", markup);
        Assert.Contains("Text=\"{Binding Value, Mode=TwoWay}\"", markup);
        Assert.Contains("Text=\"{Binding Description, Mode=TwoWay}\"", markup);
        Assert.Contains("IsRequiredPathValueMissing", markup);
        Assert.Contains("PathParameterValidationMessage", markup);
        Assert.Contains("ValidationFocusBehavior.HasError", markup);

        // 与 Query 参数分页签后，Params 页不得再承载 Query 表格
        Assert.DoesNotContain("QueryParameters", markup);
    }

    [Fact]
    public void HttpInterfaceQueryTab_ShouldExposeQueryParameterEditing()
    {
        var document = XDocument.Load(FindSourceFile(
            "src", "ApixPress.App", "Views", "Controls", "HttpInterfaceQueryTabView.axaml"));
        var markup = document.ToString(SaveOptions.DisableFormatting);

        Assert.Contains("ConfigTab.QueryParameters", markup);
        Assert.Contains("QueryParametersSelectionState", markup);
        Assert.Contains("AddQueryParameterCommand", markup);
        Assert.Contains("RemoveParameterCommand", markup);
        Assert.DoesNotContain("PathParameters", markup);
    }

    [Fact]
    public void RequestHistorySidebar_ShouldOfferPagedSearchAndVirtualizedRows()
    {
        var document = XDocument.Load(FindSourceFile(
            "src", "ApixPress.App", "Views", "Controls", "ProjectWorkspaceSidebarView.axaml"));
        var markup = document.ToString(SaveOptions.DisableFormatting);

        Assert.Contains(document.Descendants(), element => element.Name.LocalName == "VirtualizingStackPanel"
            && element.Ancestors().Any(ancestor => ancestor.Name.LocalName == "ListBox"));
        Assert.Contains(document.Descendants(), element => element.Name.LocalName == "TextBlock"
            && (element.Attribute("Text")?.Value ?? string.Empty).Contains("HistorySearchScopeHint"));
        Assert.Contains(document.Descendants(), element => element.Name.LocalName == "TextBlock"
            && (element.Attribute("Text")?.Value ?? string.Empty).Contains("HistorySearchEmptyDescription"));
        Assert.Contains(document.Descendants(), element => element.Name.LocalName == "Button"
            && (element.Attribute("Command")?.Value ?? string.Empty).Contains("LoadMoreHistoryCommand"));
        Assert.Contains("HistoryLoadMoreErrorText", markup);
        var search = Assert.Single(document.Descendants(), element => element.Name.LocalName == "TextBox"
            && element.Attribute("Text")?.Value?.Contains("HistoryPanel.SearchText") == true);
        Assert.Contains(search.Descendants(), element => element.Name.LocalName == "Button"
            && element.Attribute("Command")?.Value == "{Binding HistoryPanel.ClearSearchCommand}"
            && element.Attribute("IsVisible")?.Value == "{Binding HistoryPanel.HasSearchText}");
        Assert.Contains(search.Descendants(), element => element.Name.LocalName == "KeyBinding"
            && element.Attribute("Gesture")?.Value == "Escape"
            && element.Attribute("Command")?.Value == "{Binding HistoryPanel.ClearSearchCommand}");
    }

    [Fact]
    public void HttpInterfaceBodyTab_ShouldWrapBodyModesAndUploadControls()
    {
        var document = XDocument.Load(FindSourceFile(
            "src", "ApixPress.App", "Views", "Controls", "HttpInterfaceBodyTabView.axaml"));

        Assert.Contains(document.Descendants(), element => element.Name.LocalName == "WrapPanel"
            && element.Ancestors().Any(ancestor => ancestor.Name.LocalName == "SelectionList"));
        Assert.Contains(document.Descendants(), element => element.Name.LocalName == "WrapPanel"
            && element.Attribute("ItemSpacing") is not null
            && element.Attribute("LineSpacing") is not null);
    }

    [Fact]
    public void T064ConfirmationAndHistoryViews_ShouldExposeNewDecisionStates()
    {
        var importDialog = XDocument.Load(FindSourceFile(
            "src", "ApixPress.App", "Views", "Controls", "ImportOverwriteConfirmDialogView.axaml"));
        Assert.Contains(importDialog.Descendants(), element =>
            (element.Attribute("Content")?.Value ?? string.Empty).Contains("跳过同名接口", StringComparison.Ordinal)
            || (element.Attribute("Text")?.Value ?? string.Empty).Contains("跳过同名接口", StringComparison.Ordinal));

        var deleteDialog = XDocument.Load(FindSourceFile(
            "src", "ApixPress.App", "Views", "Controls", "WorkspaceDeleteConfirmDialogView.axaml"));
        Assert.Contains(deleteDialog.Descendants(), element => HasClass(element, "DialogDangerNotice"));

        var caseDeleteDialog = XDocument.Load(FindSourceFile(
            "src", "ApixPress.App", "Views", "Controls", "RequestCaseDeleteConfirmDialogView.axaml"));
        Assert.Contains(caseDeleteDialog.Descendants(), element => HasClass(element, "DialogDangerNotice"));
        var casesDrawer = XDocument.Load(FindSourceFile(
            "src", "ApixPress.App", "Views", "Controls", "UseCasesDrawerView.axaml"));
        Assert.Contains(casesDrawer.Descendants(), element =>
            element.Name.LocalName == "MenuItem"
            && (element.Attribute("Command")?.Value ?? string.Empty) == "{Binding DeleteCommand}"
            && (element.Attribute("Header")?.Value ?? string.Empty) == "删除");

        var history = XDocument.Load(FindSourceFile(
            "src", "ApixPress.App", "Views", "Controls", "RequestHistoryDetailView.axaml"));
        var snapshotCard = history.Descendants().Single(element => HasClass(element, "HistoryRequestDetailCard"));
        Assert.Contains(snapshotCard.Descendants(), element =>
            (element.Attribute("Text")?.Value ?? string.Empty)
                .Contains("选择左侧历史记录后查看请求快照", StringComparison.Ordinal));
    }

    [Fact]
    public void RequestCodeDialog_ShouldLayLanguagesAcrossTheHeader()
    {
        var document = XDocument.Load(FindSourceFile(
            "src", "ApixPress.App", "Views", "Controls", "RequestCodeDialogView.axaml"));
        var languageBar = document.Descendants()
            .Single(element => element.Name.LocalName == "StackPanel"
                && HasClass(element, "RequestCodeDialogLanguageList"));

        Assert.Equal("Horizontal", languageBar.Attribute("Orientation")?.Value);
    }

    [Fact]
    public void SidebarTree_ShouldExposeCaseCountChipAndRequestCaseActions()
    {
        var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", "ProjectWorkspaceSidebarView.axaml"));
        var styles = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Assets", "Styles", "WorkspaceEditorStyles.axaml"));

        // 接口节点继续展示计数芯片，同时请求用例节点通过上下文菜单提供管理动作。
        Assert.Contains(
            document.Descendants(),
            element => HasClass(element, "WorkspaceTreeCaseChip"));
        Assert.Contains(
            document.Descendants(),
            element => (element.Attribute("IsVisible")?.Value ?? string.Empty).Contains("IsRequestCaseNode"));
        Assert.Contains(
            document.Descendants(),
            element => (element.Attribute("Command")?.Value ?? string.Empty) == "{Binding RenameCommand}");
        Assert.Contains(
            document.Descendants(),
            element => (element.Attribute("Command")?.Value ?? string.Empty) == "{Binding DuplicateCommand}");
        Assert.DoesNotContain(styles.Descendants(), element => element.Name.LocalName == "Style"
            && (element.Attribute("Selector")?.Value ?? string.Empty).Contains("WorkspaceTreeStatusDot"));
    }

    [Fact]
    public void HttpInterfaceWorkbench_ShouldDropDesignModeCard()
    {
        var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", "HttpInterfaceWorkbenchView.axaml"));
        var styles = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Assets", "Styles", "WorkspaceEditorStyles.axaml"));

        // 「设计」页签已移除，接口说明编辑唯一入口在文档预览页
        Assert.DoesNotContain(
            document.Descendants(),
            element => HasClass(element, "HttpDesignMetaCard"));
        Assert.DoesNotContain(styles.Descendants(), element => element.Name.LocalName == "Style"
            && (element.Attribute("Selector")?.Value ?? string.Empty).Contains("HttpDesign"));
    }

    [Fact]
    public void HttpDocumentPreview_ShouldHostDescriptionEditorAndInfoRows()
    {
        var document = XDocument.Load(FindSourceFile("src", "ApixPress.App", "Views", "Controls", "HttpDocumentWorkspaceView.axaml"));

        Assert.Contains(
            document.Descendants(),
            element => element.Name.LocalName == "TextBox" && HasClass(element, "HttpDocumentDescriptionInput"));
        // 概览改 info-row 形态并带标签类
        Assert.Contains(
            document.Descendants(),
            element => HasClass(element, "HttpDocumentInfoRow"));
        Assert.Contains(
            document.Descendants(),
            element => HasClass(element, "HttpDocumentInfoRowLast"));
        // 未调试时响应示例收缩为空态，不渲染空编辑器
        Assert.Contains(
            document.Descendants(),
            element => (element.Attribute("IsVisible")?.Value ?? string.Empty) == "{Binding !Editor.HasHttpDocumentBodyPreview}");
    }

    [Fact]
    public void BodyTab_ShouldMergeModeSelectorAndHintIntoSingleRow()
    {
        var document = XDocument.Load(FindSourceFile(
            "src", "ApixPress.App", "Views", "Controls", "HttpInterfaceBodyTabView.axaml"));

        // 对齐原型 body-modes：提示横条已删除，提示文字与模式选择器同行（同一父容器）
        Assert.DoesNotContain(
            document.Descendants(),
            element => HasClass(element, "HttpBodyModeHint"));
        var hintText = document.Descendants()
            .Single(element => element.Name.LocalName == "TextBlock"
                && HasClass(element, "HttpBodyModeHintText"));
        var hintRow = hintText.Parent;
        Assert.NotNull(hintRow);
        Assert.Contains(
            hintRow.Descendants(),
            element => element.Name.LocalName == "SelectionList"
                && HasClass(element, "HttpBodyModeSelector"));
    }

    [Fact]
    public void BodyTab_ShouldExposeJsonFormatActionOnlyForJsonMode()
    {
        var document = XDocument.Load(FindSourceFile(
            "src", "ApixPress.App", "Views", "Controls", "HttpInterfaceBodyTabView.axaml"));
        var formatButton = document.Descendants().Single(element =>
            element.Name.LocalName == "Button" && HasClass(element, "HttpJsonFormatButton"));

        Assert.Equal("格式化", formatButton.Attribute("Content")?.Value);
        Assert.Equal("{Binding ConfigTab.IsRawJsonBodyMode}", formatButton.Attribute("IsVisible")?.Value);
        Assert.Equal("{Binding ConfigTab.FormatJsonBodyCommand}", formatButton.Attribute("Command")?.Value);
    }

    [Fact]
    public void BodyTab_ShouldExposeImportedBodyExampleActionForJsonOrXml()
    {
        var document = XDocument.Load(FindSourceFile(
            "src", "ApixPress.App", "Views", "Controls", "HttpInterfaceBodyTabView.axaml"));
        var exampleButton = document.Descendants().Single(element =>
            element.Name.LocalName == "Button" && HasClass(element, "HttpBodyExampleButton"));

        Assert.Equal("生成示例", exampleButton.Attribute("Content")?.Value);
        Assert.Equal("{Binding ConfigTab.CanGenerateBodyExample}", exampleButton.Attribute("IsVisible")?.Value);
        Assert.Equal("{Binding ConfigTab.GenerateBodyExampleCommand}", exampleButton.Attribute("Command")?.Value);
    }

    [Fact]
    public void RequestEditor_ShouldExposeCurrentHttpCaseContext()
    {
        var source = File.ReadAllText(FindSourceFile(
            "src", "ApixPress.App", "Views", "Controls", "RequestEditorWorkspaceView.axaml"));

        Assert.Contains("Editor.CurrentHttpCaseContextText", source);
        Assert.Contains("Editor.IsHttpInterfaceEditor", source);
    }

    [Fact]
    public void HttpInterfaceBodyTab_ShouldExposeFieldTypeChipsFileChipsAndBinaryMode()
    {
        var document = XDocument.Load(FindSourceFile(
            "src", "ApixPress.App", "Views", "Controls", "HttpInterfaceBodyTabView.axaml"));

        // 对齐原型 03：类型 chip + 文件 chip + 添加文件入口 + Binary 空态选择入口
        Assert.Contains(document.Descendants(), element => HasClass(element, "HttpFieldTypeChip"));
        Assert.Contains(document.Descendants(), element => HasClass(element, "HttpFileChip"));
        Assert.Contains(document.Descendants(), element => HasClass(element, "HttpFileAddButton"));
        Assert.Contains(
            document.Descendants(),
            element => element.Name.LocalName == "TextBlock"
                && (element.Attribute("Text")?.Value ?? string.Empty).Contains("未选择文件"));
        // 旧「说明（可选）」列已让位给类型列（对齐原型 03 表头）
        Assert.DoesNotContain(
            document.Descendants(),
            element => element.Name.LocalName == "TextBlock" && (element.Attribute("Text")?.Value ?? string.Empty) == "说明（可选）");
    }

    [Fact]
    public void ProjectSettingsBasicInfo_ShouldOpenEditDialogInsteadOfProjectDrawer()
    {
        var settings = XDocument.Load(FindSourceFile(
            "src", "ApixPress.App", "Views", "Controls", "ProjectSettingsWorkspaceView.axaml"));
        var dialog = XDocument.Load(FindSourceFile(
            "src", "ApixPress.App", "Views", "Controls", "ProjectInfoEditDialogView.axaml"));

        // 对齐原型 06：基本信息「编辑」打开居中编辑弹窗（editProjectModal），不再跳转右侧项目管理抽屉
        Assert.DoesNotContain(
            settings.Descendants(),
            element => (element.Attribute("Click")?.Value ?? string.Empty).Contains("OnOpenProjectDrawer"));
        Assert.Contains(
            settings.Descendants(),
            element => (element.Attribute("Command")?.Value ?? string.Empty).Contains("OpenRenameProjectDialogCommand"));
        Assert.Contains(
            settings.Descendants(),
            element => (element.Attribute("Command")?.Value ?? string.Empty).Contains("OpenEditProjectDescriptionDialogCommand"));
        Assert.Contains(dialog.Descendants(), element => HasClass(element, "ProjectInfoEditDialogCard"));
        Assert.Contains(dialog.Descendants(), element => HasClass(element, "DialogFooter"));
        Assert.Contains(dialog.Descendants(), element => HasClass(element, "DialogFormLabel"));
    }

    [Fact]
    public void InnerTabBar_AllTabsFlyout_ShouldRenderStructuredTabListCard()
    {
        var document = XDocument.Load(FindSourceFile(
            "src", "ApixPress.App", "Views", "Controls", "ProjectInnerTabBarView.axaml"));
        var allTabsButton = document.Descendants()
            .Single(element => element.Name.LocalName == "Button"
                && element.Attribute("Content")?.Value == "所有标签");
        var flyout = allTabsButton.Elements()
            .Single(element => element.Name.LocalName == "Button.Flyout")
            .Descendants();
        var card = flyout.Single(element => HasClass(element, "WorkspaceTabListCard"));

        // 标题 + 计数徽标：计数直连可见标签集合
        Assert.Contains(card.Descendants(), element => element.Attribute("Text")?.Value == "打开的标签");
        Assert.Contains(card.Descendants(), element => HasClass(element, "WorkspaceTabListCountText")
            && element.Attribute("Text")?.Value == "{Binding Workspace.VisibleWorkspaceTabs.Count}");

        // 列表项：当前项高亮与未保存标记绑定标签自身状态
        var itemButton = card.Descendants()
            .Single(element => element.Name.LocalName == "Button" && HasClass(element, "WorkspaceTabListItem"));
        Assert.Equal("OnWorkspaceTabListItemClick", itemButton.Attribute("Click")?.Value);
        Assert.Contains(itemButton.Descendants(), element => HasClass(element, "WorkspaceTabListCheckGlyph")
            && element.Attribute("IsVisible")?.Value == "{Binding IsActive}");
        Assert.Contains(itemButton.Descendants(), element => HasClass(element, "WorkspaceTabListUnsavedGlyph")
            && element.Attribute("IsVisible")?.Value == "{Binding ShowUnsavedChanges}");
        Assert.Contains(itemButton.Descendants(), element => HasClass(element, "WorkspaceTabListItemText")
            && element.Attribute("Text")?.Value == "{Binding HeaderText}");

        // 空状态与恢复入口
        Assert.Contains(card.Descendants(), element => HasClass(element, "WorkspaceTabListEmpty")
            && element.Attribute("IsVisible")?.Value == "{Binding !Workspace.HasVisibleWorkspaceTabs}");
        Assert.Contains(card.Descendants(), element => HasClass(element, "WorkspaceTabListRestoreButton")
            && element.Attribute("Command")?.Value == "{Binding Workspace.RestoreClosedWorkspaceTabCommand}");
    }

    [Fact]
    public void InnerTabBar_AllTabsFlyout_ButtonsShouldStretchAlignmentInPair()
    {
        // Semi 默认 Button HorizontalAlignment=Center：只设 HorizontalContentAlignment 会让按钮收缩居中，
        // 两个属性必须成对设置为 Stretch（2026-11-06 弹层按钮收缩居中缺陷的回归守卫）
        var styles = XDocument.Load(FindSourceFile(
            "src", "ApixPress.App", "Assets", "Styles", "WorkspaceSidebarStyles.axaml"));

        foreach (var selectorName in new[] { "Button.WorkspaceTabListItem", "Button.WorkspaceTabListRestoreButton" })
        {
            var style = styles.Descendants()
                .Single(element => element.Name.LocalName == "Style"
                    && element.Attribute("Selector")?.Value == selectorName);
            foreach (var property in new[] { "HorizontalAlignment", "HorizontalContentAlignment" })
            {
                var setter = style.Descendants()
                    .Single(element => element.Name.LocalName == "Setter"
                        && element.Attribute("Property")?.Value == property);
                Assert.Equal("Stretch", setter.Attribute("Value")?.Value);
            }
        }
    }

    private static string FindSourceFile(params string[] pathParts)
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);

        while (current is not null)
        {
            var candidate = Path.Combine([current.FullName, .. pathParts]);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            current = current.Parent;
        }

        throw new FileNotFoundException($"Could not find source file: {Path.Combine(pathParts)}");
    }
}
