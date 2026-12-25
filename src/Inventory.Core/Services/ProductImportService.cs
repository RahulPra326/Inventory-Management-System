using System.Globalization;
using ClosedXML.Excel;
using Inventory.Core.Data;
using Inventory.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Core.Services;

public enum ImportAction { New, Update, Skip }

/// <summary>One row read from an import spreadsheet, with any problems found in it.</summary>
public class ProductImportRow
{
    public int RowNumber { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Category { get; set; } = "";
    public string Unit { get; set; } = "";
    /// <summary>Blank cells are null: 0 (or the shop default) for new products, unchanged for existing ones.</summary>
    public decimal? CostPrice { get; set; }
    public decimal? SalePrice { get; set; }
    public decimal? TaxRate { get; set; }
    public decimal? ReorderLevel { get; set; }
    public decimal OpeningStock { get; set; }
    /// <summary>Making charge from the sheet; null when the cell was blank or the column is missing.</summary>
    public MakingChargeType? MakingType { get; set; }
    public decimal MakingValue { get; set; }
    /// <summary>Custom field values keyed by field definition id.</summary>
    public Dictionary<int, string> Fields { get; } = new();
    public List<string> Errors { get; } = new();
    public List<string> Notes { get; } = new();
    public int? ExistingProductId { get; set; }

    public bool IsValid => Errors.Count == 0;
    public ImportAction Action => !IsValid ? ImportAction.Skip : ExistingProductId != null ? ImportAction.Update : ImportAction.New;
    public string Status => Action switch { ImportAction.New => "New", ImportAction.Update => "Update", _ => "Problem" };
    public string Message => string.Join(" ", Errors.Concat(Notes));
}

public record ProductImportResult(int Added, int Updated, int Skipped, string? StockNumber);

/// <summary>
/// Bulk add or update products from an Excel sheet. The template has the standard columns
/// plus one column per custom field of the shop, so it works for any shop type.
/// </summary>
public class ProductImportService
{
    public const int MaxRows = 5000;
    public const string SheetName = "Products";

    private static readonly string[] StandardColumns =
        { "Code", "Name", "Category", "Unit", "Cost price", "Sale price", "Tax %", "Reorder level", "Opening stock" };

    public const string MakingColumn = "Making charge";

    private readonly Database _db;
    public ProductImportService(Database db) => _db = db;

    /// <summary>Writes an empty template for this shop. With includeProducts, existing products are filled in for bulk editing.</summary>
    public void WriteTemplate(int shopId, string path, bool includeProducts = false)
    {
        using var db = _db.Create();
        var shop = db.Shops.AsNoTracking().First(s => s.Id == shopId);
        var std = StandardColumns.ToList();
        if (shop.UseMakingCharges) std.Add(MakingColumn);
        var fields = db.CustomFieldDefs.AsNoTracking().Where(f => f.ShopId == shopId)
            .OrderBy(f => f.SortOrder).ThenBy(f => f.Name).ToList();
        var categories = db.Categories.AsNoTracking().Where(c => c.ShopId == shopId).OrderBy(c => c.Name).ToList();

        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet(SheetName);
        var lists = wb.AddWorksheet("Lists");

        var headers = std.Select(c => c == "Name" ? "Name *" : c)
            .Concat(fields.Select(f => f.IsRequired ? f.Name + " *" : f.Name)).ToList();
        for (var i = 0; i < headers.Count; i++)
        {
            var cell = ws.Cell(1, i + 1);
            cell.Value = headers[i];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#E0E7FF");
        }
        ws.SheetView.FreezeRows(1);

        const int lastRow = MaxRows + 1;
        // Choice lists live on a separate sheet so long lists still work as drop-downs.
        var listCol = 1;
        void AddDropDown(int column, IReadOnlyList<string> options, bool strict)
        {
            if (options.Count == 0) return;
            for (var r = 0; r < options.Count; r++) lists.Cell(r + 1, listCol).Value = options[r];
            var range = lists.Range(1, listCol, options.Count, listCol);
            var v = ws.Range(2, column, lastRow, column).CreateDataValidation();
            v.List(range);
            v.IgnoreBlanks = true;
            v.ErrorStyle = strict ? XLErrorStyle.Stop : XLErrorStyle.Information;
            v.ErrorMessage = strict ? "Pick a value from the list." : "This category does not exist yet. It will be created when you import.";
            listCol++;
        }
        AddDropDown(3, categories.Select(c => c.Name).ToList(), strict: false);
        for (var i = 0; i < fields.Count; i++)
            if (fields[i].Type == CustomFieldType.List) AddDropDown(std.Count + i + 1, fields[i].OptionList, strict: true);
        lists.Hide();

        for (var col = 5; col <= 9; col++) ws.Column(col).Style.NumberFormat.Format = "0.###";
        for (var i = 0; i < fields.Count; i++)
            if (fields[i].Type == CustomFieldType.Date) ws.Column(std.Count + i + 1).Style.NumberFormat.Format = "yyyy-mm-dd";

        if (includeProducts)
        {
            var products = db.Products.AsNoTracking().Include(p => p.Category).Include(p => p.FieldValues)
                .Where(p => p.ShopId == shopId && p.IsActive).OrderBy(p => p.Sku).ToList();
            var row = 2;
            foreach (var p in products)
            {
                ws.Cell(row, 1).Value = p.Sku;
                ws.Cell(row, 2).Value = p.Name;
                ws.Cell(row, 3).Value = p.Category?.Name ?? "";
                ws.Cell(row, 4).Value = p.Unit;
                ws.Cell(row, 5).Value = p.CostPrice;
                ws.Cell(row, 6).Value = p.SalePrice;
                ws.Cell(row, 7).Value = p.TaxRate;
                ws.Cell(row, 8).Value = p.ReorderLevel;
                if (shop.UseMakingCharges) ws.Cell(row, 10).Value = PricingService.FormatMaking(p.MakingType, p.MakingValue);
                for (var i = 0; i < fields.Count; i++)
                    ws.Cell(row, std.Count + i + 1).Value =
                        p.FieldValues.FirstOrDefault(v => v.FieldDefId == fields[i].Id)?.Value ?? "";
                row++;
            }
        }

        ws.Columns(1, headers.Count).AdjustToContents(1, 1);
        foreach (var col in ws.Columns(1, headers.Count)) col.Width = Math.Max(col.Width + 2, 12);
        ws.Column(2).Width = 32;

        var help = wb.AddWorksheet("How to fill");
        string[] lines =
        {
            "How to fill the Products sheet",
            "",
            "One row per product. Only Name is required; leave other cells blank if you don't need them.",
            "Code: tag number or barcode. Leave blank to get one automatically (P00001...). If the code already exists, that product is updated.",
            "Category: pick from the list or type a new name; new categories are created on import.",
            "Unit: pcs, g, kg, pair, set and so on. Blank means pcs.",
            "Prices and Tax %: numbers only, without the currency sign. Blank Tax % uses the shop's default tax.",
            "Opening stock: quantity you already have. Used for new products only; existing products keep their stock.",
            "Updating: for a code that already exists, blank cells keep the current value.",
            "Making charge (jewelry shops): 450/g for per gram, 12% for percent of metal value, or 2500 for a fixed amount per piece. Blank uses the shop's default for new products.",
            "The other columns after Opening stock are your shop's own product fields. Fields marked * are required.",
            "Dates: use YYYY-MM-DD, for example 2026-12-31.",
            "",
            "In the app: Products > Import from Excel. You will see every row and any problems before anything is saved."
        };
        for (var i = 0; i < lines.Length; i++) help.Cell(i + 1, 1).Value = lines[i];
        help.Cell(1, 1).Style.Font.Bold = true;
        help.Cell(1, 1).Style.Font.FontSize = 14;
        help.Column(1).Width = 120;

        ws.SetTabActive();
        wb.SaveAs(path);
    }

    /// <summary>Reads and checks every row. Nothing is saved.</summary>
    public List<ProductImportRow> Read(int shopId, string path)
    {
        XLWorkbook wb;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            wb = new XLWorkbook(fs);
        }
        catch (IOException ex) { throw new InvalidOperationException($"The file could not be opened. Close it in Excel and try again. ({ex.Message})"); }
        catch (Exception ex) when (ex is not InvalidOperationException)
        { throw new InvalidOperationException("This file is not an Excel workbook (.xlsx)."); }

        using (wb)
        {
            var ws = wb.Worksheets.FirstOrDefault(w => w.Name.Equals(SheetName, StringComparison.OrdinalIgnoreCase))
                     ?? wb.Worksheets.First();
            using var db = _db.Create();
            var fields = db.CustomFieldDefs.AsNoTracking().Where(f => f.ShopId == shopId).ToList();
            var categories = db.Categories.AsNoTracking().Where(c => c.ShopId == shopId).ToList();
            var existing = db.Products.AsNoTracking().Where(p => p.ShopId == shopId)
                .Select(p => new { p.Id, p.Sku }).ToList()
                .ToDictionary(p => p.Sku, p => p.Id, StringComparer.OrdinalIgnoreCase);

            // Map header names to columns.
            var headerRow = ws.Row(1);
            var lastCol = ws.LastColumnUsed()?.ColumnNumber() ?? 0;
            var columns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (var c = 1; c <= lastCol; c++)
            {
                var h = Clean(headerRow.Cell(c).GetString()).TrimEnd('*').Trim();
                if (h.Length > 0 && !columns.ContainsKey(h)) columns[h] = c;
            }
            if (!columns.ContainsKey("Name"))
                throw new InvalidOperationException("The first row must have column headings, including 'Name'. Download the template from the Products page.");

            var rows = new List<ProductImportRow>();
            var lastRow = ws.LastRowUsed()?.RowNumber() ?? 1;
            if (lastRow - 1 > MaxRows)
                throw new InvalidOperationException($"The sheet has more than {MaxRows} rows. Split it into smaller files.");
            var seenCodes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            for (var r = 2; r <= lastRow; r++)
            {
                var xr = ws.Row(r);
                if (xr.CellsUsed().All(c => string.IsNullOrWhiteSpace(c.GetString()))) continue;
                var row = new ProductImportRow { RowNumber = r };
                IXLCell? Cell(string name) => columns.TryGetValue(name, out var c) ? xr.Cell(c) : null;
                string Text(string name) => Cell(name) is { } c ? Clean(c.GetFormattedString()) : "";

                row.Code = Text("Code");
                row.Name = Text("Name");
                row.Category = Text("Category");
                row.Unit = Text("Unit");
                if (row.Name.Length == 0) row.Errors.Add("Name is missing.");
                if (row.Name.Length > 200) row.Errors.Add("Name is too long.");

                row.CostPrice = Number(Cell("Cost price"), "Cost price", row);
                row.SalePrice = Number(Cell("Sale price"), "Sale price", row);
                row.TaxRate = Number(Cell("Tax %"), "Tax %", row);
                row.ReorderLevel = Number(Cell("Reorder level"), "Reorder level", row);
                row.OpeningStock = Number(Cell("Opening stock"), "Opening stock", row) ?? 0;
                if (row.TaxRate > 100) row.Errors.Add("Tax % must be 100 or less.");
                var makingText = Text(MakingColumn);
                if (makingText.Length > 0)
                {
                    if (PricingService.TryParseMaking(makingText, out var mt, out var mv)) { row.MakingType = mt; row.MakingValue = mv; }
                    else row.Errors.Add($"Making charge '{makingText}' is not understood. Use 450/g, 12% or 2500.");
                }

                if (row.Code.Length > 0)
                {
                    if (seenCodes.TryGetValue(row.Code, out var firstRow))
                        row.Errors.Add($"Code '{row.Code}' is also used on row {firstRow}.");
                    else seenCodes[row.Code] = r;
                    if (existing.TryGetValue(row.Code, out var id)) row.ExistingProductId = id;
                }
                if (row.ExistingProductId != null && row.OpeningStock != 0)
                    row.Notes.Add("Opening stock is ignored for existing products.");

                var category = categories.FirstOrDefault(c => c.Name.Equals(row.Category, StringComparison.OrdinalIgnoreCase));
                if (row.Category.Length > 0 && category == null) row.Notes.Add($"New category '{row.Category}' will be created.");
                if (category != null) row.Category = category.Name;

                foreach (var def in fields.Where(f => f.CategoryId == null || f.CategoryId == category?.Id))
                {
                    var cell = Cell(def.Name);
                    var value = FieldText(cell, def);
                    if (def.Type == CustomFieldType.List && value.Length > 0)
                        value = def.OptionList.FirstOrDefault(o => o.Equals(value, StringComparison.OrdinalIgnoreCase)) ?? value;
                    if (def.Type == CustomFieldType.Date && value.Length > 0 &&
                        (DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ||
                         DateTime.TryParse(value, CultureInfo.CurrentCulture, DateTimeStyles.None, out d)))
                        value = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    // For an existing product a blank cell keeps the current value.
                    if (value.Length == 0 && row.ExistingProductId != null) continue;
                    try { ProductService.ValidateField(def, value); }
                    catch (ArgumentException ex) { row.Errors.Add(ex.Message); continue; }
                    if (value.Length > 0) row.Fields[def.Id] = value;
                }
                rows.Add(row);
            }
            return rows;
        }
    }

    /// <summary>Saves every valid row in one go: new products, updates, new categories and one opening stock entry.</summary>
    public ProductImportResult Import(int shopId, int userId, IReadOnlyCollection<ProductImportRow> rows)
    {
        var valid = rows.Where(r => r.IsValid).ToList();
        if (valid.Count == 0) throw new InvalidOperationException("There are no rows without problems to import.");

        using var db = _db.Create();
        using var tx = db.Database.BeginTransaction();
        var shop = db.Shops.AsNoTracking().First(s => s.Id == shopId);
        var categories = db.Categories.Where(c => c.ShopId == shopId).ToList();
        var usedSkus = new HashSet<string>(db.Products.Where(p => p.ShopId == shopId).Select(p => p.Sku), StringComparer.OrdinalIgnoreCase);
        foreach (var r in valid.Where(r => r.Code.Length > 0)) usedSkus.Add(r.Code);
        var skuCounter = usedSkus.Count;

        Category? CategoryFor(string name)
        {
            if (name.Length == 0) return null;
            var c = categories.FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (c != null) return c;
            c = new Category { ShopId = shopId, Name = name };
            db.Categories.Add(c);
            categories.Add(c);
            return c;
        }

        var added = new List<(Product product, ProductImportRow row)>();
        var updated = 0;
        foreach (var r in valid)
        {
            var category = CategoryFor(r.Category);
            Product p;
            if (r.ExistingProductId is int id)
            {
                p = db.Products.Include(x => x.FieldValues).First(x => x.Id == id);
                updated++;
            }
            else
            {
                var sku = r.Code;
                if (sku.Length == 0)
                {
                    do sku = $"P{++skuCounter:D5}";
                    while (usedSkus.Contains(sku));
                    usedSkus.Add(sku);
                }
                p = new Product { ShopId = shopId, Sku = sku, IsActive = true };
                db.Products.Add(p);
                added.Add((p, r));
            }
            p.Name = r.Name;
            p.Category = category;
            p.CategoryId = category?.Id;
            var isNew = p.Id == 0;
            if (r.Unit.Length > 0 || isNew) p.Unit = r.Unit.Length == 0 ? "pcs" : r.Unit;
            if (r.CostPrice != null || isNew) p.CostPrice = r.CostPrice ?? 0;
            if (r.SalePrice != null || isNew) p.SalePrice = r.SalePrice ?? 0;
            if (r.TaxRate != null || isNew) p.TaxRate = r.TaxRate ?? shop.DefaultTaxRate;
            if (r.ReorderLevel != null || isNew) p.ReorderLevel = r.ReorderLevel ?? 0;
            if (r.MakingType != null) { p.MakingType = r.MakingType.Value; p.MakingValue = r.MakingValue; }
            else if (isNew && shop.UseMakingCharges) { p.MakingType = shop.DefaultMakingType; p.MakingValue = shop.DefaultMakingValue; }
            p.IsActive = true;

            // Fields given in the sheet are set; blank ones are left as they are.
            foreach (var (defId, value) in r.Fields)
            {
                var current = p.FieldValues.FirstOrDefault(v => v.FieldDefId == defId);
                if (current != null) current.Value = value;
                else p.FieldValues.Add(new ProductFieldValue { FieldDefId = defId, Value = value });
            }
        }
        db.SaveChanges();

        string? stockNumber = null;
        var stockLines = added.Where(a => a.row.OpeningStock != 0).ToList();
        if (stockLines.Count > 0)
        {
            var txn = new Txn
            {
                ShopId = shopId, UserId = userId, Type = TxnType.Adjustment, Date = DateTime.Now,
                Notes = "Opening stock from Excel import",
                Number = TxnService.NextNumber(db, shopId, TxnType.Adjustment),
                Lines = stockLines.Select(a => new TxnLine
                {
                    ProductId = a.product.Id, Qty = a.row.OpeningStock, Rate = a.product.CostPrice,
                    LineTotal = Math.Round(a.row.OpeningStock * a.product.CostPrice, 2, MidpointRounding.AwayFromZero)
                }).ToList()
            };
            txn.Subtotal = txn.Total = txn.Lines.Sum(l => l.LineTotal);
            db.Txns.Add(txn);
            db.SaveChanges();
            stockNumber = txn.Number;
        }
        tx.Commit();
        return new ProductImportResult(added.Count, updated, rows.Count - valid.Count, stockNumber);
    }

    private static string Clean(string s) => s.Replace(' ', ' ').Trim();

    private static decimal? Number(IXLCell? cell, string label, ProductImportRow row)
    {
        if (cell == null || cell.IsEmpty()) return null;
        decimal value;
        if (cell.Value.IsNumber) value = (decimal)cell.Value.GetNumber();
        else
        {
            var text = Clean(cell.GetString()).Replace("₹", "").Replace("Rs.", "").Replace("Rs", "").Replace(",", "").Replace("%", "").Trim();
            if (text.Length == 0) return null;
            if (!decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out value))
            {
                row.Errors.Add($"{label} '{cell.GetString()}' is not a number.");
                return null;
            }
        }
        value = Math.Round(value, 4);
        if (value < 0) { row.Errors.Add($"{label} cannot be negative."); return null; }
        return value;
    }

    private static string FieldText(IXLCell? cell, CustomFieldDef def)
    {
        if (cell == null || cell.IsEmpty()) return "";
        if (def.Type == CustomFieldType.Date && cell.Value.IsDateTime)
            return cell.Value.GetDateTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (cell.Value.IsNumber)
        {
            var n = (decimal)cell.Value.GetNumber();
            return n.ToString("0.####", CultureInfo.CurrentCulture);
        }
        return Clean(cell.GetString());
    }
}
