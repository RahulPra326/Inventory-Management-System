using ClosedXML.Excel;
using Inventory.Core.Models;
using Inventory.Core.Services;

namespace Inventory.Core.Tests;

public class ProductImportTests
{
    private static string TempFile() => Path.Combine(Path.GetTempPath(), $"inv-import-{Guid.NewGuid():N}.xlsx");

    /// <summary>Writes the shop's template, then fills data rows by header name.</summary>
    private static string Sheet(TestDb t, params Dictionary<string, object?>[] rows)
    {
        var path = TempFile();
        new ProductImportService(t.Db).WriteTemplate(t.Shop.Id, path);
        using var wb = new XLWorkbook(path);
        var ws = wb.Worksheet(ProductImportService.SheetName);
        var headers = ws.Row(1).CellsUsed().ToDictionary(c => c.GetString().TrimEnd('*').Trim(), c => c.Address.ColumnNumber);
        for (var i = 0; i < rows.Length; i++)
            foreach (var (k, v) in rows[i])
            {
                var cell = ws.Cell(i + 2, headers[k]);
                cell.Value = v switch { null => Blank.Value, decimal d => d, int n => n, DateTime dt => dt, _ => v.ToString() };
            }
        wb.Save();
        return path;
    }

    private static Dictionary<string, object?> Ring(string code, string name, object? stock = null) => new()
    {
        ["Code"] = code, ["Name"] = name, ["Category"] = "Rings", ["Unit"] = "pcs",
        ["Cost price"] = 50000m, ["Sale price"] = 60000m, ["Opening stock"] = stock,
        ["Metal"] = "gold", ["Purity"] = "22K", ["Net weight (g)"] = 8.25m, ["HUID"] = "AB12CD"
    };

    [Fact]
    public void Template_has_standard_and_shop_field_columns()
    {
        using var t = new TestDb();
        var path = TempFile();
        new ProductImportService(t.Db).WriteTemplate(t.Shop.Id, path);
        using var wb = new XLWorkbook(path);
        var headers = wb.Worksheet("Products").Row(1).CellsUsed().Select(c => c.GetString()).ToList();
        Assert.Equal("Code", headers[0]);
        Assert.Contains("Name *", headers);
        Assert.Contains("Opening stock", headers);
        Assert.Contains("Metal *", headers);
        Assert.Contains("HUID", headers);
    }

    [Fact]
    public void Making_charge_column_is_read_for_jewelry_shops()
    {
        using var t = new TestDb();
        var svc = new ProductImportService(t.Db);
        var a = Ring("R-1", "Per gram ring"); a["Making charge"] = "450/g";
        var b = Ring("R-2", "Percent ring"); b["Making charge"] = "12%";
        var c = Ring("R-3", "Fixed ring"); c["Making charge"] = 2500m;
        var d = Ring("R-4", "Default ring");
        var e = Ring("R-5", "Bad ring"); e["Making charge"] = "lots";
        var rows = svc.Read(t.Shop.Id, Sheet(t, a, b, c, d, e));
        Assert.False(rows[4].IsValid);
        svc.Import(t.Shop.Id, t.Owner.Id, rows);
        var ps = new ProductService(t.Db);
        Product P(string sku) => ps.FindBySku(t.Shop.Id, sku)!;
        Assert.Equal((MakingChargeType.PerGram, 450m), (P("R-1").MakingType, P("R-1").MakingValue));
        Assert.Equal((MakingChargeType.Percent, 12m), (P("R-2").MakingType, P("R-2").MakingValue));
        Assert.Equal((MakingChargeType.Fixed, 2500m), (P("R-3").MakingType, P("R-3").MakingValue));
        Assert.Equal(MakingChargeType.PerGram, P("R-4").MakingType); // shop default

        var path = TempFile();
        svc.WriteTemplate(t.Shop.Id, path, includeProducts: true);
        using var wb = new XLWorkbook(path);
        var ws = wb.Worksheet("Products");
        var col = ws.Row(1).CellsUsed().Single(x => x.GetString() == "Making charge").Address.ColumnNumber;
        Assert.Contains(ws.Column(col).CellsUsed(), x => x.GetString() == "450/g");
    }

    [Fact]
    public void Kirana_template_has_no_making_charge_column()
    {
        using var t = new TestDb(ShopTemplates.Grocery);
        var path = TempFile();
        new ProductImportService(t.Db).WriteTemplate(t.Shop.Id, path);
        using var wb = new XLWorkbook(path);
        var headers = wb.Worksheet("Products").Row(1).CellsUsed().Select(x => x.GetString()).ToList();
        Assert.DoesNotContain("Making charge", headers);
        Assert.Contains("Expiry date", headers);
    }

    [Fact]
    public void Imports_new_products_with_fields_and_opening_stock()
    {
        using var t = new TestDb();
        var svc = new ProductImportService(t.Db);
        var path = Sheet(t, Ring("R-100", "Gold ring", 2m), Ring("", "Plain band", 1m));

        var rows = svc.Read(t.Shop.Id, path);
        Assert.All(rows, r => Assert.True(r.IsValid, r.Message));
        var result = svc.Import(t.Shop.Id, t.Owner.Id, rows);

        Assert.Equal(2, result.Added);
        Assert.NotNull(result.StockNumber);
        var products = new ProductService(t.Db).Search(t.Shop.Id);
        var ring = products.Single(p => p.Product.Sku == "R-100");
        Assert.Equal(2m, ring.Stock);
        Assert.Equal(60000m, ring.Product.SalePrice);
        Assert.Equal("Rings", ring.Product.Category!.Name);
        Assert.Equal("Gold", ring.Product.FieldValues.Single(v => v.FieldDef!.Name == "Metal").Value); // case fixed to the list
        Assert.Equal("8.25", ring.Product.FieldValues.Single(v => v.FieldDef!.Name == "Net weight (g)").Value);
        Assert.StartsWith("P", products.Single(p => p.Product.Name == "Plain band").Product.Sku); // code generated
        Assert.Equal(3m, products.Single(p => p.Product.Name == "Plain band").Product.TaxRate); // shop default tax
    }

    [Fact]
    public void Reports_row_problems_and_imports_only_good_rows()
    {
        using var t = new TestDb();
        var svc = new ProductImportService(t.Db);
        var noName = Ring("R-2", "");
        var badPurity = Ring("R-3", "Odd ring"); badPurity["Purity"] = "21K";
        var badPrice = Ring("R-4", "Price ring"); badPrice["Sale price"] = "abc";
        var negative = Ring("R-5", "Neg ring"); negative["Cost price"] = -5m;
        var missingWeight = Ring("R-6", "No weight"); missingWeight["Net weight (g)"] = null;
        var path = Sheet(t, Ring("R-1", "Good ring"), noName, badPurity, badPrice, negative, missingWeight, Ring("R-1", "Same code"));

        var rows = svc.Read(t.Shop.Id, path);
        Assert.Equal(7, rows.Count);
        Assert.True(rows[0].IsValid);
        Assert.Contains(rows[1].Errors, e => e.Contains("Name"));
        Assert.Contains(rows[2].Errors, e => e.Contains("21K"));
        Assert.Contains(rows[3].Errors, e => e.Contains("not a number"));
        Assert.Contains(rows[4].Errors, e => e.Contains("negative"));
        Assert.Contains(rows[5].Errors, e => e.Contains("required"));
        Assert.Contains(rows[6].Errors, e => e.Contains("row 2"));

        var result = svc.Import(t.Shop.Id, t.Owner.Id, rows);
        Assert.Equal(1, result.Added);
        Assert.Equal(6, result.Skipped);
    }

    [Fact]
    public void Existing_code_updates_product_and_blank_cells_keep_values()
    {
        using var t = new TestDb();
        var svc = new ProductImportService(t.Db);
        svc.Import(t.Shop.Id, t.Owner.Id, svc.Read(t.Shop.Id, Sheet(t, Ring("R-1", "Gold ring", 1m))));

        var update = new Dictionary<string, object?> { ["Code"] = "r-1", ["Name"] = "Gold ring (new design)", ["Sale price"] = 65000m, ["Opening stock"] = 5m };
        var rows = svc.Read(t.Shop.Id, Sheet(t, update));
        Assert.Equal(ImportAction.Update, rows[0].Action);
        Assert.Contains("ignored", rows[0].Message);
        var result = svc.Import(t.Shop.Id, t.Owner.Id, rows);

        Assert.Equal(1, result.Updated);
        Assert.Null(result.StockNumber);
        var p = new ProductService(t.Db).Search(t.Shop.Id).Single();
        Assert.Equal("Gold ring (new design)", p.Product.Name);
        Assert.Equal(65000m, p.Product.SalePrice);
        Assert.Equal(50000m, p.Product.CostPrice);      // blank cell kept the old value
        Assert.Equal(1m, p.Stock);                       // stock unchanged
        Assert.Equal("22K", p.Product.FieldValues.Single(v => v.FieldDef!.Name == "Purity").Value);
    }

    [Fact]
    public void Unknown_category_is_created_and_exported_sheet_round_trips()
    {
        using var t = new TestDb();
        var svc = new ProductImportService(t.Db);
        var row = Ring("N-1", "Nose pin"); row["Category"] = "Nose pins";
        var rows = svc.Read(t.Shop.Id, Sheet(t, row));
        Assert.Contains("New category", rows[0].Message);
        svc.Import(t.Shop.Id, t.Owner.Id, rows);
        Assert.Contains(new ShopService(t.Db).GetCategories(t.Shop.Id), c => c.Name == "Nose pins");

        var export = TempFile();
        svc.WriteTemplate(t.Shop.Id, export, includeProducts: true);
        var again = svc.Read(t.Shop.Id, export);
        Assert.Single(again);
        Assert.Equal(ImportAction.Update, again[0].Action);
        Assert.True(again[0].IsValid, again[0].Message);
    }

    [Fact]
    public void Rejects_a_sheet_without_headings()
    {
        using var t = new TestDb();
        var path = TempFile();
        using (var wb = new XLWorkbook())
        {
            wb.AddWorksheet("Sheet1").Cell(1, 1).Value = "hello";
            wb.SaveAs(path);
        }
        var ex = Assert.Throws<InvalidOperationException>(() => new ProductImportService(t.Db).Read(t.Shop.Id, path));
        Assert.Contains("Name", ex.Message);
    }
}
