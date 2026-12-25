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
public enum CustomFieldRole
{
    None = 0,
    /// <summary>The weight used for rate-based pricing (e.g. net weight in grams).</summary>
    PricingWeight = 1,
    /// <summary>Old way of storing a flat making charge. Kept only so old databases can be upgraded; use Product.MakingType instead.</summary>
    MakingCharge = 2,
    /// <summary>The product's expiry date, used for "expiring soon" alerts (kirana, pharmacy).</summary>
    ExpiryDate = 3,
    /// <summary>The metal (Gold, Silver...), which decides the rate per gram an item is priced at.</summary>
    Metal = 4,
    /// <summary>The metal's purity (22K, 18K...), which decides the rate together with the metal.</summary>
    Purity = 5
}

/// <summary>How a jeweller's making charge (labour / "majuri") is worked out for an item.</summary>
public enum MakingChargeType
{
    None = 0,
    /// <summary>Amount per gram of the pricing weight.</summary>
    PerGram = 1,
    /// <summary>Percent of the metal value (weight × today's rate), like "VA" or wastage %.</summary>
    Percent = 2,
    /// <summary>A flat amount per piece.</summary>
    Fixed = 3
}

public enum PartyType { Customer = 0, Supplier = 1 }

public enum TxnType { Sale = 0, Purchase = 1, SaleReturn = 2, PurchaseReturn = 3, Adjustment = 4,
    /// <summary>Old goods bought from a customer for money, with no new item sold.</summary>
    OldItemPurchase = 5 }

/// <summary>Which way money goes in a payment.</summary>
public enum PaymentDirection { Received = 0, PaidOut = 1 }

public enum PaymentMode { Cash = 0, Card = 1, Upi = 2, BankTransfer = 3, Credit = 4 }
