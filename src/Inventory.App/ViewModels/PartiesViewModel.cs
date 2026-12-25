using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Inventory.App.Dialogs;
using Inventory.Core.Models;
using Inventory.Core.Services;

namespace Inventory.App.ViewModels;

public record PartyFilter(PartyType? Type, string Label);

/// <summary>A customer or supplier with what is unpaid in each direction.</summary>
public record PartyRow(Party Party, PartyDues Dues)
{
    public string OwesText => Dues.OwesShop > 0 ? Helpers.Format.Money(Dues.OwesShop) : "";
    public string OwedText => Dues.OwedByShop > 0 ? Helpers.Format.Money(Dues.OwedByShop) : "";
}

public partial class PartiesViewModel : ObservableObject
{
    public List<PartyFilter> Filters { get; } = new()
    {
        new(null, "Everyone"), new(PartyType.Customer, "Customers"), new(PartyType.Supplier, "Suppliers")
    };
    public bool IsOwner => AppServices.Session.IsOwner;

    [ObservableProperty] private List<PartyRow> _items = new();
    /// <summary>Only those with something unpaid.</summary>
    [ObservableProperty] private bool _withDuesOnly;
    [ObservableProperty] private PartyFilter _filter;
    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(EditCommand), nameof(DeleteCommand), nameof(LedgerCommand))]
    private PartyRow? _selectedRow;
    private Party? Selected => SelectedRow?.Party;

    public PartiesViewModel()
    {
        _filter = Filters[0];
        Refresh();
    }

    partial void OnFilterChanged(PartyFilter value) => Refresh();
    partial void OnSearchTextChanged(string value) => Refresh();

    partial void OnWithDuesOnlyChanged(bool value) => Refresh();

    private void Refresh()
    {
        var dues = AppServices.Payments.Dues(AppServices.Session.ShopId);
        var none = new PartyDues(0, 0);
        Items = AppServices.Parties.List(AppServices.Session.ShopId, Filter.Type, SearchText)
            .Select(p => new PartyRow(p, dues.GetValueOrDefault(p.Id, none))).Where(r => !WithDuesOnly || r.Dues != none).ToList();
    }

    /// <summary>The account of one customer or supplier, where payments are made and cancelled.</summary>
    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Ledger()
    {
        new LedgerWindow(Selected!).ShowDialog();
        Refresh();
    }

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
        var party = Selected!;
        if (!Ui.Confirm($"Delete {party.Name}?")) return;
        if (Ui.Try(() => AppServices.Parties.Delete(party.Id))) Refresh();
    }
}
