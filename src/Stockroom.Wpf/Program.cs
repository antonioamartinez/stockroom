using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Markup;
using Microsoft.Extensions.DependencyInjection;
using Stockroom.Core.Persistence;
using Stockroom.Core.Services;
using Stockroom.Presentation;
using Stockroom.Presentation.Services;
using Stockroom.Presentation.ViewModels;
using Stockroom.Wpf.Services;

namespace Stockroom.Wpf;

/// <summary>
/// The composition root. This replaces App.xaml.cs: it builds the container, loads the XAML
/// resources, creates the window and hands it the shell view model. It is the only place that
/// knows about every layer.
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        string? dataFileArgument;
        try
        {
            dataFileArgument = CommandLine.DataFile(args);
        }
        catch (ArgumentException e)
        {
            MessageBox.Show(e.Message, "Stockroom could not start", MessageBoxButton.OK, MessageBoxImage.Error);
            return 2;
        }

        var dataFile = dataFileArgument ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Stockroom", "inventory.json");
        var errorLog = new ErrorLog(ErrorLog.PathFor(dataFile), TimeProvider.System);

        // An exception on another thread ends the process, and an unobserved task loses its
        // exception. Neither can show a message, so both are at least written down.
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception exception)
            {
                errorLog.Write("Unhandled error", exception);
            }
        };
        TaskScheduler.UnobservedTaskException += (_, e) => errorLog.Write("Unobserved task error", e.Exception);

        try
        {
            return Run(dataFile, errorLog);
        }
        catch (Exception e)
        {
            // Startup failed before the window could report it, for example the sample data could not be written.
            errorLog.Write("Startup failed", e);
            MessageBox.Show($"{e.Message}\n\n{errorLog.DetailsNote}", "Stockroom could not start", MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
    }

    private static int Run(string dataFile, ErrorLog errorLog)
    {
        var isFirstRun = !File.Exists(dataFile);

        using var services = new ServiceCollection()
            .AddSingleton(TimeProvider.System)
            .AddSingleton(errorLog)
            .AddSingleton<IInventoryRepository>(new JsonInventoryRepository(dataFile))
            .AddSingleton<InventoryService>()
            .AddSingleton<IDialogService, MessageBoxDialogService>()
            .AddStockroomViewModels()
            .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        if (isFirstRun)
        {
            // No UI thread context exists yet, so blocking here cannot deadlock.
            SampleData.SeedAsync(services.GetRequiredService<InventoryService>()).GetAwaiter().GetResult();
        }

        // WPF formats bound values as en-US unless told otherwise. Match the user's culture so the
        // currency shown in grids agrees with what the editor accepts.
        FrameworkElement.LanguageProperty.OverrideMetadata(
            typeof(FrameworkElement),
            new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(CultureInfo.CurrentCulture.IetfLanguageTag)));

        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        app.Resources.MergedDictionaries.Add(Load<ResourceDictionary>("Resources/Theme.xaml"));
        app.Resources.MergedDictionaries.Add(Load<ResourceDictionary>("Views/ViewTemplates.xaml"));

        // Async commands report their own errors. This is the last line of defence for anything else.
        var dialogs = services.GetRequiredService<IDialogService>();
        app.DispatcherUnhandledException += (_, e) =>
        {
            errorLog.Write("Unhandled UI error", e.Exception);
            dialogs.ShowError("Unexpected error", $"{e.Exception.Message}\n\n{errorLog.DetailsNote}");
            e.Handled = true;
        };

        var shell = Load<Window>("ShellWindow.xaml");
        shell.DataContext = services.GetRequiredService<ShellViewModel>();
        return app.Run(shell);
    }

    /// <summary>Loads compiled XAML from this assembly. The files have no x:Class, so there is no code-behind to pair with.</summary>
    private static T Load<T>(string path) =>
        (T)Application.LoadComponent(new Uri($"/Stockroom.Wpf;component/{path}", UriKind.Relative));
}
