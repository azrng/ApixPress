using ApixPress.App.ViewModels;

namespace ApixPress.App.Tests.ViewModels;

public sealed class BackgroundSettingsViewModelTests
{
    [Fact]
    public async Task ChoosingAndResettingBackground_PreservesPreviousImageWhenSelectionFails()
    {
        var pending = new TaskCompletionSource<string?>();
        var viewModel = new BackgroundSettingsViewModel(() => pending.Task);

        var firstSelection = viewModel.ChooseCommand.ExecuteAsync(null);
        Assert.True(viewModel.IsLoading);
        pending.SetResult("示例.jpg");
        await firstSelection;

        Assert.True(viewModel.HasImage);
        Assert.Equal("已选择自定义图片", viewModel.ImageStatus);
        Assert.False(viewModel.IsLoading);

        pending = new TaskCompletionSource<string?>();
        var secondSelection = viewModel.ChooseCommand.ExecuteAsync(null);
        pending.SetException(new InvalidDataException());
        await secondSelection;

        Assert.True(viewModel.HasImage);
        Assert.Equal("已选择自定义图片", viewModel.ImageStatus);
        Assert.NotEmpty(viewModel.Error);

        viewModel.ResetCommand.Execute(null);
        Assert.False(viewModel.HasImage);
        Assert.Equal("未选择图片", viewModel.ImageStatus);
        Assert.Empty(viewModel.Error);
    }

    [Fact]
    public async Task DefaultIsOffAndResetWinsOverSlowSelection()
    {
        var pending = new TaskCompletionSource<string?>();
        var saved = new List<(string Id, int Opacity)>();
        var viewModel = new BackgroundSettingsViewModel(() => pending.Task,
            saveAsync: (id, opacity) => { saved.Add((id, opacity)); return Task.FromResult(true); });
        Assert.False(viewModel.HasImage);
        var choosing = viewModel.ChooseCommand.ExecuteAsync(null);
        viewModel.ResetCommand.Execute(null);
        pending.SetResult("old.png");
        await choosing;
        Assert.False(viewModel.HasImage);
        Assert.Equal((string.Empty, 75), saved.Last());
    }

    [Fact]
    public async Task FailedSaveKeepsPreviousImageUntilRetrySucceeds()
    {
        var saveSucceeds = false;
        var removed = new List<string>();
        var viewModel = new BackgroundSettingsViewModel(() => Task.FromResult<string?>("new.png"),
            saveAsync: (_, _) => Task.FromResult(saveSucceeds), cleanup: removed.Add);
        await viewModel.LoadAsync("old.png", 75);
        await viewModel.ChooseCommand.ExecuteAsync(null);
        Assert.True(viewModel.HasSaveError);
        Assert.Empty(removed);

        saveSucceeds = true;
        await viewModel.SaveCommand.ExecuteAsync(null);
        Assert.False(viewModel.HasSaveError);
        Assert.Contains("old.png", removed);
    }

    [Fact]
    public async Task DisposingDuringSelectionDiscardsLateResult()
    {
        var pending = new TaskCompletionSource<string?>();
        var removed = new List<string>();
        var viewModel = new BackgroundSettingsViewModel(() => pending.Task, cleanup: removed.Add);
        var choosing = viewModel.ChooseCommand.ExecuteAsync(null);
        viewModel.Dispose();
        pending.SetResult("late.png");
        await choosing;
        Assert.False(viewModel.HasImage);
        Assert.Contains("late.png", removed);
    }
}
