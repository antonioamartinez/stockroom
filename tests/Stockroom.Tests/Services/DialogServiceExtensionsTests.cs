using Stockroom.Presentation.Services;
using Stockroom.Tests.TestDoubles;

namespace Stockroom.Tests.Services;

public class DialogServiceExtensionsTests
{
    [Fact]
    public void Command_errors_show_the_message_by_default()
    {
        var fake = new FakeDialogService();
        IDialogService dialogs = fake;

        dialogs.ErrorHandler()(new IOException("The disk is full."));

        Assert.Equal(["The disk is full."], fake.Errors);
    }

    [Fact]
    public void Command_errors_reach_the_dialog_service_as_the_exception_so_it_can_log_it()
    {
        var dialogs = new LoggingDialogService();
        var error = new IOException("The disk is full.");

        dialogs.ErrorHandler()(error);

        Assert.Same(error, Assert.Single(dialogs.Unexpected));
    }

    /// <summary>Stands in for the WPF dialog service, which writes unexpected errors to its log.</summary>
    private sealed class LoggingDialogService : IDialogService
    {
        public List<Exception> Unexpected { get; } = [];

        public void ShowUnexpectedError(Exception exception) => Unexpected.Add(exception);

        public bool Confirm(string title, string message) => throw new NotSupportedException();

        public void ShowError(string title, string message) => throw new NotSupportedException();

        public void ShowMessage(string title, string message) => throw new NotSupportedException();

        public string? ChooseFileToOpen(string title, string filter) => throw new NotSupportedException();

        public string? ChooseFileToSave(string title, string filter, string suggestedName) => throw new NotSupportedException();
    }
}
