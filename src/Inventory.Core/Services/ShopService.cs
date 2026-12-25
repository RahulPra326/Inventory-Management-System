using Inventory.Core.Data;
using Inventory.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Core.Services;

/// <summary>Shop settings, categories and custom field definitions.</summary>
public class ShopService
{
    private readonly Database _db;
    public ShopService(Database db) => _db = db;

    public Shop GetShop(int shopId)
    {
        using var db = _db.Create();
        return db.Shops.AsNoTracking().First(s => s.Id == shopId);
    }

    public void SaveShop(Shop shop)
    {
        if (string.IsNullOrWhiteSpace(shop.Name)) throw new ArgumentException("Shop name is required.");
        if (shop.DefaultMakingValue < 0) throw new ArgumentException("The making charge cannot be negative.");
        if (shop.DefaultMakingType == MakingChargeType.Percent && shop.DefaultMakingValue > 100)
            throw new ArgumentException("Making charge % must be 100 or less.");
        // Typing a GSTIN answers the question for a shop that was never asked.
        if (shop.GstRegistered == null && !string.IsNullOrWhiteSpace(shop.TaxNumber)) shop.GstRegistered = true;
        CheckGst(shop);
        using var db = _db.Create();
        var entry = db.Shops.Update(shop);
        // Rates have their own screen and history, so an older copy of the shop must not put an earlier rate back.
        entry.Property(s => s.CurrentRate).IsModified = false;
        entry.Property(s => s.RatesNoticePending).IsModified = false;
        RateService.AddDefaultRows(db, shop);
        db.SaveChanges();
    }

    /// <summary>
    /// Why this is not a GSTIN, or null when it is. Only the format is checked: 2 digits for the state, the 10-character PAN,
    /// 1 letter or digit, the letter Z, and 1 check letter or digit.
    /// </summary>
    public static string? GstinProblem(string? gstin)
    {
        var s = NormalizeGstin(gstin);
        if (s.Length == 0) return "Enter the shop's GSTIN, or choose No if the shop is not registered for GST.";
        if (s.Length != 15) return $"A GSTIN has 15 characters, but this one has {s.Length}. Check it against the GST certificate.";
        return System.Text.RegularExpressions.Regex.IsMatch(s, "^[0-9]{2}[A-Z]{5}[0-9]{4}[A-Z][1-9A-Z]Z[0-9A-Z]$") ? null
            : "This GSTIN is not in the right format. It looks like 27ABCDE1234F1Z5: 2 digits, the 10-character PAN, a digit or letter, Z, and a last digit or letter.";
    }

    public static string NormalizeGstin(string? gstin) =>
        new string((gstin ?? "").Where(ch => !char.IsWhiteSpace(ch)).ToArray()).ToUpperInvariant();

    internal static void CheckGst(Shop shop)
    {
        if (shop.GstRegistered != true) return;
        if (GstinProblem(shop.TaxNumber) is { } problem) throw new ArgumentException(problem);
        shop.TaxNumber = NormalizeGstin(shop.TaxNumber);
    }

    /// <summary>Saves the owner's answer to "Is the shop registered for GST?". A GSTIN is needed for Yes.</summary>
    public void SetGst(int shopId, bool registered, string gstin)
    {
        using var db = _db.Create();
        var shop = db.Shops.Find(shopId) ?? throw new InvalidOperationException("Shop not found.");
        shop.GstRegistered = registered;
        if (registered) shop.TaxNumber = gstin;
        CheckGst(shop);
        db.SaveChanges();
    }

    /// <summary>Sets or removes (null) the shop's logo, a small PNG.</summary>
    public void SetLogo(int shopId, byte[]? png)
    {
        if (png is { Length: > 2 * 1024 * 1024 }) throw new ArgumentException("The logo is too large.");
        using var db = _db.Create();
        var shop = db.Shops.Find(shopId) ?? throw new InvalidOperationException("Shop not found.");
        shop.Logo = png is { Length: > 0 } ? png : null;
        db.SaveChanges();
    }

    /// <summary>Switches a shop's features to the defaults of a store type.</summary>
    public static void ApplyFeatures(Shop shop, string storeType, ShopTemplates.Template t)
    {
        shop.StoreType = storeType;
        shop.PricingMode = t.Pricing;
        shop.UseMakingCharges = t.MakingCharges;
        shop.TrackExpiry = t.TrackExpiry;
        if (t.MakingCharges && shop.DefaultMakingType == MakingChargeType.None)
        {
            shop.DefaultMakingType = t.MakingType;
            shop.DefaultMakingValue = t.MakingValue;
        }
    }

    /// <summary>
    /// Changes the store type: switches features to that type's defaults and adds its starter
    /// categories and product fields that the shop does not have yet. Nothing is removed.
    /// Returns how many categories and fields were added.
    /// </summary>
    public (int categories, int fields) ApplyStoreType(int shopId, string storeType)
    {
        var t = ShopTemplates.Get(storeType);
        using var db = _db.Create();
        using var tx = db.Database.BeginTransaction();
        var shop = db.Shops.First(s => s.Id == shopId);
        ApplyFeatures(shop, storeType, t);

        var cats = db.Categories.Where(c => c.ShopId == shopId).Select(c => c.Name).ToList();
        var newCats = t.Categories.Where(n => !cats.Contains(n, StringComparer.OrdinalIgnoreCase)).ToList();
        foreach (var n in newCats) db.Categories.Add(new Category { ShopId = shopId, Name = n });

        var fields = db.CustomFieldDefs.Where(f => f.ShopId == shopId).ToList();
        var order = fields.Count == 0 ? 0 : fields.Max(f => f.SortOrder) + 1;
        var added = 0;
        foreach (var f in t.Fields)
        {
            var same = fields.FirstOrDefault(x => x.Name.Equals(f.Name, StringComparison.OrdinalIgnoreCase));
            if (same != null)
            {
                // Give an existing field its role (e.g. "Expiry date") if no other field has that role.
                if (f.Role != CustomFieldRole.None && same.Role == CustomFieldRole.None && fields.All(x => x.Role != f.Role))
                    same.Role = f.Role;
                continue;
            }
            var role = fields.Any(x => x.Role == f.Role) ? CustomFieldRole.None : f.Role;
            // A newly added field is never required, so existing products stay valid.
            db.CustomFieldDefs.Add(new CustomFieldDef
            {
                ShopId = shopId, Name = f.Name, Type = f.Type, Options = f.Options, ShowOnBill = f.ShowOnBill,
                Role = role, SortOrder = order++
            });
            added++;
        }
        db.SaveChanges();
        RateService.AddDefaultRows(db, shop);
        db.SaveChanges();
        tx.Commit();
        return (newCats.Count, added);
    }

    public List<Category> GetCategories(int shopId)
    {
        using var db = _db.Create();
        return db.Categories.AsNoTracking().Where(c => c.ShopId == shopId).OrderBy(c => c.Name).ToList();
    }

    public Category SaveCategory(Category category)
    {
        if (string.IsNullOrWhiteSpace(category.Name)) throw new ArgumentException("Category name is required.");
        using var db = _db.Create();
        category.Parent = null;
        if (category.Id == 0) db.Categories.Add(category); else db.Categories.Update(category);
        db.SaveChanges();
        return category;
    }

    public void DeleteCategory(int categoryId)
    {
        using var db = _db.Create();
        if (db.Products.Any(p => p.CategoryId == categoryId))
            throw new InvalidOperationException("This category still has products. Move them first.");
        if (db.Categories.Any(c => c.ParentId == categoryId))
            throw new InvalidOperationException("This category has sub-categories. Remove them first.");
        db.Categories.Where(c => c.Id == categoryId).ExecuteDelete();
    }

    public List<CustomFieldDef> GetFields(int shopId)
    {
        using var db = _db.Create();
        return db.CustomFieldDefs.AsNoTracking().Where(f => f.ShopId == shopId)
            .OrderBy(f => f.SortOrder).ThenBy(f => f.Name).ToList();
    }

    /// <summary>Fields that apply to a product in the given category (shop-wide fields plus that category's).</summary>
    public List<CustomFieldDef> GetFieldsFor(int shopId, int? categoryId) =>
        GetFields(shopId).Where(f => f.CategoryId == null || f.CategoryId == categoryId).ToList();

    public CustomFieldDef SaveField(CustomFieldDef field)
    {
        if (string.IsNullOrWhiteSpace(field.Name)) throw new ArgumentException("Field name is required.");
        if (field.Type == CustomFieldType.List && field.OptionList.Count == 0)
            throw new ArgumentException("A list field needs at least one option (comma-separated).");
        using var db = _db.Create();
        if (field.Role == CustomFieldRole.ExpiryDate && field.Type != CustomFieldType.Date)
            throw new ArgumentException("The expiry date field must be a Date field.");
        if (field.Role is CustomFieldRole.PricingWeight or CustomFieldRole.MakingCharge &&
            field.Type is not (CustomFieldType.Decimal or CustomFieldType.Number))
            throw new ArgumentException("The weight field must be a Number or Decimal field.");
        if (field.Role is CustomFieldRole.Metal or CustomFieldRole.Purity && field.Type is not (CustomFieldType.Text or CustomFieldType.List))
            throw new ArgumentException("The metal and purity fields must be Text or List fields.");
        if (field.Role != CustomFieldRole.None &&
            db.CustomFieldDefs.Any(f => f.ShopId == field.ShopId && f.Role == field.Role && f.Id != field.Id))
            throw new InvalidOperationException("Another field already has this role.");
        if (field.Id == 0) db.CustomFieldDefs.Add(field); else db.CustomFieldDefs.Update(field);
        db.SaveChanges();
        if (field.Role == CustomFieldRole.Metal && db.Shops.Find(field.ShopId) is { } shop)
        {
            RateService.AddDefaultRows(db, shop);
            db.SaveChanges();
        }
        return field;
    }

    public void DeleteField(int fieldId)
    {
        using var db = _db.Create();
        db.ProductFieldValues.Where(v => v.FieldDefId == fieldId).ExecuteDelete();
        db.CustomFieldDefs.Where(f => f.Id == fieldId).ExecuteDelete();
    }
}
