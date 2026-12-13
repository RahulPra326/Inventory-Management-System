using System.Globalization;
using Inventory.Core.Data;
using Inventory.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Core.Services;

/// <summary>A product row with its current stock, for lists and pickers.</summary>
public record ProductStock(Product Product, decimal Stock)
{
    public bool IsLow => Product.ReorderLevel > 0 && Stock <= Product.ReorderLevel;
    public decimal StockValue => Stock * Product.CostPrice;
}

public class ProductService
{
    private readonly Database _db;
    public ProductService(Database db) => _db = db;

    public List<ProductStock> Search(int shopId, string? text = null, int? categoryId = null,
        bool includeInactive = false, bool lowStockOnly = false)
    {
        using var db = _db.Create();
        var q = db.Products.AsNoTracking().Include(p => p.Category)
            .Include(p => p.FieldValues).ThenInclude(v => v.FieldDef)
            .Where(p => p.ShopId == shopId);
        if (!includeInactive) q = q.Where(p => p.IsActive);
        if (categoryId != null) q = q.Where(p => p.CategoryId == categoryId);
        if (!string.IsNullOrWhiteSpace(text))
        {
            var t = text.Trim().ToLower();
            q = q.Where(p => p.Name.ToLower().Contains(t) || p.Sku.ToLower().Contains(t)
                             || p.FieldValues.Any(v => v.Value.ToLower().Contains(t)));
        }
        var products = q.OrderBy(p => p.Name).ToList();
        var stock = GetStockLevels(db, shopId);
        var rows = products.Select(p => new ProductStock(p, stock.GetValueOrDefault(p.Id))).ToList();
        return lowStockOnly ? rows.Where(r => r.IsLow).ToList() : rows;
    }

    public Product? FindBySku(int shopId, string sku)
    {
        using var db = _db.Create();
        return db.Products.AsNoTracking().Include(p => p.FieldValues).ThenInclude(v => v.FieldDef)
            .FirstOrDefault(p => p.ShopId == shopId && p.Sku == sku.Trim() && p.IsActive);
    }

    public Product? Get(int productId)
    {
        using var db = _db.Create();
        return db.Products.AsNoTracking().Include(p => p.FieldValues).ThenInclude(v => v.FieldDef)
            .FirstOrDefault(p => p.Id == productId);
    }

    public decimal GetStock(int productId)
    {
        using var db = _db.Create();
        return db.TxnLines.Where(l => l.ProductId == productId).Select(l => l.Qty).AsEnumerable().Sum();
    }

    internal static Dictionary<int, decimal> GetStockLevels(AppDbContext db, int shopId) =>
        // Decimals are stored as TEXT in SQLite, so sum on the client to stay exact.
        db.TxnLines.Join(db.Txns.Where(t => t.ShopId == shopId), l => l.TxnId, t => t.Id, (l, t) => new { l.ProductId, l.Qty })
            .AsEnumerable()
            .GroupBy(x => x.ProductId)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Qty));

    /// <summary>Saves a product and its custom field values. Values are keyed by field definition id.</summary>
    public Product Save(Product product, IDictionary<int, string> fieldValues)
    {
        product.Name = product.Name.Trim();
        product.Sku = product.Sku.Trim();
        if (product.Name.Length == 0) throw new ArgumentException("Product name is required.");
        if (product.SalePrice < 0 || product.CostPrice < 0) throw new ArgumentException("Prices cannot be negative.");

        using var db = _db.Create();
        var defs = db.CustomFieldDefs.AsNoTracking()
            .Where(f => f.ShopId == product.ShopId && (f.CategoryId == null || f.CategoryId == product.CategoryId))
            .ToList();
        foreach (var def in defs)
        {
            fieldValues.TryGetValue(def.Id, out var value);
            ValidateField(def, value?.Trim() ?? "");
        }

        if (product.Sku.Length == 0) product.Sku = NextSku(db, product.ShopId);
        if (db.Products.Any(p => p.ShopId == product.ShopId && p.Sku == product.Sku && p.Id != product.Id))
            throw new InvalidOperationException($"Another product already uses the code '{product.Sku}'.");

        using var tx = db.Database.BeginTransaction();
        var entity = product.Id == 0 ? new Product() : db.Products.Include(p => p.FieldValues).First(p => p.Id == product.Id);
        entity.ShopId = product.ShopId;
        entity.CategoryId = product.CategoryId;
        entity.Sku = product.Sku;
        entity.Name = product.Name;
        entity.Unit = string.IsNullOrWhiteSpace(product.Unit) ? "pcs" : product.Unit.Trim();
        entity.CostPrice = product.CostPrice;
        entity.SalePrice = product.SalePrice;
        entity.TaxRate = product.TaxRate;
        entity.ReorderLevel = product.ReorderLevel;
        entity.IsActive = product.IsActive;
        if (product.Id == 0) db.Products.Add(entity);

        entity.FieldValues.RemoveAll(v => defs.All(d => d.Id != v.FieldDefId));
        foreach (var def in defs)
        {
            fieldValues.TryGetValue(def.Id, out var raw);
            var value = raw?.Trim() ?? "";
            var existing = entity.FieldValues.FirstOrDefault(v => v.FieldDefId == def.Id);
            if (value.Length == 0) { if (existing != null) entity.FieldValues.Remove(existing); }
            else if (existing != null) existing.Value = value;
            else entity.FieldValues.Add(new ProductFieldValue { FieldDefId = def.Id, Value = value });
        }
        db.SaveChanges();
        tx.Commit();
        product.Id = entity.Id;
        return entity;
    }

    public void SetActive(int productId, bool active)
    {
        using var db = _db.Create();
        db.Products.Where(p => p.Id == productId).ExecuteUpdate(s => s.SetProperty(p => p.IsActive, active));
    }

    private static string NextSku(AppDbContext db, int shopId)
    {
        var count = db.Products.Count(p => p.ShopId == shopId);
        string sku;
        do sku = $"P{++count:D5}";
        while (db.Products.Any(p => p.ShopId == shopId && p.Sku == sku));
        return sku;
    }

    private static void ValidateField(CustomFieldDef def, string value)
    {
        if (value.Length == 0)
        {
            if (def.IsRequired) throw new ArgumentException($"'{def.Name}' is required.");
            return;
        }
        var ok = def.Type switch
        {
            CustomFieldType.Number => long.TryParse(value, NumberStyles.Integer, CultureInfo.CurrentCulture, out _),
            CustomFieldType.Decimal => decimal.TryParse(value, NumberStyles.Number, CultureInfo.CurrentCulture, out _),
            CustomFieldType.Date => DateTime.TryParse(value, CultureInfo.CurrentCulture, DateTimeStyles.None, out _),
            CustomFieldType.List => def.OptionList.Contains(value, StringComparer.OrdinalIgnoreCase),
            _ => true
        };
        if (!ok) throw new ArgumentException($"'{value}' is not a valid value for '{def.Name}'.");
    }
}
