using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Inventory.App.Dialogs;
using Inventory.Core.Services;

namespace Inventory.App.ViewModels;

/// <summary>The list of old items being entered, used by the exchange details window and the old item purchase page.</summary>
public partial class OldItemsViewModel : ObservableObject
{
    public ObservableCollection<OldItemInput> Items { get; } = new();
    public decimal Total => Items.Sum(i => i.Value);
    [ObservableProperty] private OldItemInput? _selected;

    public OldItemsViewModel(IEnumerable<OldItemInput>? items = null)
    {
        foreach (var i in items ?? Enumerable.Empty<OldItemInput>()) Items.Add(i.Copy());
        Items.CollectionChanged += (_, _) => OnPropertyChanged(nameof(Total));
    }

    [RelayCommand]
    private void Add()
    {
        var dlg = new OldItemEditWindow(new OldItemInput(), isNew: true);
        if (dlg.ShowDialog() == true) Items.Add(dlg.Item);
    }

    [RelayCommand]
    private void Edit(OldItemInput? item)
    {
        if (item == null) return;
        var dlg = new OldItemEditWindow(item.Copy(), isNew: false);
        if (dlg.ShowDialog() == true) Items[Items.IndexOf(item)] = dlg.Item;
    }

    [RelayCommand]
    private void Remove(OldItemInput? item)
    {
        if (item != null) Items.Remove(item);
    }
}
