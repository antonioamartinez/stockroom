using System.Diagnostics;
using System.Reflection;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;
using FlaUI.UIA3;
using Stockroom.Core.Models;
using Stockroom.Core.Persistence;
using Stockroom.Core.Services;

namespace Stockroom.UiTests;

/// <summary>
/// Starts Stockroom.Wpf.exe on a data file in a fresh temporary folder and finds its main window.
/// Disposing closes the app and deletes the folder, so no test touches the user's own inventory.
/// </summary>
public sealed class AppSession : IDisposable
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    private readonly string _directory;
    private readonly Application _app;
    private readonly UIA3Automation _automation;

    private AppSession(string directory, Application app, UIA3Automation automation, Window window)
    {
        _directory = directory;
        _app = app;
        _automation = automation;
        Window = window;
    }

    public Window Window { get; }

    public string DataFile => Path.Combine(_directory, "inventory.json");

    /// <summary>Starts the app. With no items the data file does not exist yet, so the app seeds its sample data.</summary>
    public static async Task<AppSession> StartAsync(params InventoryItem[] items)
    {
        var directory = Path.Combine(Path.GetTempPath(), "stockroom-ui-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var dataFile = Path.Combine(directory, "inventory.json");
        if (items.Length > 0)
        {
            var inventory = new InventoryService(new JsonInventoryRepository(dataFile), TimeProvider.System);
            foreach (var item in items)
            {
                Assert.True((await inventory.SaveItemAsync(item, isNew: true)).Succeeded);
            }
        }

        var start = new ProcessStartInfo(AppPath) { UseShellExecute = false };
        start.ArgumentList.Add("--data-file");
        start.ArgumentList.Add(dataFile);

        var app = Application.Launch(start);
        var automation = new UIA3Automation();
        try
        {
            var window = app.GetMainWindow(automation, Timeout)
                ?? throw new InvalidOperationException("Stockroom did not show its main window.");
            return new AppSession(directory, app, automation, window);
        }
        catch
        {
            automation.Dispose();
            app.Kill();
            app.Dispose();
            throw;
        }
    }

    private static string AppPath
    {
        get
        {
            var path = typeof(AppSession).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                .Single(a => a.Key == "StockroomApp").Value!;
            Assert.True(File.Exists(path), $"Build the solution first: {path} does not exist.");
            return path;
        }
    }

    /// <summary>Waits for an element with this automation id to appear anywhere in the window.</summary>
    public AutomationElement Find(string automationId)
    {
        var element = Retry.WhileNull(
            () => Window.FindFirstDescendant(cf => cf.ByAutomationId(automationId)),
            Timeout,
            TimeSpan.FromMilliseconds(100)).Result;
        return element ?? throw new InvalidOperationException($"No element with automation id {automationId} appeared.");
    }

    /// <summary>Waits until the condition holds, failing with <paramref name="what"/> if it never does.</summary>
    public static void WaitUntil(Func<bool> condition, string what)
    {
        var result = Retry.WhileFalse(condition, Timeout, TimeSpan.FromMilliseconds(100));
        Assert.True(result.Result, $"Timed out waiting until {what}.");
    }

    public void Dispose()
    {
        try
        {
            // Asks the window to close and kills the process if it does not exit, for example
            // because a failed test left a message box open.
            _app.Close();
        }
        finally
        {
            _automation.Dispose();
            _app.Dispose();
            try
            {
                Directory.Delete(_directory, recursive: true);
            }
            catch (IOException)
            {
                // The process can hold the data file for a moment after it exits. A leftover temp folder is harmless.
            }
        }
    }
}
