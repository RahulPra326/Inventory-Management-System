using Inventory.Core.Data;
using Inventory.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Core.Services;

/// <summary>
/// Fills a shop with demo products, contacts, an opening purchase and a few sales so every screen can be tried.
/// Fields are matched by name, so it works with any template; codes start with DEMO- and are skipped if present.
/// </summary>
public class SampleDataService
{
    private readonly Database _db;
    private readonly ProductService _products;
    private readonly TxnService _txns;
    private readonly PartyService _parties;

    public SampleDataService(Database db)
    {
        _db = db;
        _products = new ProductService(db);
        _txns = new TxnService(db);
        _parties = new PartyService(db);
    }

    private record Item(string Sku, string Name, string Category, string Unit, decimal Cost, decimal Sale, decimal Stock,
        decimal Reorder, Dictionary<string, string> Fields);

    public bool HasSampleData(int shopId)
    {
        using var db = _db.Create();
        return db.Products.Any(p => p.ShopId == shopId && p.Sku.StartsWith("DEMO-"));
    }

    /// <summary>Adds the sample data and returns how many products were created.</summary>
    public int Load(int shopId, int userId)
    {
        using var db = _db.Create();
        var shop = db.Shops.AsNoTracking().First(s => s.Id == shopId);
        var fieldDefs = db.CustomFieldDefs.AsNoTracking().Where(f => f.ShopId == shopId).ToList();
        var categories = db.Categories.Where(c => c.ShopId == shopId).ToList();
        var existingSkus = db.Products.Where(p => p.ShopId == shopId && p.Sku.StartsWith("DEMO-")).Select(p => p.Sku).ToHashSet();

        var items = ItemsFor(fieldDefs).Where(i => !existingSkus.Contains(i.Sku)).ToList();
        if (items.Count == 0) return 0;

        // Contacts
        var supplier = _parties.Save(new Party { ShopId = shopId, Type = PartyType.Supplier, Name = "Demo Wholesale Supplier", Phone = "9800000001", Address = "Main Market" });
        var c1 = _parties.Save(new Party { ShopId = shopId, Type = PartyType.Customer, Name = "Anita Sharma", Phone = "9800000002" });
        var c2 = _parties.Save(new Party { ShopId = shopId, Type = PartyType.Customer, Name = "Rohit Verma", Phone = "9800000003" });

        // Products
        var created = new List<(Product product, Item item)>();
        foreach (var item in items)
        {
            var category = categories.FirstOrDefault(c => c.Name.Equals(item.Category, StringComparison.OrdinalIgnoreCase));
            if (category == null)
            {
                category = new Category { ShopId = shopId, Name = item.Category };
                db.Categories.Add(category);
                db.SaveChanges();
                categories.Add(category);
            }
            var values = new Dictionary<int, string>();
            foreach (var def in fieldDefs.Where(f => f.CategoryId == null || f.CategoryId == category.Id))
            {
                if (item.Fields.TryGetValue(def.Name, out var v)) values[def.Id] = v;
                else if (def.IsRequired) values[def.Id] = def.Type switch
                {
                    CustomFieldType.List => def.OptionList.FirstOrDefault() ?? "",
                    CustomFieldType.Number or CustomFieldType.Decimal => "1",
                    CustomFieldType.Date => DateTime.Today.ToString("yyyy-MM-dd"),
                    _ => "Sample"
                };
            }
            var makingType = MakingChargeType.None;
            var makingValue = 0m;
            if (shop.UseMakingCharges && item.Fields.TryGetValue("Making charge", out var making))
                PricingService.TryParseMaking(making, out makingType, out makingValue);
            var product = _products.Save(new Product
            {
                ShopId = shopId, Sku = item.Sku, Name = item.Name, CategoryId = category.Id, Unit = item.Unit,
                CostPrice = item.Cost, SalePrice = item.Sale, TaxRate = shop.DefaultTaxRate, ReorderLevel = item.Reorder,
                MakingType = makingType, MakingValue = makingValue
            }, values);
            created.Add((product, item));
        }

        // Opening stock: one purchase from the supplier, a week ago
        _txns.Save(shopId, userId, new TxnInput
        {
            Type = TxnType.Purchase, Date = DateTime.Now.AddDays(-7), PartyId = supplier.Id, PaymentMode = PaymentMode.BankTransfer,
            PaidAmount = created.Sum(c => c.item.Stock * c.item.Cost), Notes = "Sample opening stock",
            Lines = created.Select(c => new TxnLineInput { ProductId = c.product.Id, Qty = c.item.Stock, Rate = c.item.Cost }).ToList()
        });

        // A few sales: today, yesterday, and one with a balance due
        var forSale = created.Take(3).ToList();
        if (forSale.Count > 0)
        {
            Sale(shopId, userId, shop, c1.Id, DateTime.Now.AddDays(-1), forSale.Take(1), fullyPaid: true);
            Sale(shopId, userId, shop, null, DateTime.Now.AddHours(-2), forSale.Skip(1).Take(1), fullyPaid: true);
            Sale(shopId, userId, shop, c2.Id, DateTime.Now.AddMinutes(-20), forSale.Skip(2).Take(1), fullyPaid: false);
        }
        return created.Count;
    }

    private void Sale(int shopId, int userId, Shop shop, int? partyId, DateTime date,
        IEnumerable<(Product product, Item item)> lines, bool fullyPaid)
    {
        var inputs = lines.Select(l => new TxnLineInput
        {
            ProductId = l.product.Id, Qty = 1, Rate = l.item.Sale, TaxRate = shop.DefaultTaxRate
        }).ToList();
        if (inputs.Count == 0) return;
        var total = TxnService.CalculateTotals(inputs, 0, chargeTax: shop.ChargesGst).Total;
        _txns.Save(shopId, userId, new TxnInput
        {
            Type = TxnType.Sale, Date = date, PartyId = partyId, PaymentMode = PaymentMode.Upi,
            PaidAmount = fullyPaid ? total : Math.Round(total / 2, 0), Lines = inputs
        });
    }

    private static IEnumerable<Item> ItemsFor(List<CustomFieldDef> defs)
    {
        bool Has(string name) => defs.Any(d => d.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        static Dictionary<string, string> F(params (string k, string v)[] kv) => kv.ToDictionary(x => x.k, x => x.v);

        if (Has("Metal") && Has("Purity"))
        {
            static Dictionary<string, string> J(string metal, string purity, string gross, string net, string making, string huid) => new()
            {
                ["Metal"] = metal, ["Purity"] = purity, ["Gross weight (g)"] = gross, ["Net weight (g)"] = net,
                ["Making charge"] = making, ["HUID"] = huid
            };
            return new[]
            {
                new Item("DEMO-001", "Gold ring, plain band", "Rings", "pcs", 52000, 58500, 3, 1, J("Gold", "22K", "8.2", "8.0", "450/g", "AB12C3")),
                new Item("DEMO-002", "Gold ring with stone", "Rings", "pcs", 41000, 47000, 2, 1, J("Gold", "18K", "6.5", "5.9", "12%", "AB12C4")),
                new Item("DEMO-003", "Gold chain, 20 inch", "Chains", "pcs", 98000, 109000, 2, 1, J("Gold", "22K", "15.4", "15.2", "350/g", "AB12C5")),
                new Item("DEMO-004", "Gold earrings, jhumka", "Earrings", "pair", 61000, 69000, 4, 2, J("Gold", "22K", "9.8", "9.3", "14%", "AB12C6")),
                new Item("DEMO-005", "Gold bangle, set of 2", "Bangles", "set", 160000, 176000, 1, 1, J("Gold", "22K", "24.6", "24.0", "400/g", "AB12C7")),
                new Item("DEMO-006", "Diamond pendant", "Pendants", "pcs", 72000, 85000, 2, 1, J("Gold", "18K", "4.2", "3.8", "6000", "AB12C8")),
                new Item("DEMO-007", "Gold necklace, temple design", "Necklaces", "pcs", 245000, 268000, 1, 1, J("Gold", "22K", "36.5", "35.8", "15%", "AB12C9")),
                new Item("DEMO-008", "Silver anklets (payal)", "Silver items", "pair", 4200, 5200, 10, 4, J("Silver", "925 Silver", "45.0", "44.0", "15/g", "")),
                new Item("DEMO-009", "Silver coin, 10 g", "Silver items", "pcs", 950, 1150, 20, 5, J("Silver", "925 Silver", "10.0", "10.0", "50", "")),
                new Item("DEMO-010", "Platinum couple bands", "Rings", "pair", 88000, 99000, 1, 1, J("Platinum", "18K", "12.0", "11.6", "8%", "")),
            };
        }
        if (Has("Size") && Has("Colour"))
            return new[]
            {
                new Item("DEMO-001", "Cotton shirt", "Men", "pcs", 450, 799, 20, 5, F(("Size", "M"), ("Colour", "White"), ("Brand", "Demo"))),
                new Item("DEMO-002", "Denim jeans", "Men", "pcs", 800, 1499, 15, 5, F(("Size", "L"), ("Colour", "Blue"))),
                new Item("DEMO-003", "Kurti", "Women", "pcs", 380, 699, 25, 6, F(("Size", "M"), ("Colour", "Maroon"))),
                new Item("DEMO-004", "Saree, silk blend", "Women", "pcs", 1200, 2199, 8, 2, F(("Size", "XL"), ("Colour", "Green"))),
                new Item("DEMO-005", "Kids T-shirt", "Kids", "pcs", 150, 299, 30, 8, F(("Size", "S"), ("Colour", "Yellow"))),
                new Item("DEMO-006", "Leather belt", "Accessories", "pcs", 220, 449, 3, 4, F(("Colour", "Brown"))),
            };
        if (Has("Expiry date"))
            return new[]
            {
                new Item("DEMO-001", "Basmati rice", "Staples", "kg", 75, 95, 50, 10, F(("Brand", "Demo"), ("Expiry date", DateTime.Today.AddMonths(12).ToString("yyyy-MM-dd")))),
                new Item("DEMO-002", "Toor dal", "Staples", "kg", 110, 140, 30, 8, F(("Expiry date", DateTime.Today.AddMonths(8).ToString("yyyy-MM-dd")))),
                new Item("DEMO-003", "Potato chips", "Snacks", "pcs", 15, 20, 60, 15, F(("Expiry date", DateTime.Today.AddMonths(3).ToString("yyyy-MM-dd")))),
                new Item("DEMO-004", "Mango juice 1 l", "Beverages", "pcs", 80, 110, 4, 6, F(("Expiry date", DateTime.Today.AddMonths(6).ToString("yyyy-MM-dd")))),
                new Item("DEMO-005", "Milk 500 ml", "Dairy", "pcs", 27, 30, 40, 10, F(("Expiry date", DateTime.Today.AddDays(3).ToString("yyyy-MM-dd")))),
                new Item("DEMO-006", "Dish soap", "Household", "pcs", 45, 60, 25, 6, F()),
            };
        return new[]
        {
            new Item("DEMO-001", "Ball pen, blue", "General", "pcs", 6, 10, 100, 20, F()),
            new Item("DEMO-002", "Notebook, 200 pages", "General", "pcs", 45, 70, 40, 10, F()),
            new Item("DEMO-003", "Water bottle, 1 l", "General", "pcs", 120, 199, 15, 5, F()),
            new Item("DEMO-004", "Phone charger", "General", "pcs", 250, 449, 3, 5, F()),
            new Item("DEMO-005", "Umbrella", "General", "pcs", 180, 299, 12, 4, F()),
            new Item("DEMO-006", "LED bulb, 9 W", "General", "pcs", 60, 99, 50, 10, F()),
        };
    }
}
