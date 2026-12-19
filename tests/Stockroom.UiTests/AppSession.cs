using System.Diagnostics;
using System.Reflection;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;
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

    /// <summary>Goes to the Items page and waits for the grid to show this many rows.</summary>
    public Grid OpenItems(int expectedRows)
    {
        Find("NavItems").AsButton().Invoke();
        var grid = Find("ItemsGrid").AsGrid();
        WaitUntil(() => grid.RowCount == expectedRows, $"the grid shows {expectedRows} rows");
        return grid;
    }

    /// <summary>The grid row whose SKU cell holds this SKU, or null.</summary>
    public static GridRow? RowFor(Grid grid, string sku) =>
        grid.Rows.FirstOrDefault(row => row.Cells.Any(cell => cell.Value == sku));

    /// <summary>A path in this session's temporary folder, deleted with it.</summary>
    public string PathFor(string fileName) => Path.Combine(_directory, fileName);

    /// <summary>
    /// Waits for a window with this title from the app, such as a message box or a file dialog.
    /// Windows owned by the main window usually appear under it, but a desktop search by process
    /// covers the case where they don't.
    /// </summary>
    public Window FindDialog(string title)
    {
        var dialog = Retry.WhileNull(() => LookForDialog(title), Timeout, TimeSpan.FromMilliseconds(100)).Result;
        return dialog ?? throw new InvalidOperationException($"No window titled {title} appeared.");
    }

    /// <summary>Waits until no window with this title is open. A closed window's element can still answer, so this searches again.</summary>
    public void WaitForDialogToClose(string title) =>
        WaitUntil(() => LookForDialog(title) is null, $"the {title} window closes");

    private Window? LookForDialog(string title) =>
        Window.ModalWindows.FirstOrDefault(w => w.Title == title)
        ?? _automation.GetDesktop()
            .FindFirstChild(cf => cf.ByProcessId(_app.ProcessId).And(cf.ByName(title)).And(cf.ByControlType(ControlType.Window)))
            ?.AsWindow();

    /// <summary>The text of a message box, all its labels joined.</summary>
    public static string TextOf(Window dialog) =>
        string.Join("\n", dialog.FindAllDescendants(cf => cf.ByControlType(ControlType.Text)).Select(t => t.Name));

    /// <summary>Presses a message box button by its label, such as Yes, No or OK, and waits for the box to close.</summary>
    public void Press(Window dialog, string button)
    {
        var target = Retry.WhileNull(
            () => dialog.FindFirstDescendant(cf => cf.ByControlType(ControlType.Button).And(cf.ByName(button))),
            Timeout,
            TimeSpan.FromMilliseconds(100)).Result
            ?? throw new InvalidOperationException($"The {dialog.Title} box has no {button} button.");
        var title = dialog.Title;
        target.AsButton().Invoke();
        WaitForDialogToClose(title);
    }

    /// <summary>Types a full path into the file name box of an open or save dialog and confirms it.</summary>
    public void ChooseFile(string dialogTitle, string path)
    {
        var dialog = FindDialog(dialogTitle);
        var fileName = Retry.WhileNull(
            () => dialog.FindFirstDescendant(cf => cf.ByControlType(ControlType.Edit).And(cf.ByName("File name:"))),
            Timeout,
            TimeSpan.FromMilliseconds(100)).Result
            ?? throw new InvalidOperationException($"The {dialogTitle} dialog has no file name box.");
        // Typed rather than set through the value pattern: the save dialog ignores a value set that
        // way and saves under its suggested name.
        var box = fileName.AsTextBox();
        box.Focus();
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_A);
        Keyboard.Type(path);
        WaitUntil(() => box.Text == path, "the file name box holds the path");
        Keyboard.Type(VirtualKeyShort.ENTER);
        WaitForDialogToClose(dialogTitle);
    }

    /// <summary>Brings the main window to the front, focuses <paramref name="target"/> and sends it a key chord, such as Ctrl+Z.</summary>
    public void PressKeys(AutomationElement target, params VirtualKeyShort[] keys)
    {
        Window.SetForeground();
        target.Focus();
        Wait.UntilInputIsProcessed();
        Keyboard.TypeSimultaneously(keys);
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
