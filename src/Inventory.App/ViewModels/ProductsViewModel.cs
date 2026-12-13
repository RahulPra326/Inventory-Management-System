using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Inventory.App.Dialogs;
using Inventory.Core.Models;
using Inventory.Core.Services;

namespace Inventory.App.ViewModels;

public partial class ProductsViewModel : ObservableObject
{
    private readonly AppSession _s = AppServices.Session;
    private static readonly Category AllCategories = new() { Id = 0, Name = "All categories" };

    public bool LowStockOnly { get; }
    public string Title => LowStockOnly ? "Low stock" : "Products";
    public bool IsOwner => _s.IsOwner;
    public ObservableCollection<ProductStock> Items { get; } = new();
    public List<Category> Categories { get; }

    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private Category _selectedCategory = AllCategories;
    [ObservableProperty] private bool _showInactive;
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(EditCommand), nameof(ToggleActiveCommand))]
    private ProductStock? _selected;
    [ObservableProperty] private string _summary = "";

    public ProductsViewModel(bool lowStockOnly)
    {
        LowStockOnly = lowStockOnly;
        Categories = new List<Category> { AllCategories };
        Categories.AddRange(AppServices.Shops.GetCategories(_s.ShopId));
        Refresh();
    }

    partial void OnSearchTextChanged(string value) => Refresh();
    partial void OnSelectedCategoryChanged(Category value) => Refresh();
    partial void OnShowInactiveChanged(bool value) => Refresh();

    [RelayCommand]
    private void Refresh()
    {
        var rows = AppServices.Products.Search(_s.ShopId, SearchText,
            SelectedCategory?.Id is > 0 ? SelectedCategory.Id : null, ShowInactive, LowStockOnly);
        Items.Clear();
        foreach (var r in rows) Items.Add(r);
        Summary = IsOwner
            ? $"{rows.Count} items · stock value at cost {Helpers.Format.Money(rows.Sum(r => Math.Max(0, r.Stock) * r.Product.CostPrice))}"
            : $"{rows.Count} items";
    }

    [RelayCommand]
    private void Add()
    {
        var p = new Product
        {
            ShopId = _s.ShopId, TaxRate = _s.Shop!.DefaultTaxRate,
            CategoryId = SelectedCategory?.Id is > 0 ? SelectedCategory.Id : null
        };
        if (new ProductEditWindow(p).ShowDialog() == true) Refresh();
    }

    private bool HasSelection => Selected != null;

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Edit()
    {
        var p = AppServices.Products.Get(Selected!.Product.Id);
        if (p != null && new ProductEditWindow(p).ShowDialog() == true) Refresh();
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void ToggleActive()
    {
        var p = Selected!.Product;
        if (!IsOwner) { Ui.Error("Only the owner can hide or restore products."); return; }
        if (p.IsActive && !Ui.Confirm($"Hide '{p.Name}'? It stays in old bills but won't appear in searches.")) return;
        AppServices.Products.SetActive(p.Id, !p.IsActive);
        Refresh();
    }
}
