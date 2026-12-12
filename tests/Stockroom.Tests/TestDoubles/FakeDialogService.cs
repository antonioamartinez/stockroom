using Stockroom.Presentation.Services;

namespace Stockroom.Tests.TestDoubles;

/// <summary>Answers confirmations and file dialogs on cue and records everything shown.</summary>
public sealed class FakeDialogService : IDialogService
{
    public bool ConfirmResult { get; set; } = true;

    public List<string> Confirmations { get; } = [];

    public List<string> Errors { get; } = [];

    public bool Confirm(string title, string message)
    {
        Confirmations.Add(message);
        return ConfirmResult;
    }

    public List<string> Messages { get; } = [];

    /// <summary>What the open file dialog returns. Null means the user cancelled.</summary>
    public string? FileToOpen { get; set; }

    /// <summary>What the save file dialog returns. Null means the user cancelled.</summary>
    public string? FileToSave { get; set; }

    public void ShowError(string title, string message) => Errors.Add(message);

    public void ShowMessage(string title, string message) => Messages.Add(message);

    public string? ChooseFileToOpen(string title, string filter) => FileToOpen;

    public string? ChooseFileToSave(string title, string filter, string suggestedName) => FileToSave;
}
