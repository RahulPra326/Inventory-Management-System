using System.Globalization;
using Inventory.Core.Models;

namespace Inventory.Core.Services;

/// <summary>Works out a product's selling rate for a bill.</summary>
public static class PricingService
{
    /// <summary>
    /// Fixed-price shops use the product's sale price. Rate-based shops use
    /// weight × rate + making charge, falling back to the sale price when the product has no weight.
    /// </summary>
    public static decimal GetSaleRate(Product product, PricingMode mode, decimal currentRate)
    {
        if (mode != PricingMode.RateBased || currentRate <= 0) return product.SalePrice;
        var weight = GetRoleValue(product, CustomFieldRole.PricingWeight);
        if (weight is null or <= 0) return product.SalePrice;
        var making = GetRoleValue(product, CustomFieldRole.MakingCharge) ?? 0m;
        return Math.Round(weight.Value * currentRate + making, 2, MidpointRounding.AwayFromZero);
    }

    public static decimal? GetRoleValue(Product product, CustomFieldRole role)
    {
        var v = product.FieldValues.FirstOrDefault(f => f.FieldDef?.Role == role);
        return v != null && decimal.TryParse(v.Value, NumberStyles.Number, CultureInfo.CurrentCulture, out var d) ? d : null;
    }
}
