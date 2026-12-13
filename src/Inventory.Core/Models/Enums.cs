namespace Inventory.Core.Models;

public enum UserRole { Owner = 0, Staff = 1 }

/// <summary>How sale prices are worked out for this shop.</summary>
public enum PricingMode
{
    /// <summary>Each product has a fixed sale price.</summary>
    FixedPrice = 0,
    /// <summary>Price = weight × today's rate + making charge (e.g. jewelry).</summary>
    RateBased = 1
}

public enum CustomFieldType { Text = 0, Number = 1, Decimal = 2, Date = 3, List = 4 }

/// <summary>
/// Optional meaning of a custom field, used by rate-based pricing.
/// Lets any shop type say "this field is the weight" without code changes.
/// </summary>
public enum CustomFieldRole { None = 0, PricingWeight = 1, MakingCharge = 2 }

public enum PartyType { Customer = 0, Supplier = 1 }

public enum TxnType { Sale = 0, Purchase = 1, SaleReturn = 2, PurchaseReturn = 3, Adjustment = 4 }

public enum PaymentMode { Cash = 0, Card = 1, Upi = 2, BankTransfer = 3, Credit = 4 }
