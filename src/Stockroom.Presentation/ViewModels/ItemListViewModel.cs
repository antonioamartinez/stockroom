using System.Collections.ObjectModel;
using System.ComponentModel;
using Stockroom.Core.Models;
using Stockroom.Core.Services;
using Stockroom.Presentation.Mvvm;
using Stockroom.Presentation.Navigation;
using Stockroom.Presentation.Services;
using Stockroom.Presentation.Undo;

namespace Stockroom.Presentation.ViewModels;

/// <summary>
/// Searchable list of items. Filtering happens here rather than in a WPF CollectionView, so it is
/// plain code with tests and no dependency on WPF. Undo and Redo live on this page because it is
/// where adds, edits and deletes land, and the list reloads after each one.
/// </summary>
public sealed class ItemListViewModel : ObservableObject, INavigationAware
{
    private readonly InventoryService _inventory;
    private readonly INavigationService _navigation;
    private readonly IDialogService _dialogs;
    private readonly UndoHistory _history;
    private IReadOnlyList<InventoryItem> _allItems = [];
    private string _searchText = "";
    private bool _lowStockOnly;
    private InventoryItem? _selectedItem;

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
    }

    public ObservableCollection<InventoryItem> Items { get; } = [];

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

    private async Task LoadAsync()
    {
        _allItems = await _inventory.GetItemsAsync();
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        var selectedId = SelectedItem?.Id;
        var search = SearchText.Trim();

        Items.Clear();
        foreach (var item in _allItems.Where(i => Matches(i, search) && (!LowStockOnly || i.IsLowStock)))
        {
            Items.Add(item);
        }

        SelectedItem = Items.FirstOrDefault(i => i.Id == selectedId);
        OnPropertyChanged(nameof(Summary));
    }

    private static bool Matches(InventoryItem item, string search) =>
        search.Length == 0
        || item.Sku.Contains(search, StringComparison.OrdinalIgnoreCase)
        || item.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
        || item.Category.Contains(search, StringComparison.OrdinalIgnoreCase);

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
