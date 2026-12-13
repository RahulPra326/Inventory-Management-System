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
        using var db = _db.Create();
        db.Shops.Update(shop);
        db.SaveChanges();
    }

    public void SetCurrentRate(int shopId, decimal rate)
    {
        using var db = _db.Create();
        var shop = db.Shops.Find(shopId)!;
        shop.CurrentRate = rate;
        db.SaveChanges();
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
        if (field.Role != CustomFieldRole.None &&
            db.CustomFieldDefs.Any(f => f.ShopId == field.ShopId && f.Role == field.Role && f.Id != field.Id))
            throw new InvalidOperationException("Another field already has this pricing role.");
        if (field.Id == 0) db.CustomFieldDefs.Add(field); else db.CustomFieldDefs.Update(field);
        db.SaveChanges();
        return field;
    }

    public void DeleteField(int fieldId)
    {
        using var db = _db.Create();
        db.ProductFieldValues.Where(v => v.FieldDefId == fieldId).ExecuteDelete();
        db.CustomFieldDefs.Where(f => f.Id == fieldId).ExecuteDelete();
    }
}
