using System.Globalization;
using Inventory.Core.Models;

namespace Inventory.Core.Services;

/// <summary>How a weight-priced item's selling rate is made up: metal value plus making charge (also as a percent of the metal value).</summary>
public record PriceBreakdown(decimal Weight, decimal MetalValue, decimal Making, decimal MakingPercent = 0)
{
    public decimal Rate => MetalValue + Making;
}

/// <summary>Works out a product's selling rate for a bill.</summary>
public static class PricingService
{
    /// <summary>
    /// Fixed-price shops use the product's sale price. Rate-based shops use
    /// weight × rate + making charge, falling back to the sale price when the product has no weight.
    /// </summary>
    public static decimal GetSaleRate(Product product, PricingMode mode, decimal currentRate, bool useMaking = true) =>
        GetBreakdown(product, mode, currentRate, useMaking)?.Rate ?? product.SalePrice;

    /// <summary>The metal value and making charge for one unit, or null when the item is not priced by weight.</summary>
    public static PriceBreakdown? GetBreakdown(Product product, PricingMode mode, decimal currentRate, bool useMaking = true)
    {
        if (mode != PricingMode.RateBased || currentRate <= 0) return null;
        var weight = GetRoleValue(product, CustomFieldRole.PricingWeight);
        if (weight is null or <= 0) return null;
        var metal = Round(weight.Value * currentRate);
        var making = useMaking ? MakingAmount(product.MakingType, product.MakingValue, weight.Value, metal) : 0m;
        var percent = useMaking && product.MakingType == MakingChargeType.Percent ? product.MakingValue : MakingPercent(making, metal);
        return new PriceBreakdown(weight.Value, metal, making, percent);
    }

    /// <summary>A making charge amount as a percent of the metal value, to 2 decimals.</summary>
    public static decimal MakingPercent(decimal making, decimal metalValue) => metalValue > 0 ? Round(making * 100m / metalValue) : 0m;

    /// <summary>Making charge for one piece.</summary>
    public static decimal MakingAmount(MakingChargeType type, decimal value, decimal weight, decimal metalValue) => type switch
    {
        MakingChargeType.PerGram => Round(weight * value),
        MakingChargeType.Percent => Round(metalValue * value / 100m),
        MakingChargeType.Fixed => Round(value),
        _ => 0m
    };

    /// <summary>The text of the product's field with this role, or "" when it has none.</summary>
    public static string GetRoleText(Product product, CustomFieldRole role) =>
        product.FieldValues.FirstOrDefault(f => f.FieldDef?.Role == role)?.Value.Trim() ?? "";

    public static decimal? GetRoleValue(Product product, CustomFieldRole role)
    {
        var v = product.FieldValues.FirstOrDefault(f => f.FieldDef?.Role == role);
        return v != null && decimal.TryParse(v.Value, NumberStyles.Number, CultureInfo.CurrentCulture, out var d) ? d : null;
    }

    /// <summary>Short text for a making charge, e.g. "450/g", "12%" or "2500". Empty when there is none.</summary>
    public static string FormatMaking(MakingChargeType type, decimal value) => type switch
    {
        MakingChargeType.PerGram => $"{value.ToString("0.##", CultureInfo.CurrentCulture)}/g",
        MakingChargeType.Percent => $"{value.ToString("0.##", CultureInfo.CurrentCulture)}%",
        MakingChargeType.Fixed => value.ToString("0.##", CultureInfo.CurrentCulture),
        _ => ""
    };

    /// <summary>
    /// Reads making-charge text as typed in Excel: "450/g" or "450 per gram" (per gram), "12%" (percent),
    /// "2500" (fixed per piece). Blank means no making charge. Returns false when the text is not understood.
    /// </summary>
    public static bool TryParseMaking(string? text, out MakingChargeType type, out decimal value)
    {
        type = MakingChargeType.None;
        value = 0;
        var s = (text ?? "").Trim().ToLowerInvariant().Replace("₹", "").Replace("rs.", "").Replace("rs", "").Trim();
        if (s.Length == 0) return true;

        var kind = MakingChargeType.Fixed;
        if (s.EndsWith('%')) { kind = MakingChargeType.Percent; s = s[..^1]; }
        else
            foreach (var suffix in new[] { "per gram", "/gram", "/gm", "/g", "per g" })
                if (s.EndsWith(suffix)) { kind = MakingChargeType.PerGram; s = s[..^suffix.Length]; break; }

        if (!decimal.TryParse(s.Trim(), NumberStyles.Number, CultureInfo.CurrentCulture, out var v)) return false;
        if (v < 0 || (kind == MakingChargeType.Percent && v > 100)) return false;
        type = v == 0 ? MakingChargeType.None : kind;
        value = v;
        return true;
    }

    private static decimal Round(decimal d) => Math.Round(d, 2, MidpointRounding.AwayFromZero);
}
