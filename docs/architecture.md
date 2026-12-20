# Architecture

Stockroom is three production projects and one test project. Dependencies point one way: `Stockroom.Wpf` knows about everything, `Stockroom.Presentation` knows about `Stockroom.Core`, and `Stockroom.Core` knows about nothing but the base library. `Program.cs` in `Stockroom.Wpf` is the composition root and the only file that sees every layer. The tests build the same container through the same `AddStockroomViewModels` registration and replace only the edges: the repository, the clock and the dialogs.

## Components and data flow

```mermaid
flowchart TB
  subgraph Wpf["Stockroom.Wpf (net10.0-windows)"]
    Program["Program.cs<br/>composition root"]
    Shell["ShellWindow.xaml"]
    Views["Views/*.xaml<br/>DataTemplate per view model type"]
    MsgBox["MessageBoxDialogService"]
  end

  subgraph Pres["Stockroom.Presentation (net10.0, no WPF)"]
    ShellVM["ShellViewModel"]
    Nav["NavigationService<br/>back stack of type + parameter"]
    Pages["DashboardViewModel<br/>ItemListViewModel<br/>ItemEditorViewModel"]
    StockVM["StockAdjustmentViewModel"]
    Undo["UndoHistory<br/>app-wide undo and redo stacks"]
    Mvvm["Mvvm/<br/>ObservableObject, ValidatableObject,<br/>RelayCommand, AsyncRelayCommand"]
    Dialogs["IDialogService"]
  end

  subgraph Core["Stockroom.Core (net10.0)"]
    Service["InventoryService<br/>rules, OperationResult"]
    Repo["IInventoryRepository"]
    DocRepo["DocumentInventoryRepository<br/>one document, async gate"]
    Json["JsonInventoryRepository<br/>file lock, temp file + replace"]
    Mem["InMemoryInventoryRepository"]
  end

  File[("inventory.json")]
  Tests["Stockroom.Tests<br/>TestApp, FakeDialogService, FixedTimeProvider"]

  Program -->|"builds container,<br/>sets DataContext"| Shell
  Shell -->|"binds Navigation.Current"| ShellVM
  Shell -.->|"WPF picks template"| Views
  ShellVM --> Nav
  Nav -->|"resolves from IServiceProvider"| Pages
  Pages -->|"NavigateToAsync / GoBackAsync"| Nav
  Pages -->|"creates for an existing item"| StockVM
  Pages -->|"record saves and deletes,<br/>run Undo and Redo"| Undo
  Undo --> Service
  Pages --> Service
  StockVM --> Service
  Pages --> Dialogs
  MsgBox -.->|implements| Dialogs
  Pages -.->|"built on"| Mvvm
  Service --> Repo
  DocRepo -.->|implements| Repo
  Json --> DocRepo
  Mem --> DocRepo
  Json --> File
  Tests -->|"AddStockroomViewModels<br/>+ in-memory store"| Nav
  Tests --> Mem
```

A user action reaches a view model as a command bound in XAML. The view model calls `InventoryService`, which applies the rules and returns an `OperationResult`. The repository holds the whole inventory as one `InventoryDocument`, serialises reads and writes through a single `SemaphoreSlim`, and asks its subclass to persist after each write. The JSON store is shared between processes, so inside that gate it also takes an exclusive lock on `inventory.json.lock` and reloads the document before every read or write. Rules that read before they write, such as "stock never below zero" and unique SKUs, run inside `UpdateAsync`: the service passes a function that sees the current items and returns what to save, and the repository runs it and the save under the same lock. A check made in one call and a write made in another could both pass for two overlapping adjustments, so the service never splits them. When a page wants to move, it asks `NavigationService` for a view model type, the service resolves a new instance from the container and sets `Current`, and the shell's `ContentControl` shows whatever template matches.

## ADR 1: Views are XAML only, with no code-behind

**Context.** Logic in `.xaml.cs` files can only be exercised by running a window, and a code-behind file makes it easy for event handlers to grow into a second, untested presentation layer.

**Decision.** No XAML file declares `x:Class`, and the repository has no `.xaml.cs` file and no `App.xaml`. `Program.cs` starts a plain `Application`, merges `Resources/Theme.xaml` and `Views/ViewTemplates.xaml`, loads `ShellWindow.xaml` with `Application.LoadComponent` and sets its `DataContext` to `ShellViewModel`. Each view is a `DataTemplate` keyed by its view model type. Events that must reach a view model (`Loaded` on the window, `MouseDoubleClick` on the grids) go through `EventTrigger` and `InvokeCommandAction` from `Microsoft.Xaml.Behaviors.Wpf`, and shortcuts use `KeyBinding`.

**Consequences.** Everything a view does is a binding, a command or a behavior, so the behaviour lives in view models that tests drive directly. Things a designer would usually do in code-behind need a view model property or a behavior instead. The view model tests never load the XAML. `Stockroom.UiTests` runs the built app on the Windows CI runner and catches a broken binding on the paths it covers (opening, adding, editing and deleting items, filtering, undo and redo, stock adjustments, import and export); a broken binding elsewhere still shows up only when the app runs.

## ADR 2: A hand-written MVVM toolkit that does not depend on WPF

**Context.** The presentation layer needs property change notification, commands and validation. WPF's `CommandManager.RequerySuggested` would refresh command state automatically, but it lives in WPF and re-queries every command on every input event. Async commands written as `async void` lambdas lose exceptions and allow double submits.

**Decision.** `Stockroom.Presentation/Mvvm` holds `ObservableObject`, `ValidatableObject`, `RelayCommand`, `RelayCommand<T>` and `AsyncRelayCommand`, and the project targets plain `net10.0`. Commands implement `IRelayCommand` and the owning view model calls `RaiseCanExecuteChanged` when the inputs to `CanExecute` change. `AsyncRelayCommand` reports `IsRunning`, refuses to run while running, exposes `ExecuteAsync` for tests, and passes exceptions to a handler that every view model takes from `IDialogService.ErrorHandler()`. `RelayCommand<T>` treats a parameter of the wrong type as "cannot execute" instead of throwing inside a binding.

**Consequences.** The presentation layer builds and tests on any OS, and command availability is something a test can assert at a known moment. Each view model has to remember to raise `CanExecuteChanged`, which is the price of not using `CommandManager`. A team project would more likely take CommunityToolkit.Mvvm and its source generators; here the mechanics are the subject.

## ADR 3: Validation lives in the view model, and business rules report back to a field

**Context.** WPF can validate in binding converters, but a conversion failure never reaches the view model, so a form could show an error while its Save command stays enabled. Some rules, such as a unique SKU, need the stored data and cannot be checked by the form alone.

**Decision.** `ValidatableObject` implements `INotifyDataErrorInfo`, and the editor and stock panel set errors per property as values change. Numeric inputs are `string` properties parsed by `InputParsing`, so bad text becomes an ordinary validation error. Untouched fields are only validated when Save runs. `InventoryService` returns `OperationResult<T>` with a `MemberName`, and `ItemEditorViewModel` maps that name onto its own field so a duplicate SKU appears under the SKU box. `StockAdjustmentViewModel` puts a refused issue on its quantity field the same way.

**Consequences.** Save is disabled whenever the form has errors, and the errors a user sees are the ones tests read through `GetErrors`. Expected failures travel as data and exceptions are left for the unexpected. The view model carries string properties and parsing code that a typed binding would otherwise hide.

## ADR 4: View-model-first navigation resolved from the DI container

**Context.** Pages need their dependencies injected, need to load data when shown, and the editor needs a way to stop the user leaving with unsaved changes. Keeping page instances on a back stack would keep stale data and memory alive.

**Decision.** `NavigationService` takes an `IServiceProvider` and resolves a new view model for every navigation. Its back stack stores the view model type and the parameter, not the instance. Pages that load data implement `INavigationAware`, and pages that may refuse to be left implement `INavigationGuard`, which `ItemEditorViewModel` uses to confirm discarding changes. `AddStockroomViewModels` registers navigation and `ShellViewModel` as singletons and the pages as transient. The container is built with `ValidateOnBuild` and `ValidateScopes` in both `Program.cs` and the test `TestApp`.

**Consequences.** Going back always shows current data, and no view model holds a reference to a view or to another page. A missing registration fails when the container is built rather than on first navigation, and the composition test checks the lifetimes. Navigation by type means the parameter is an `object?` that each page pattern-matches (the editor expects a `Guid`), so a wrong parameter is not a compile error; the view model tests cover the parameters each page receives.
