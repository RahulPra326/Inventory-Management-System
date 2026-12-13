using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Inventory.App.Dialogs;
using Inventory.Core.Models;

namespace Inventory.App.ViewModels;

public record PartyFilter(PartyType? Type, string Label);

public partial class PartiesViewModel : ObservableObject
{
    public List<PartyFilter> Filters { get; } = new()
    {
        new(null, "Everyone"), new(PartyType.Customer, "Customers"), new(PartyType.Supplier, "Suppliers")
    };
    public bool IsOwner => AppServices.Session.IsOwner;

    [ObservableProperty] private List<Party> _items = new();
    [ObservableProperty] private PartyFilter _filter;
    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(EditCommand), nameof(DeleteCommand))]
    private Party? _selected;

    public PartiesViewModel()
    {
        _filter = Filters[0];
        Refresh();
    }

    partial void OnFilterChanged(PartyFilter value) => Refresh();
    partial void OnSearchTextChanged(string value) => Refresh();

    private void Refresh() =>
        Items = AppServices.Parties.List(AppServices.Session.ShopId, Filter.Type, SearchText);

    [RelayCommand]
    private void Add()
    {
        var party = new Party { ShopId = AppServices.Session.ShopId, Type = Filter.Type ?? PartyType.Customer };
        if (new PartyEditWindow(party).ShowDialog() == true) Refresh();
    }

    private bool HasSelection => Selected != null;

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Edit()
    {
        var copy = new Party
        {
            Id = Selected!.Id, ShopId = Selected.ShopId, Type = Selected.Type, Name = Selected.Name,
            Phone = Selected.Phone, Address = Selected.Address, TaxNumber = Selected.TaxNumber
        };
        if (new PartyEditWindow(copy).ShowDialog() == true) Refresh();
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Delete()
    {
        if (!IsOwner) { Ui.Error("Only the owner can delete contacts."); return; }
        if (!Ui.Confirm($"Delete {Selected!.Name}?")) return;
        if (Ui.Try(() => AppServices.Parties.Delete(Selected.Id))) Refresh();
    }
}
