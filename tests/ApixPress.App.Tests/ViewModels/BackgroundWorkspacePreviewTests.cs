#if DEBUG
using ApixPress.App.Views.Preview;

namespace ApixPress.App.Tests.ViewModels;

public sealed class BackgroundWorkspacePreviewTests
{
    [Fact]
    public void PreviewUsesRealWorkbenchStateWithoutRealServices()
    {
        var data = new FakeAppearancePreviewData(null);
        using var workspace = PreviewWorkspaceFactory.Create(data);

        Assert.True(workspace.Editor.IsQuickRequestEditor);
        Assert.Equal(data.RequestUrl, workspace.ActiveWorkspaceTab?.RequestUrl);
        Assert.Equal(data.RequestBody, workspace.ConfigTab.RequestBody);
        Assert.Equal(2, workspace.ConfigTab.SelectedTabIndex);
        Assert.True(workspace.ResponseSection.HasResponse);
    }
}
#endif
