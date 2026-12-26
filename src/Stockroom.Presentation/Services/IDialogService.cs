namespace Stockroom.Presentation.Services;

/// <summary>
/// Message boxes behind an interface. The WPF app shows real dialogs; tests use a fake that
/// records what was asked and answers on cue.
/// </summary>
public interface IDialogService
{
    bool Confirm(string title, string message);

    void ShowError(string title, string message);

    void ShowMessage(string title, string message);

    /// <summary>Asks for a file to read. Null when the user cancels.</summary>
    /// <param name="filter">In the Windows file dialog format, for example "CSV files (*.csv)|*.csv".</param>
    string? ChooseFileToOpen(string title, string filter);

    /// <summary>Asks where to write a file. Null when the user cancels.</summary>
    string? ChooseFileToSave(string title, string filter, string suggestedName);

    /// <summary>
    /// Reports an exception nobody expected, such as a disk error. By default it shows the message
    /// like any other error. The WPF app also writes the whole exception to its error log.
    /// </summary>
    void ShowUnexpectedError(Exception exception) => ShowError("Something went wrong", exception.Message);
}

public static class DialogServiceExtensions
{
    /// <summary>The handler every async command uses for unexpected failures.</summary>
    public static Action<Exception> ErrorHandler(this IDialogService dialogs) =>
        dialogs.ShowUnexpectedError;
}
