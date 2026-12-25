namespace Inventory.Core.Models;

/// <summary>Friendly names for enum values shown on screen and on bills.</summary>
public static class Labels
{
    public static string Label(this PaymentMode mode) => mode switch
    {
        PaymentMode.Upi => "UPI",
        PaymentMode.BankTransfer => "Bank transfer",
        _ => mode.ToString()
    };

    public static string Label(this TxnType type) => type switch
    {
        TxnType.SaleReturn => "Customer return",
        TxnType.PurchaseReturn => "Return to supplier",
        TxnType.Adjustment => "Stock adjustment",
        TxnType.OldItemPurchase => "Old item purchase",
        _ => type.ToString()
    };

    public static string Label(this PaymentDirection direction) =>
        direction == PaymentDirection.Received ? "Payment received" : "Payment made";

    public static string Label(this MakingChargeType type) => type switch
    {
        MakingChargeType.PerGram => "Per gram",
        MakingChargeType.Percent => "% of metal value",
        MakingChargeType.Fixed => "Fixed per piece",
        _ => "No making charge"
    };

    public static string Label(this PricingMode mode) => mode switch
    {
        PricingMode.RateBased => "Weight × today's rate",
        _ => "Fixed price per item"
    };

    public static string Label(this CustomFieldRole role) => role switch
    {
        CustomFieldRole.PricingWeight => "Weight (for rate pricing)",
        CustomFieldRole.ExpiryDate => "Expiry date",
        CustomFieldRole.MakingCharge => "Making charge (old)",
        CustomFieldRole.Metal => "Metal (for its own rate)",
        CustomFieldRole.Purity => "Purity (for its own rate)",
        _ => "None"
    };

    public static string Label(object? value) => value switch
    {
        MakingChargeType m => m.Label(),
        PricingMode p => p.Label(),
        CustomFieldRole r => r.Label(),
        PaymentMode m => m.Label(),
        TxnType t => t.Label(),
        PaymentDirection d => d.Label(),
        null => "",
        _ => value.ToString() ?? ""
    };
}
