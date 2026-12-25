using System.ComponentModel;
using Stockroom.Core.Models;
using Stockroom.Core.Services;
using Stockroom.Core.Transfer;
using Stockroom.Presentation.Mvvm;
using Stockroom.Presentation.Navigation;
using Stockroom.Presentation.Services;
using Stockroom.Presentation.Undo;

namespace Stockroom.Presentation.ViewModels;

/// <summary>
/// Searchable list of items. Filtering happens here rather than in a WPF CollectionView, so it is
/// plain code with tests and no dependency on WPF. Each filter builds a new list and swaps it in
/// with one property change, so the grid rebinds once instead of handling a reset and an add per row.
/// Undo and Redo live on this page because it is where adds, edits and deletes land, and the list
/// reloads after each one.
/// </summary>
public sealed class ItemListViewModel : ObservableObject, INavigationAware
{
    private const string FileFilter = "CSV file (*.csv)|*.csv|JSON file (*.json)|*.json";

    private readonly InventoryService _inventory;
    private readonly INavigationService _navigation;
    private readonly IDialogService _dialogs;
    private readonly UndoHistory _history;
    private IReadOnlyList<InventoryItem> _allItems = [];
    private IReadOnlyList<InventoryItem> _items = [];
    private string _searchText = "";
    private bool _lowStockOnly;
    private InventoryItem? _selectedItem;
    private bool _hasLoaded;

    public ItemListViewModel(InventoryService inventory, INavigationService navigation, IDialogService dialogs, UndoHistory history)
    {
        _inventory = inventory;
        _navigation = navigation;
        _dialogs = dialogs;
        _history = history;
        var onError = dialogs.ErrorHandler();

        AddCommand = new AsyncRelayCommand(() => navigation.NavigateToAsync<ItemEditorViewModel>(), onError: onError);
        EditCommand = new AsyncRelayCommand(EditSelectedAsync, () => SelectedItem is not null, onError);
        DeleteCommand = new AsyncRelayCommand(DeleteSelectedAsync, () => SelectedItem is not null, onError);
        RefreshCommand = new AsyncRelayCommand(LoadAsync, onError: onError);
        ClearSearchCommand = new RelayCommand(() => SearchText = "");
        // Each history step waits on the other, so Ctrl+Y during a slow undo cannot run both at once
        // and reorder the stacks.
        UndoCommand = new AsyncRelayCommand(UndoAsync, () => history.CanUndo && !IsHistoryStepRunning(), onError);
        RedoCommand = new AsyncRelayCommand(RedoAsync, () => history.CanRedo && !IsHistoryStepRunning(), onError);
        UndoCommand.PropertyChanged += (_, e) => RaiseWhenRunningChanges(e, RedoCommand);
        RedoCommand.PropertyChanged += (_, e) => RaiseWhenRunningChanges(e, UndoCommand);
        ImportCommand = new AsyncRelayCommand(ImportAsync, onError: onError);
        ExportCommand = new AsyncRelayCommand(ExportAsync, onError: onError);
    }

    /// <summary>The items that pass the filter. Replaced, never changed in place.</summary>
    public IReadOnlyList<InventoryItem> Items
    {
        get => _items;
        private set => SetProperty(ref _items, value);
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value))
            {
                ApplyFilter();
            }
        }
    }

    public bool LowStockOnly
    {
        get => _lowStockOnly;
        set
        {
            if (SetProperty(ref _lowStockOnly, value))
            {
                ApplyFilter();
            }
        }
    }

    public InventoryItem? SelectedItem
    {
        get => _selectedItem;
        set
        {
            if (SetProperty(ref _selectedItem, value))
            {
                EditCommand.RaiseCanExecuteChanged();
                DeleteCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string Summary => $"Showing {Items.Count} of {_allItems.Count} items";

    /// <summary>
    /// Says why the list has no rows, or null when it has some. Also null before the first load, so a
    /// page that is still reading the file never claims the inventory is empty.
    /// </summary>
    public string? EmptyMessage =>
        !_hasLoaded || Items.Count > 0 ? null
        : _allItems.Count == 0 ? "No items yet. Add one, or import a CSV or JSON file."
        : "No items match the search or filter.";

    public bool IsEmpty => EmptyMessage is not null;

    public AsyncRelayCommand AddCommand { get; }

    public AsyncRelayCommand EditCommand { get; }

    public AsyncRelayCommand DeleteCommand { get; }

    public AsyncRelayCommand RefreshCommand { get; }

    public RelayCommand ClearSearchCommand { get; }

    /// <summary>Takes back the last add, edit or delete. Bound to Ctrl+Z.</summary>
    public AsyncRelayCommand UndoCommand { get; }

    /// <summary>Makes the last undone change again. Bound to Ctrl+Y and Ctrl+Shift+Z.</summary>
    public AsyncRelayCommand RedoCommand { get; }

    public string UndoToolTip => _history.NextUndo is { } change ? $"Undo {change} (Ctrl+Z)" : "Nothing to undo";

    public string RedoToolTip => _history.NextRedo is { } change ? $"Redo {change} (Ctrl+Y)" : "Nothing to redo";

    public async Task OnNavigatedToAsync(object? parameter)
    {
        // The editor may have recorded a change since this page was last shown.
        RefreshUndoState();
        await LoadAsync();
    }

    /// <summary>Adds items from a CSV or JSON file. Nothing is imported if any row is invalid.</summary>
    public AsyncRelayCommand ImportCommand { get; }

    /// <summary>Writes every item, not just the filtered ones, to a CSV or JSON file.</summary>
    public AsyncRelayCommand ExportCommand { get; }

    private async Task LoadAsync()
    {
        _allItems = await _inventory.GetItemsAsync();
        _hasLoaded = true;
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        var selectedId = SelectedItem?.Id;
        var search = SearchText.Trim();

        Items = _allItems.Where(i => Matches(i, search) && (!LowStockOnly || i.IsLowStock)).ToArray();
        SelectedItem = Items.FirstOrDefault(i => i.Id == selectedId);
        OnPropertyChanged(nameof(Summary));
        OnPropertyChanged(nameof(EmptyMessage));
        OnPropertyChanged(nameof(IsEmpty));
    }

    private static bool Matches(InventoryItem item, string search) =>
        search.Length == 0
        || item.Sku.Contains(search, StringComparison.OrdinalIgnoreCase)
        || item.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
        || item.Category.Contains(search, StringComparison.OrdinalIgnoreCase);

    private async Task ImportAsync()
    {
        if (_dialogs.ChooseFileToOpen("Import items", "Item files (*.csv;*.json)|*.csv;*.json|" + FileFilter) is not { } path)
        {
            return;
        }

        var contents = await ItemFile.ReadAsync(path);
        if (!contents.IsValid)
        {
            _dialogs.ShowError("Nothing was imported", "Fix these problems in the file and import it again:\n\n" + Summarize(contents.Errors));
            return;
        }

        if (contents.Records.Count == 0)
        {
            _dialogs.ShowMessage("Nothing to import", "The file has a header but no items.");
            return;
        }

        var stored = (await _inventory.GetItemsAsync()).Select(i => i.Sku).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var clashes = contents.Records.Where(r => stored.Contains(r.Sku)).Select(r => r.Sku).ToList();
        var handling = ExistingSkuHandling.Skip;
        if (clashes.Count > 0 && _dialogs.Confirm(
                "Some SKUs already exist",
                $"{clashes.Count} of the {contents.Records.Count} items in the file use SKUs that are already in the stockroom: "
                + $"{Summarize(clashes, separator: ", ")}.\n\nUpdate those items' name, category, reorder level and unit cost from the file? "
                + "Choose No to leave them as they are. Quantities on hand are never changed by an import."))
        {
            handling = ExistingSkuHandling.UpdateDetails;
        }

        ImportSummary summary;
        try
        {
            summary = await _inventory.ImportAsync(contents.Records, handling);
        }
        finally
        {
            await LoadAsync();
        }

        var report = $"Added {summary.Added}, updated {summary.Updated}, skipped {summary.Skipped}.";
        if (summary.Failed.Count > 0)
        {
            _dialogs.ShowError("Some items were not imported", report + "\n\nThese could not be saved:\n\n" + Summarize(summary.Failed));
        }
        else
        {
            _dialogs.ShowMessage("Import finished", report);
        }
    }

    private async Task ExportAsync()
    {
        if (_dialogs.ChooseFileToSave("Export items", FileFilter, "stockroom-items.csv") is not { } path)
        {
            return;
        }

        if (!ItemFile.IsSupported(path))
        {
            _dialogs.ShowError("Could not export", ItemFile.UnsupportedFormatMessage);
            return;
        }

        var items = await _inventory.GetItemsAsync();
        await ItemFile.WriteAsync(path, items);
        _dialogs.ShowMessage("Export finished", $"Wrote {items.Count} items to {path}.");
    }

    /// <summary>The first ten lines and a count of the rest, so a bad file can't produce a dialog taller than the screen.</summary>
    private static string Summarize(IReadOnlyList<string> lines, string separator = "\n")
    {
        const int Shown = 10;
        var text = string.Join(separator, lines.Take(Shown));
        return lines.Count > Shown ? $"{text}{separator}and {lines.Count - Shown} more" : text;
    }

    private Task EditSelectedAsync() =>
        SelectedItem is { } item
            ? _navigation.NavigateToAsync<ItemEditorViewModel>(item.Id)
            : Task.CompletedTask;

    private async Task DeleteSelectedAsync()
    {
        if (SelectedItem is not { } item)
        {
            return;
        }

        if (!_dialogs.Confirm("Delete item", $"Delete {item.Name} ({item.Sku}) and its stock history? Undo on the Items page brings them back until you close the app."))
        {
            return;
        }

        var result = await _inventory.RemoveItemAsync(item.Id);
        if (result.Succeeded)
        {
            _history.Record(new ItemDeleted(result.Value!));
            RefreshUndoState();
        }

        await LoadAsync();
    }

    private Task UndoAsync() => RunHistoryStepAsync(_history.UndoAsync, "Could not undo");

    private Task RedoAsync() => RunHistoryStepAsync(_history.RedoAsync, "Could not redo");

    private async Task RunHistoryStepAsync(Func<Task<string?>> step, string failureTitle)
    {
        try
        {
            var error = await step();
            if (error is not null)
            {
                _dialogs.ShowError(failureTitle, $"{error} That change has been removed from the undo history.");
            }
        }
        finally
        {
            RefreshUndoState();
        }

        await LoadAsync();
    }

    private bool IsHistoryStepRunning() => UndoCommand.IsRunning || RedoCommand.IsRunning;

    private static void RaiseWhenRunningChanges(PropertyChangedEventArgs e, AsyncRelayCommand other)
    {
        if (e.PropertyName == nameof(AsyncRelayCommand.IsRunning))
        {
            other.RaiseCanExecuteChanged();
        }
    }

    private void RefreshUndoState()
    {
        UndoCommand.RaiseCanExecuteChanged();
        RedoCommand.RaiseCanExecuteChanged();
        OnPropertyChanged(nameof(UndoToolTip));
        OnPropertyChanged(nameof(RedoToolTip));
    }
}
