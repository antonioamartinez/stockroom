using System.IO;
using System.Windows;
using Microsoft.Win32;
using Stockroom.Presentation.Services;

namespace Stockroom.Wpf.Services;

/// <summary>The real message boxes and file dialogs, owned by the main window so they stay on top of it.</summary>
internal sealed class MessageBoxDialogService(ErrorLog errorLog) : IDialogService
{
    public bool Confirm(string title, string message) =>
        Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    public void ShowError(string title, string message) =>
        Show(message, title, MessageBoxButton.OK, MessageBoxImage.Error, MessageBoxResult.OK);

    public void ShowUnexpectedError(Exception exception)
    {
        errorLog.Write("Command failed", exception);
        ShowError("Something went wrong", $"{exception.Message}\n\n{errorLog.DetailsNote}");
    }

    public void ShowMessage(string title, string message) =>
        Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information, MessageBoxResult.OK);

    public string? ChooseFileToOpen(string title, string filter)
    {
        var dialog = new OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true };
        return dialog.ShowDialog(Application.Current?.MainWindow) == true ? dialog.FileName : null;
    }

    public string? ChooseFileToSave(string title, string filter, string suggestedName)
    {
        var dialog = new SaveFileDialog { Title = title, Filter = filter, FileName = suggestedName, AddExtension = true };
        if (dialog.ShowDialog(Application.Current?.MainWindow) != true)
        {
            return null;
        }

        // The dialog only asked about replacing the name it built, so ask again for the name that will be written.
        var path = SaveFileName.WithoutAddedExtension(dialog.FileName, filter);
        return path == dialog.FileName
            || !File.Exists(path)
            || Confirm(title, $"{Path.GetFileName(path)} already exists.\nDo you want to replace it?")
                ? path
                : null;
    }

    private static MessageBoxResult Show(
        string message, string title, MessageBoxButton buttons, MessageBoxImage image, MessageBoxResult defaultResult)
    {
        var owner = Application.Current?.MainWindow;
        return owner is null
            ? MessageBox.Show(message, title, buttons, image, defaultResult)
            : MessageBox.Show(owner, message, title, buttons, image, defaultResult);
    }
}
