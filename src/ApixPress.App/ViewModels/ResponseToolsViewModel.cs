using ApixPress.App.Services.Interfaces;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ApixPress.App.ViewModels;

public partial class ResponseToolsViewModel(IWorkbenchToolsService service) : ObservableObject
{
    private string _formatted = string.Empty;
    private string _raw = string.Empty;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasField), nameof(CanSaveField))]
    private ResponseField? field;
    [ObservableProperty] private string feedback = string.Empty;
    [ObservableProperty] private bool editingVariable;
    [ObservableProperty] private string variableName = string.Empty;
    [ObservableProperty] private bool overwrite;
    [ObservableProperty] private bool saving;
    [ObservableProperty] private string error = string.Empty;
    [ObservableProperty] private string htmlTitle = string.Empty;
    [ObservableProperty] private string htmlText = string.Empty;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsText), nameof(IsHtml), nameof(Text))]
    private int mode;
    public string EnvironmentLabel => service.EnvironmentLabel;
    public bool HasField => Field != null;
    public bool CanSaveField => Field?.CanSave == true;
    public bool HasConflict => service.ContainsVariable(VariableName.Trim());
    public bool CanPreview => HtmlTitle.Length > 0;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasAttachment), nameof(IsText))]
    private ResponseFileViewModel? attachment;
    public bool HasAttachment => Attachment != null;
    public bool IsText => !HasAttachment && !IsHtml;
    public bool IsHtml => Mode == 2;
    public string Text => Mode == 0 ? _formatted : _raw;

    public void Show(string formatted, string raw, string title = "", string content = "")
    {
        Attachment?.Dispose();
        Attachment = null;
        Field = null;
        EditingVariable = false;
        Feedback = string.Empty;
        _formatted = formatted;
        _raw = raw;
        HtmlTitle = title;
        HtmlText = content;
        Mode = 0;
        OnPropertyChanged(nameof(CanPreview));
        OnPropertyChanged(nameof(Text));
    }

    public void ShowAttachment(ResponseAttachment file, bool canSave, Avalonia.Media.IImage? image = null)
    {
        Show("", "");
        Attachment = new ResponseFileViewModel(file, canSave ? () => service.SaveAttachmentAsync(file) : null, image);
    }

    public void SelectField(int offset) => Field = service.FieldAt(Text, offset);

    partial void OnVariableNameChanged(string value)
    {
        Overwrite = false;
        Error = string.Empty;
        OnPropertyChanged(nameof(HasConflict));
    }

    [RelayCommand]
    private async Task CopyAsync(string kind)
    {
        var value = kind switch { "path" => Field?.Path, "value" => Field?.Value, _ => Text };
        if (value is null) return;
        await service.CopyAsync(value);
        Feedback = kind switch { "path" => "已复制字段路径", "value" => "已复制字段值", _ => "已复制正文" };
    }

    [RelayCommand]
    private void EditVariable()
    {
        if (Field is not { CanSave: true } selected) return;
        VariableName = selected.Name;
        Overwrite = false;
        Error = string.Empty;
        EditingVariable = true;
    }

    [RelayCommand]
    private void CancelVariable() => EditingVariable = false;

    [RelayCommand]
    private async Task SaveVariableAsync()
    {
        if (Field is not { CanSave: true } selected || Saving) return;
        if (string.IsNullOrWhiteSpace(VariableName)) { Error = "请填写变量名"; return; }
        if (HasConflict && !Overwrite) { Error = "请确认覆盖同名变量"; return; }
        Saving = true;
        try
        {
            Error = await service.SaveVariableAsync(VariableName.Trim(), selected.Value, Overwrite) ?? string.Empty;
            if (Error.Length > 0) return;
            EditingVariable = false;
            Feedback = "已保存到当前环境";
        }
        finally { Saving = false; }
    }
}
