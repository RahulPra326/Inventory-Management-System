using Inventory.Core.Models;

namespace Inventory.Core.Services;

/// <summary>Starter categories and custom fields for common shop types. Everything can be edited later.</summary>
public static class ShopTemplates
{
    public const string General = "General store";
    public const string Jewelry = "Jewelry";
    public const string Clothing = "Clothing";
    public const string Grocery = "Grocery";

    public static IReadOnlyList<string> All { get; } = new[] { General, Jewelry, Clothing, Grocery };

    public record Template(PricingMode Pricing, decimal TaxRate, string[] Categories, CustomFieldDef[] Fields);

    public static Template Get(string name) => name switch
    {
        Jewelry => new(PricingMode.RateBased, 3m,
            new[] { "Rings", "Necklaces", "Earrings", "Bangles", "Chains", "Pendants", "Silver items" },
            new[]
            {
                Field("Metal", CustomFieldType.List, "Gold,Silver,Platinum", required: true, onBill: true),
                Field("Purity", CustomFieldType.List, "24K,22K,18K,14K,925 Silver", required: true, onBill: true),
                Field("Gross weight (g)", CustomFieldType.Decimal, onBill: true),
                Field("Net weight (g)", CustomFieldType.Decimal, required: true, onBill: true, role: CustomFieldRole.PricingWeight),
                Field("Stone weight (ct)", CustomFieldType.Decimal),
                Field("Making charge", CustomFieldType.Decimal, role: CustomFieldRole.MakingCharge),
                Field("HUID", CustomFieldType.Text, onBill: true),
            }),
        Clothing => new(PricingMode.FixedPrice, 5m,
            new[] { "Men", "Women", "Kids", "Accessories" },
            new[]
            {
                Field("Size", CustomFieldType.List, "XS,S,M,L,XL,XXL", onBill: true),
                Field("Colour", CustomFieldType.Text, onBill: true),
                Field("Brand", CustomFieldType.Text),
            }),
        Grocery => new(PricingMode.FixedPrice, 5m,
            new[] { "Staples", "Snacks", "Beverages", "Dairy", "Household" },
            new[]
            {
                Field("Brand", CustomFieldType.Text),
                Field("Expiry date", CustomFieldType.Date),
                Field("Batch number", CustomFieldType.Text),
            }),
        _ => new(PricingMode.FixedPrice, 0m, new[] { "General" }, Array.Empty<CustomFieldDef>()),
    };

    private static CustomFieldDef Field(string name, CustomFieldType type, string options = "",
        bool required = false, bool onBill = false, CustomFieldRole role = CustomFieldRole.None) => new()
    {
        Name = name, Type = type, Options = options, IsRequired = required, ShowOnBill = onBill, Role = role
    };
}
