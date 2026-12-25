using Inventory.Core.Models;

namespace Inventory.Core.Services;

/// <summary>
/// Store types: each one switches on the features that kind of shop needs and gives it starter
/// categories and product fields. Everything can be changed later in Settings.
/// </summary>
public static class ShopTemplates
{
    public const string General = "General store";
    public const string Jewelry = "Jewelry";
    public const string Clothing = "Clothing";
    public const string Grocery = "Kirana / Grocery";

    public static IReadOnlyList<string> All { get; } = new[] { General, Jewelry, Grocery, Clothing };

    /// <summary>Starter setup and feature switches for a store type.</summary>
    public record Template(PricingMode Pricing, decimal TaxRate, string[] Categories, CustomFieldDef[] Fields,
        bool MakingCharges = false, bool TrackExpiry = false,
        MakingChargeType MakingType = MakingChargeType.None, decimal MakingValue = 0)
    {
        /// <summary>One line per feature, shown when picking a store type.</summary>
        public string Summary => string.Join("\n", new[]
        {
            Pricing == PricingMode.RateBased ? "• Price = weight × today's rate" : "• Fixed sale price per item",
            MakingCharges ? "• Making charges (per gram, % of metal value, or fixed) on items and bills" : "",
            TrackExpiry ? "• Expiry dates, with items expiring soon shown on the dashboard" : "",
            Fields.Length > 0 ? "• Product fields: " + string.Join(", ", Fields.Select(f => f.Name)) : "",
        }.Where(s => s.Length > 0));
    }

    public static Template Get(string name) => name switch
    {
        Jewelry => new(PricingMode.RateBased, 3m,
            new[] { "Rings", "Necklaces", "Earrings", "Bangles", "Chains", "Pendants", "Silver items" },
            new[]
            {
                Field("Metal", CustomFieldType.List, "Gold,Silver,Platinum", required: true, onBill: true, role: CustomFieldRole.Metal),
                Field("Purity", CustomFieldType.List, "24K,22K,20K,18K,14K,925 Silver", required: true, onBill: true, role: CustomFieldRole.Purity),
                Field("Gross weight (g)", CustomFieldType.Decimal, onBill: true),
                Field("Net weight (g)", CustomFieldType.Decimal, required: true, onBill: true, role: CustomFieldRole.PricingWeight),
                Field("Stone weight (ct)", CustomFieldType.Decimal),
                Field("HUID", CustomFieldType.Text, onBill: true),
            },
            MakingCharges: true, MakingType: MakingChargeType.PerGram),
        Clothing => new(PricingMode.FixedPrice, 5m,
            new[] { "Men", "Women", "Kids", "Accessories" },
            new[]
            {
                Field("Size", CustomFieldType.List, "XS,S,M,L,XL,XXL", onBill: true),
                Field("Colour", CustomFieldType.Text, onBill: true),
                Field("Brand", CustomFieldType.Text),
            }),
        Grocery or "Grocery" => new(PricingMode.FixedPrice, 5m,
            new[] { "Staples", "Snacks", "Beverages", "Dairy", "Household" },
            new[]
            {
                Field("Brand", CustomFieldType.Text),
                Field("MRP", CustomFieldType.Decimal, onBill: true),
                Field("Expiry date", CustomFieldType.Date, role: CustomFieldRole.ExpiryDate),
                Field("Batch number", CustomFieldType.Text),
            },
            TrackExpiry: true),
        _ => new(PricingMode.FixedPrice, 0m, new[] { "General" }, Array.Empty<CustomFieldDef>()),
    };

    private static CustomFieldDef Field(string name, CustomFieldType type, string options = "",
        bool required = false, bool onBill = false, CustomFieldRole role = CustomFieldRole.None) => new()
    {
        Name = name, Type = type, Options = options, IsRequired = required, ShowOnBill = onBill, Role = role
    };
}
