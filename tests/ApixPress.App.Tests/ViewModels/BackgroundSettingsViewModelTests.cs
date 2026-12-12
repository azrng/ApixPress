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
            saveAsync: (id, opacity, _) => { saved.Add((id, opacity)); return Task.FromResult(true); });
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
            saveAsync: (_, _, _) => Task.FromResult(saveSucceeds), cleanup: removed.Add);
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
    public async Task AdditionalPagesFollowTheCurrentImageAndPersistIndependentlyOfReset()
    {
        var saved = new List<(string Id, int Opacity, bool AdditionalPages)>();
        using var viewModel = new BackgroundSettingsViewModel(() => Task.FromResult<string?>("next.jpg"),
            saveAsync: (id, opacity, additionalPages) =>
            {
                saved.Add((id, opacity, additionalPages));
                return Task.FromResult(true);
            });

        await viewModel.LoadAsync("old.jpg", 66, showOnAdditionalPages: true);
        Assert.True(viewModel.HasAdditionalPageBackground);
        Assert.Empty(saved);

        viewModel.ShowOnAdditionalPages = false;
        Assert.True(viewModel.HasImage);
        Assert.False(viewModel.HasAdditionalPageBackground);
        Assert.Equal(("old.jpg", 66, false), saved.Last());

        viewModel.ShowOnAdditionalPages = true;
        viewModel.ResetCommand.Execute(null);
        Assert.False(viewModel.HasAdditionalPageBackground);
        Assert.Equal((string.Empty, 66, true), saved.Last());

        await viewModel.ChooseCommand.ExecuteAsync(null);
        Assert.True(viewModel.HasAdditionalPageBackground);
        Assert.Equal(("next.jpg", 66, true), saved.Last());
    }

    [Fact]
    public async Task UnavailableImageCanBeResetWithoutChangingScope()
    {
        var saved = new List<(string Id, bool AdditionalPages)>();
        using var viewModel = new BackgroundSettingsViewModel(() => Task.FromResult<string?>(null),
            loadAsync: _ => throw new FileNotFoundException(), saveAsync: (id, _, additionalPages) =>
            {
                saved.Add((id, additionalPages));
                return Task.FromResult(true);
            });

        await viewModel.LoadAsync("missing.jpg", 75, showOnAdditionalPages: true);
        Assert.True(viewModel.CanReset);
        Assert.False(viewModel.HasAdditionalPageBackground);
        Assert.Empty(saved);

        await viewModel.ChooseCommand.ExecuteAsync(null);
        Assert.True(viewModel.CanReset);

        viewModel.ShowOnAdditionalPages = false;
        Assert.Equal(("missing.jpg", false), saved.Last());
        viewModel.ResetCommand.Execute(null);
        Assert.Equal((string.Empty, false), saved.Last());
        Assert.False(viewModel.CanReset);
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
