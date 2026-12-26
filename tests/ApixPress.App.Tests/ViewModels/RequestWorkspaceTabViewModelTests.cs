using ApixPress.App.Models.DTOs;
using ApixPress.App.ViewModels;
using Azrng.Core.Results;

namespace ApixPress.App.Tests.ViewModels;

public sealed class RequestWorkspaceTabViewModelTests
{
    [Theory]
    [InlineData(BodyModes.RawJson, "JSON")]
    [InlineData(BodyModes.RawXml, "XML")]
    [InlineData(BodyModes.RawText, "Text")]
    public void SwitchingTabs_ShouldKeepModeAndScrollPositionWithEachRequest(string mode, string label)
    {
        using var tab = new RequestWorkspaceTabViewModel();
        using var other = new RequestWorkspaceTabViewModel();
        var source = CreateInterface("interface-1", "/orders");
        tab.ApplySavedRequest(source);
        tab.ConfigTab.SelectedBodyMode = mode;
        tab.ConfigTab.RequestBody = "draft";
        other.ConfigTab.SelectedBodyMode = BodyModes.RawJson;
        tab.DocumentScrollY = 320;

        // 控件在换绑期间可能清空选择，不应写回正文或清空标签中保存的模式。
        tab.ConfigTab.SelectedBodyModeOption = null;
        Assert.Equal(label, tab.ConfigTab.SelectedBodyModeOption?.DisplayName);
        Assert.Equal(mode, tab.ConfigTab.SelectedBodyMode);
        Assert.Equal("draft", tab.ConfigTab.RequestBody);
        Assert.Equal("JSON", other.ConfigTab.SelectedBodyModeOption?.DisplayName);
        Assert.Equal(0, other.DocumentScrollY);
        tab.ApplySavedRequest(source);
        Assert.Equal(320, tab.DocumentScrollY);
        tab.ApplySavedRequest(CreateInterface("interface-2", "/reports"));
        Assert.Equal(0, tab.DocumentScrollY);
    }

    [Fact]
    public void ApplySavedRequest_ShouldClearResponseWhenSwitchingToAnotherRequest()
    {
        var viewModel = new RequestWorkspaceTabViewModel();
        viewModel.ApplySavedRequest(CreateInterface("interface-1", "/first"));
        ApplyResponse(viewModel.ResponseSection);

        viewModel.ApplySavedRequest(CreateInterface("interface-2", "/second"));

        Assert.False(viewModel.ResponseSection.HasResponse);
        Assert.True(viewModel.ResponseSection.ShowPlaceholder);
        Assert.Empty(viewModel.ResponseSection.BodyText);
    }

    [Fact]
    public void ApplySavedRequest_ShouldKeepResponseWhenReloadingTheSameRequest()
    {
        var viewModel = new RequestWorkspaceTabViewModel();
        viewModel.ApplySavedRequest(CreateInterface("interface-1", "/first"));
        ApplyResponse(viewModel.ResponseSection);

        viewModel.ApplySavedRequest(CreateInterface("interface-1", "/updated"));

        Assert.True(viewModel.ResponseSection.HasResponse);
        Assert.Contains("old", viewModel.ResponseSection.BodyText);
    }

    private static RequestCaseDto CreateInterface(string id, string url)
    {
        return new RequestCaseDto
        {
            Id = id,
            EntryType = "http-interface",
            Name = id,
            RequestSnapshot = new RequestSnapshotDto
            {
                Method = "GET",
                Url = url
            }
        };
    }

    private static void ApplyResponse(ResponseSectionViewModel responseSection)
    {
        responseSection.ApplyResult(
            ResultModel<ResponseSnapshotDto>.Success(new ResponseSnapshotDto
            {
                StatusCode = 200,
                Content = "{\"message\":\"old\"}"
            }),
            new RequestSnapshotDto());
    }
}
