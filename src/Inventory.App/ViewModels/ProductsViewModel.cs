using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Inventory.App.Dialogs;
using Inventory.Core.Models;
using Inventory.Core.Services;
using Microsoft.Win32;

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
    /// <summary>Sold items with no stock left. The Low stock page always lists them.</summary>
    [ObservableProperty] private bool _showSoldOut;
    public bool CanFilterSoldOut => !LowStockOnly;
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(EditCommand), nameof(ToggleActiveCommand))]
    private ProductStock? _selected;
    [ObservableProperty] private string _summary = "";

    public ProductsViewModel(bool lowStockOnly)
    {
        LowStockOnly = lowStockOnly;
        _showSoldOut = lowStockOnly || ProductService.ShowSoldOutByDefault(_s.Shop!);
        Categories = new List<Category> { AllCategories };
        Categories.AddRange(AppServices.Shops.GetCategories(_s.ShopId));
        Refresh();
    }

    partial void OnSearchTextChanged(string value) => Refresh();
    partial void OnSelectedCategoryChanged(Category value) => Refresh();
    partial void OnShowInactiveChanged(bool value) => Refresh();
    partial void OnShowSoldOutChanged(bool value) => Refresh();

    [RelayCommand]
    private void Refresh()
    {
        var rows = AppServices.Products.Search(_s.ShopId, SearchText,
            SelectedCategory?.Id is > 0 ? SelectedCategory.Id : null, ShowInactive, LowStockOnly);
        var notShown = ShowSoldOut ? 0 : rows.RemoveAll(r => r.IsSoldOut);
        Items.Clear();
        foreach (var r in rows) Items.Add(r);
        Summary = IsOwner
            ? $"{rows.Count} items · stock value at cost {Helpers.Format.Money(rows.Sum(r => Math.Max(0, r.Stock) * r.Product.CostPrice))}"
            : $"{rows.Count} items";
        if (notShown > 0) Summary += $" · {notShown} sold-out not shown";
    }

    [RelayCommand]
    private void Add()
    {
        var p = new Product
        {
            ShopId = _s.ShopId, TaxRate = _s.Shop!.DefaultTaxRate,
            MakingType = _s.Shop.UseMakingCharges ? _s.Shop.DefaultMakingType : MakingChargeType.None,
            MakingValue = _s.Shop.UseMakingCharges ? _s.Shop.DefaultMakingValue : 0,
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

    [RelayCommand]
    private void DownloadTemplate()
    {
        var hasProducts = Items.Count > 0 || AppServices.Products.Search(_s.ShopId, includeInactive: true).Count > 0;
        var includeProducts = hasProducts && Ui.Confirm(
            "Fill the sheet with your current products?\n\nYes: download all products, so you can change prices or details in Excel and import them back.\nNo: download an empty sheet for adding new products.");
        var dlg = new SaveFileDialog
        {
            Title = "Save the Excel sheet",
            FileName = includeProducts ? $"products-{DateTime.Now:yyyy-MM-dd}.xlsx" : "products-template.xlsx",
            Filter = "Excel workbook (*.xlsx)|*.xlsx"
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            AppServices.ProductImport.WriteTemplate(_s.ShopId, dlg.FileName, includeProducts);
        }
        catch (System.IO.IOException)
        {
            Ui.Error("The file could not be saved. If it is open in Excel, close it and try again.");
            return;
        }
        if (Ui.Confirm($"Saved to {dlg.FileName}.\n\nOpen it in Excel now?"))
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dlg.FileName) { UseShellExecute = true });
    }

    [RelayCommand]
    private void ImportExcel()
    {
        if (!IsOwner) { Ui.Error("Only the owner can import products."); return; }
        var dlg = new OpenFileDialog { Title = "Choose the Excel sheet to import", Filter = "Excel workbook (*.xlsx)|*.xlsx" };
        if (dlg.ShowDialog() != true) return;
        List<ProductImportRow>? rows = null;
        if (!Ui.Try(() => rows = AppServices.ProductImport.Read(_s.ShopId, dlg.FileName))) return;
        if (rows!.Count == 0) { Ui.Error("The sheet has no product rows. Fill rows below the headings and try again."); return; }
        if (new ImportPreviewWindow(rows, System.IO.Path.GetFileName(dlg.FileName)).ShowDialog() == true) Refresh();
    }
}
