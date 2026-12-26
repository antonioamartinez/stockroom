# Stockroom

A workshop stockroom needs to know what parts it has, where every change in quantity came from, and what to reorder. Stockroom is a small WPF desktop app for that: a list of parts and supplies, stock received and issued against them, and a dashboard of what is running low.

The app is deliberately small. It exists to show how I structure an MVVM desktop application so that every piece of UI behaviour can be tested without a window, and every line can be explained.

## Design

Three projects with one rule about direction. `Stockroom.Core` holds the records, the business rules in `InventoryService` and the repositories, with no UI and no packages. `Stockroom.Presentation` holds the view models and a small hand-written MVVM toolkit, and targets plain `net10.0`, so it cannot reference WPF. `Stockroom.Wpf` holds XAML and the composition root, and there is not one `.xaml.cs` file in it. Views are `DataTemplate`s keyed by view model type, and navigation deals only in view model types, so no view model can reach a view.

The trade-offs I made on purpose:

- No code-behind costs some convenience. Window events go through `Microsoft.Xaml.Behaviors.Wpf` and startup lives in `Program.cs` instead of `App.xaml.cs`. In return all UI logic sits where a test can reach it.
- The MVVM toolkit is hand-written (under 250 lines in `src/Stockroom.Presentation/Mvvm`). On a team I would most likely use CommunityToolkit.Mvvm. Here the mechanics are the point.
- Commands raise `CanExecuteChanged` explicitly instead of relying on WPF's `CommandManager`. That is more code in each view model, but it keeps the presentation layer free of WPF and makes command state assertable.
- The store is one JSON document, written to a temporary file and swapped in, so it survives a crash mid-write. Several copies of the app can share the file: every read and write holds an exclusive lock on `inventory.json.lock` and reloads the document under it. That costs a parse of the whole file per operation, which is cheap at workshop sizes and would not be at hundreds of thousands of items.

The reliability decisions show up in behaviour. `AsyncRelayCommand` disables itself while running, so a double click on Save cannot write twice, and it routes exceptions to the dialog service instead of losing them in `async void`. Rule violations such as a duplicate SKU or issuing more than is on hand come back as an `OperationResult` naming the field at fault, and the form shows them like any other validation error. Quantity on hand changes only through recorded stock movements, so the history always explains the number on screen.

The component diagram and the decision records are in [docs/architecture.md](docs/architecture.md).

## Testing

`Stockroom.Tests` has 177 xUnit tests covering the stock rules, the JSON store (including two separate processes writing one file at once, run through the small `Stockroom.StoreWriter` console app), the MVVM toolkit, navigation, undo and redo, and every view model. View model tests build the same service container the app builds, through the same `AddStockroomViewModels` registration, with the file store, clock and dialogs swapped for an in-memory repository, a fixed clock and a fake that records what it was asked. They drive the app through navigation the way a user would and assert on what the user would see: field errors, command availability, confirmations asked, data stored.

GitHub Actions builds the whole solution in Release on `ubuntu-latest` and `windows-latest`, the WPF app included (its XAML resources and `Program.cs` compile on Linux through `EnableWindowsTargeting`), then runs the tests. On the Windows runner `Stockroom.UiTests` also starts the real `Stockroom.Wpf.exe` and drives it with FlaUI over Windows UI Automation: it opens on the dashboard and seeds sample data on first run, lists stored items, adds an item through the editor and checks the file, and filters by search text and by the low stock box. It also edits an item from the Edit button and by double-clicking a row, deletes one through the real confirmation box (No first, then Yes), undoes and redoes a delete and an edit with the buttons and with Ctrl+Z and Ctrl+Y, receives and issues stock and checks the count and history, shows the error when more is issued than is on hand, imports and exports a CSV file through the real Windows file dialogs, exports to a name typed as `.json` while the dialog has CSV selected and checks the file is JSON, and shows the empty list message when a search matches nothing. `AccessibilityUiTests` reads the names the way a screen reader would: every text box on the new item form, the stock boxes, the search box, and the items, history and needs reordering grids. A text box added to the new item form without a name fails the build. Each test runs the app on its own temporary data file through `--data-file`. On Linux the project still builds but is not a test project, so `dotnet test` prints that it was skipped. The build fails on any failing test on either runner, and on any compiler warning, because `Directory.Build.props` sets `TreatWarningsAsErrors` with nullable reference types on. The test container is built with `ValidateOnBuild`, so a view model with a dependency nobody registered fails the test run before it can fail at startup. The Ubuntu leg shows the store and view model tests need nothing from Windows.

A second workflow, `dependency-audit.yml`, lists every NuGet package in the solution, direct and transitive, against the known vulnerability advisories and fails if any match. It runs on pushes to `main`, on every pull request and every Monday, so an advisory published after the last change still turns the build red. Dependabot keeps the versions current with weekly grouped pull requests.

## Running it

The app needs Windows and the .NET 10 SDK.

```
dotnet run --project src/Stockroom.Wpf
```

Data lives in `%LOCALAPPDATA%\Stockroom\inventory.json`, with `inventory.json.lock` beside it. Unexpected errors, such as a disk error or a crash at startup, are written with their stack traces to `inventory.json.log` in the same folder, and the error message says where. When the log passes 1 MB it moves to `inventory.json.log.old` and a new one starts. The first run adds a few sample items. Delete the data file to start again, or pass `--data-file <path>` to use another file (its lock file sits beside it). The option name ignores case. `--data-file` with no path after it, or written another way such as `--data-file=x.json`, stops the app with an error instead of falling back to the default file.

To back up, copy `inventory.json` while the app is closed. It holds every item and its whole stock history, and the lock file does not need copying. To restore, put the copy back in place of the original, or run the app on it with `--data-file`. `JsonInventoryRepositoryTests` restores a copied file into an empty folder and checks that the items and movements come back.

The tests run on Windows, Linux or macOS:

```
dotnet test
```

The same package check the audit workflow runs:

```
dotnet list Stockroom.slnx package --vulnerable --include-transitive
```

## How it is laid out

| Project | Target | What it holds |
| --- | --- | --- |
| `Stockroom.Core` | `net10.0` | The item and stock movement records, the business rules in `InventoryService` and `ItemRules`, an in-memory and a JSON file repository, and CSV and JSON import and export under `Transfer/`. No UI, no packages. |
| `Stockroom.Presentation` | `net10.0` | The MVVM toolkit (`Mvvm/`), navigation, the dialog interface and every view model. It cannot reference WPF, which is the point. |
| `Stockroom.Wpf` | `net10.0-windows` | XAML, the composition root in `Program.cs`, and the WPF implementation of the dialog service. |
| `Stockroom.Tests` | `net10.0` | xUnit tests for the rules, the file store, the toolkit, navigation and the view models. |
| `Stockroom.StoreWriter` | `net10.0` | A console app the file store tests start twice, so two processes write one inventory file at the same time. Not part of the app. |
| `Stockroom.UiTests` | `net10.0-windows` | UI automation tests that run the built app with FlaUI (UIA3). They find controls by `AutomationProperties.AutomationId`. Windows only. |

## Design notes

### No code-behind, including the window and the app

There is no `App.xaml`. `Program.cs` builds the service container, merges the theme and view dictionaries into a plain `Application`, loads `ShellWindow.xaml` and sets its `DataContext` to `ShellViewModel`. That file is the one place that knows every layer.

None of the XAML files declare `x:Class`. Each view is a `DataTemplate` keyed by its view model type, kept in its own resource dictionary under `Views/`. The shell has a `ContentControl` bound to the current view model, and WPF picks the template.

`Loaded` on the window runs `InitializeCommand` through an `EventTrigger`, and `MouseDoubleClick` on a grid runs the open or edit command the same way. Keyboard shortcuts use plain `KeyBinding`s.

### Commands that are honest about async work

`ICommand.Execute` returns `void`, so async commands are usually `async void` lambdas that lose exceptions and allow double submits. `AsyncRelayCommand` exposes `IsRunning` and returns false from `CanExecute` while running. Its one `async void` method wraps `ExecuteAsync`, which returns the real task, so tests await that task instead of sleeping. Exceptions go to an error handler passed in by the view model (every view model uses the dialog service for this). Without a handler the exception rethrows on the UI thread, where it is loud.

### Validation belongs to the view model

`ValidatableObject` implements `INotifyDataErrorInfo`. WPF's binding engine picks the errors up and the theme shows the message under the field. Tests read the same errors through `GetErrors`.

Numeric inputs such as reorder level and unit cost are `string` properties on the editor. If they were `int` and `decimal`, typing "abc" would fail inside the binding converter, the view model would never hear about it, and Save could still be enabled. As strings, bad input becomes an ordinary validation error and Save stays disabled.

A new form opens without errors. Fields are checked as they change, and untouched fields are only checked when Save is pressed. Rules that need the data, such as a unique SKU, live in `InventoryService` and come back to the field through `OperationResult.MemberName`.

### Smaller choices worth asking about

**Navigation remembers types, not instances.** The back stack holds the view model type and its parameter. Going back resolves a fresh view model, so it shows current data and no stale page stays in memory. A page can block navigation by implementing `INavigationGuard`, which the editor uses to ask before discarding unsaved changes.

**Saving an item never changes its quantity.** Saving an existing item keeps the stored quantity whatever the form sends. A new item's starting quantity is recorded as an opening balance movement.

**Expected failures are results, exceptions are for the unexpected.** Issuing more stock than is on hand returns a failed `OperationResult`. A disk error throws, and the command's error handler reports it.

**Undo covers adds, edits and deletes.** `UndoHistory` is one app-wide stack of up to 100 changes, so it survives moving between pages. The editor records a save, the list records a delete, and the Items page has Undo and Redo buttons with Ctrl+Z, Ctrl+Y and Ctrl+Shift+Z. Undoing a delete puts back the item with its id, quantity and stock history. Undoing an add deletes the item and keeps what it deleted, so Redo restores it exactly. If stock has moved since the item's opening balance, undoing the add asks first, because it would delete that history too. Undoing an edit puts back the old details and leaves quantity alone, so stock moved in between is not lost. Stock adjustments are not undoable: the movement history is the record of what happened, and a correction is another movement. If an undo can no longer work, for example because another item has taken the SKU since, the reason is shown and that change leaves the history so it can't block the ones behind it. If an undo or redo fails with an error instead, such as a disk error, the change stays where it was so it can be tried again. Undo and Redo are each disabled while the other runs, so pressing Ctrl+Y during a slow undo cannot run both at once and reorder the history. The history is kept in memory and ends when the app closes.

**Filtering swaps the list in one change.** `ItemListViewModel.Items` is a new array after every search keystroke or filter change, set with one `PropertyChanged`. Clearing and refilling an `ObservableCollection` would raise a reset and then one add per matching row, and the grid would handle each. With one swap the grid rebinds once and its row virtualisation only builds the rows on screen. The selection is kept when the selected item still matches.

**Items are immutable records.** Lists bind straight to `InventoryItem` because nothing can change one in place. Edits go through the editor view model and a `with` expression.

**A failed write drops the cache.** If persisting fails, the repository discards its in-memory copy so the next read reloads instead of serving data that was never stored. The JSON store goes further and reloads under its file lock on every call, because another process may have written since. That keeps one process from wiping out another's changes to other items, and keeps unique SKUs and stock balances right across processes. It does not merge edits to the same item: if two copies of the app save changes to one item's details, the last save wins. Saving an edit to an item another copy has deleted fails with "This item no longer exists." instead of bringing it back.

**The lock file stays.** `inventory.json.lock` is opened with no sharing for each operation and never deleted. Deleting it would let one process hold a lock on the old file while another creates a new one and locks that. A process that waits more than ten seconds for the lock gives up with an error instead of hanging.

## Known limits

- The UI automation tests run the main path of each feature, not every branch. Paths such as an import with clashing SKUs or a bad file, JSON import, cancelling a file dialog, the editor's Cancel and its unsaved-changes prompt, undoing an add, Ctrl+Shift+Z, Esc in the search box, Refresh, Back, and the dashboard's stock value and low stock list are covered by the view model tests only, so a broken binding there shows up only when the app runs.
- The dialog tests find the file name box and the message box buttons by their English labels (`File name:`, Yes, No, OK), so they assume an English Windows, as GitHub's runners are.

## License

MIT. See `LICENSE`.
