namespace Inventory.Core.Models;

public class Shop
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Address { get; set; } = "";
    public string Phone { get; set; } = "";
    /// <summary>The shop's GSTIN. Kept, but not used on bills, when the shop is not GST registered.</summary>
    public string TaxNumber { get; set; } = "";
    /// <summary>
    /// Whether the shop is registered for GST. A shop that is not may not collect GST, so its sales have no tax at all.
    /// Null = the owner of an older shop has not answered yet; sales are then taxed as before.
    /// </summary>
    public bool? GstRegistered { get; set; }
    /// <summary>False only when the owner has said that the shop is not GST registered.</summary>
    public bool ChargesGst => GstRegistered != false;
    public string CurrencySymbol { get; set; } = "₹";
    public PricingMode PricingMode { get; set; }
    /// <summary>Default tax rate in percent applied to new products.</summary>
    public decimal DefaultTaxRate { get; set; }
    /// <summary>
    /// Rate per gram for "Other items": weight-priced items that have no metal. Items with a metal use MetalRate instead.
    /// Changed only through RateService, which also writes the history.
    /// </summary>
    public decimal CurrentRate { get; set; }
    /// <summary>Set when an upgrade split the single rate by metal and purity, until the user has seen the note about it.</summary>
    public bool RatesNoticePending { get; set; }
    public string BillFooter { get; set; } = "Thank you for shopping with us!";
    /// <summary>The kind of store (Jewelry, Kirana / Grocery, Clothing...). Decides which features are switched on by default.</summary>
    public string StoreType { get; set; } = "";
    /// <summary>Products carry a making charge that is added to weight × rate (jewelry).</summary>
    public bool UseMakingCharges { get; set; }
    /// <summary>Products have an expiry date and the dashboard warns about items expiring soon (kirana, pharmacy).</summary>
    public bool TrackExpiry { get; set; }
    /// <summary>Making charge type given to new products.</summary>
    public MakingChargeType DefaultMakingType { get; set; }
    /// <summary>Making charge value given to new products (per gram, percent or flat, by type).</summary>
    public decimal DefaultMakingValue { get; set; }
    /// <summary>BCrypt hash of the owner's recovery code, used to reset a forgotten password.</summary>
    public string RecoveryCodeHash { get; set; } = "";
    /// <summary>The shop's logo as a small PNG (at most 256 px wide or tall), or null when it has none.</summary>
    public byte[]? Logo { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    /// <summary>Jewellers buy old items for money; other shops do not see that page.</summary>
    public bool BuysOldItems => UseMakingCharges || PricingMode == PricingMode.RateBased;
}

/// <summary>Today's rate per gram for one metal and purity. A blank purity covers every purity of that metal without its own row.</summary>
public class MetalRate
{
    public int Id { get; set; }
    public int ShopId { get; set; }
    public string Metal { get; set; } = "";
    public string Purity { get; set; } = "";
    /// <summary>0 = not entered yet.</summary>
    public decimal Rate { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public int? UserId { get; set; }
    public int SortOrder { get; set; }
}

/// <summary>One change of a rate. A blank metal is the "Other items" rate.</summary>
public class RateChange
{
    public int Id { get; set; }
    public int ShopId { get; set; }
    public string Metal { get; set; } = "";
    public string Purity { get; set; } = "";
    public decimal OldRate { get; set; }
    public decimal NewRate { get; set; }
    public DateTime ChangedAt { get; set; }
    public int UserId { get; set; }
}

public class User
{
    public int Id { get; set; }
    public int ShopId { get; set; }
    public string Username { get; set; } = "";
    public string FullName { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public UserRole Role { get; set; }
    public bool IsActive { get; set; } = true;
}

public class Category
{
    public int Id { get; set; }
    public int ShopId { get; set; }
    public string Name { get; set; } = "";
    public int? ParentId { get; set; }
    public Category? Parent { get; set; }
    public override string ToString() => Name;
}

public class Product
{
    public int Id { get; set; }
    public int ShopId { get; set; }
    public int? CategoryId { get; set; }
    public Category? Category { get; set; }
    /// <summary>SKU, barcode or tag number. Unique within a shop.</summary>
    public string Sku { get; set; } = "";
    public string Name { get; set; } = "";
    public string Unit { get; set; } = "pcs";
    public decimal CostPrice { get; set; }
    public decimal SalePrice { get; set; }
    public decimal TaxRate { get; set; }
    public decimal ReorderLevel { get; set; }
    /// <summary>How this item's making charge is worked out (jewelry).</summary>
    public MakingChargeType MakingType { get; set; }
    /// <summary>Making charge per gram, percent of metal value, or flat amount, depending on MakingType.</summary>
    public decimal MakingValue { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public List<ProductFieldValue> FieldValues { get; set; } = new();
    public override string ToString() => string.IsNullOrEmpty(Sku) ? Name : $"{Sku} - {Name}";
}

/// <summary>A shop-defined extra field, e.g. Metal, Purity, Net weight (jewelry) or Size, Colour (clothing).</summary>
public class CustomFieldDef
{
    public int Id { get; set; }
    public int ShopId { get; set; }
    /// <summary>When set, the field applies only to products of this category.</summary>
    public int? CategoryId { get; set; }
    public string Name { get; set; } = "";
    public CustomFieldType Type { get; set; }
    /// <summary>Comma-separated choices for List fields.</summary>
    public string Options { get; set; } = "";
    public bool IsRequired { get; set; }
    public bool ShowOnBill { get; set; }
    public CustomFieldRole Role { get; set; }
    public int SortOrder { get; set; }

    public IReadOnlyList<string> OptionList =>
        Options.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

public class ProductFieldValue
{
    public int Id { get; set; }
    public int ProductId { get; set; }
    public int FieldDefId { get; set; }
    public CustomFieldDef? FieldDef { get; set; }
    public string Value { get; set; } = "";
}

/// <summary>A customer or supplier.</summary>
public class Party
{
    public int Id { get; set; }
    public int ShopId { get; set; }
    public PartyType Type { get; set; }
    public string Name { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Address { get; set; } = "";
    public string TaxNumber { get; set; } = "";
    public override string ToString() => string.IsNullOrEmpty(Phone) ? Name : $"{Name} ({Phone})";
}

/// <summary>How a bill was worked out, which also decides how it is printed.</summary>
public enum BillFormat
{
    /// <summary>Saved before the bill discount came off before tax. What was unpaid on a return was not recorded as owed to anyone.</summary>
    Old = 0,
    /// <summary>The bill discount is spread over the items and tax is worked out on what is left.</summary>
    Current = 1,
    /// <summary>A return of items from an Old bill, so its discount comes off after tax like on that bill.</summary>
    ReturnOfOldBill = 2
}

/// <summary>
/// What is unpaid on a bill. Positive = the customer or supplier owes the shop, negative = the shop owes them.
/// Saved is what was unpaid when the bill was made; Paid and Returned are what was settled since then, always positive.
/// </summary>
public record TxnBalance(decimal Saved, decimal Paid = 0, decimal Returned = 0)
{
    public decimal Current => Saved - Math.Sign(Saved) * (Paid + Returned);
    public bool IsSettledLater => Paid != 0 || Returned != 0;
}

/// <summary>A sale, purchase, return, stock adjustment or old item purchase.</summary>
public class Txn
{
    public int Id { get; set; }
    public int ShopId { get; set; }
    public TxnType Type { get; set; }
    /// <summary>Human-readable number, e.g. S-000123.</summary>
    public string Number { get; set; } = "";
    public DateTime Date { get; set; } = DateTime.Now;
    public int? PartyId { get; set; }
    public Party? Party { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }
    public decimal Subtotal { get; set; }
    public decimal Discount { get; set; }
    public decimal Tax { get; set; }
    public decimal Total { get; set; }
    /// <summary>
    /// Value of the old items taken from the customer: the sum of OldItems when they were listed. On a sale it is given
    /// in exchange and is not part of Total or Discount; on an old item purchase it is the same as Total.
    /// </summary>
    public decimal OldItemValue { get; set; }
    /// <summary>Money paid. On a sale, negative means the shop paid the customer because the old item was worth more than the bill.</summary>
    public decimal PaidAmount { get; set; }
    public PaymentMode PaymentMode { get; set; }
    /// <summary>Rate per gram used for this bill when it had a single one (0 otherwise). TxnLine.RatePerGram has each item's own.</summary>
    public decimal RateUsed { get; set; }
    public string Notes { get; set; } = "";
    public List<TxnLine> Lines { get; set; } = new();
    /// <summary>Old items taken in exchange on a sale, or bought on an old item purchase. Empty when only a value was entered.</summary>
    public List<OldItem> OldItems { get; set; } = new();
    public BillFormat Format { get; set; }
    /// <summary>The shop's answer about GST when this bill was made; null when it had not been asked.</summary>
    public bool? GstRegistered { get; set; }
    /// <summary>The shop's GSTIN when this bill was made, so that a later change does not alter the bill.</summary>
    public string ShopTaxNumber { get; set; } = "";
    /// <summary>The sale that a customer return was made from; null for a return without a bill.</summary>
    public int? OriginalTxnId { get; set; }
    /// <summary>The part of a customer return that was taken off what was unpaid on the original sale.</summary>
    public decimal AdjustedAmount { get; set; }
    public DateTime? CancelledAt { get; set; }
    public int? CancelledByUserId { get; set; }
    public string CancelReason { get; set; } = "";
    public bool IsCancelled => CancelledAt != null;

    /// <summary>
    /// What has to be paid in money. On a sale: the total less the old item, negative when the shop has to pay the customer.
    /// On an old item purchase: what the shop pays for the old items. On a return: the total less what came off the unpaid balance.
    /// </summary>
    public decimal NetPayable => Type == TxnType.OldItemPurchase ? Total : Total - OldItemValue - AdjustedAmount;
    /// <summary>
    /// What was left unpaid when the bill was saved. On a sale, positive = the customer owes the shop, negative = the shop owes
    /// the customer. Later payments are not in it: see Due.
    /// </summary>
    public decimal Balance => NetPayable - PaidAmount;
    /// <summary>What the customer still owed on this sale when it was saved.</summary>
    public decimal OwedByCustomer => Type == TxnType.Sale ? Math.Max(0, Balance) : 0;
    /// <summary>What the shop still owed the customer when this was saved: for old items, or for returned goods.</summary>
    public decimal OwedToCustomer => Type switch
    {
        TxnType.OldItemPurchase => Math.Max(0, Balance),
        TxnType.Sale when OldItemValue > 0 => Math.Max(0, -Balance),
        TxnType.SaleReturn when CountsUnpaidReturn => Math.Max(0, Balance),
        _ => 0
    };
    /// <summary>Unpaid returns count as owed only on newer bills, and only when it is known to whom.</summary>
    private bool CountsUnpaidReturn => Format != BillFormat.Old && PartyId != null;

    /// <summary>What was unpaid when the bill was saved: positive = owed to the shop, negative = owed by the shop.</summary>
    public decimal SavedDue => Type switch
    {
        TxnType.Purchase when PartyId != null => -Math.Max(0, Balance),
        TxnType.PurchaseReturn when CountsUnpaidReturn => Math.Max(0, Balance),
        _ => OwedByCustomer - OwedToCustomer
    };

    /// <summary>What is unpaid now, filled in by the services that load bills. Never worked out anywhere but in BalanceService.</summary>
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public TxnBalance? Due { get; set; }
    /// <summary>Filled in when one bill is loaded: the number of the bill a return was made from.</summary>
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public string OriginalNumber { get; set; } = "";
    /// <summary>Filled in when one bill is loaded: who cancelled it.</summary>
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public string CancelledByName { get; set; } = "";
}

/// <summary>Money received from, or paid out to, a customer or supplier after the bill, set against one or more bills.</summary>
public class Payment
{
    public int Id { get; set; }
    public int ShopId { get; set; }
    public int PartyId { get; set; }
    public Party? Party { get; set; }
    public PaymentDirection Direction { get; set; }
    /// <summary>RC-000001 for money received, PV-000001 for money paid out.</summary>
    public string Number { get; set; } = "";
    public DateTime Date { get; set; } = DateTime.Now;
    public decimal Amount { get; set; }
    public PaymentMode Mode { get; set; }
    public string Note { get; set; } = "";
    public int UserId { get; set; }
    public User? User { get; set; }
    public DateTime? CancelledAt { get; set; }
    public int? CancelledByUserId { get; set; }
    public string CancelReason { get; set; } = "";
    public bool IsCancelled => CancelledAt != null;
    public List<PaymentAllocation> Allocations { get; set; } = new();
}

/// <summary>The part of a payment that settles one bill.</summary>
public class PaymentAllocation
{
    public int Id { get; set; }
    public int PaymentId { get; set; }
    public int TxnId { get; set; }
    public decimal Amount { get; set; }
    /// <summary>Filled in when a payment is loaded: the bill's number.</summary>
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public string TxnNumber { get; set; } = "";
}

/// <summary>One old item (usually jewellery) taken from a customer. It does not go into product stock.</summary>
public class OldItem
{
    public int Id { get; set; }
    public int TxnId { get; set; }
    public string Description { get; set; } = "";
    public string Metal { get; set; } = "";
    public string Purity { get; set; } = "";
    public decimal GrossWeight { get; set; }
    /// <summary>Weight of stones, dirt and so on that is not metal.</summary>
    public decimal LessWeight { get; set; }
    public decimal NetWeight => GrossWeight - LessWeight;
    /// <summary>Buying rate per gram agreed for this item.</summary>
    public decimal Rate { get; set; }
    /// <summary>Percent taken off for melting or wastage.</summary>
    public decimal DeductionPercent { get; set; }
    public decimal Value { get; set; }
}

public class TxnLine
{
    public int Id { get; set; }
    public int TxnId { get; set; }
    public int ProductId { get; set; }
    public Product? Product { get; set; }
    /// <summary>Stock change: positive = into stock, negative = out of stock.</summary>
    public decimal Qty { get; set; }
    public decimal Rate { get; set; }
    /// <summary>Pricing weight of one unit, when sold by weight × rate (0 otherwise).</summary>
    public decimal Weight { get; set; }
    /// <summary>Rate per gram this item was priced at (0 when not priced by weight, and on bills made before it was recorded).</summary>
    public decimal RatePerGram { get; set; }
    /// <summary>Making charge for one unit, included in Rate (0 when none).</summary>
    public decimal MakingCharge { get; set; }
    /// <summary>The making charge as a percent of the metal value (0 when none, and on bills made before it was recorded).</summary>
    public decimal MakingPercent { get; set; }
    public decimal Discount { get; set; }
    public decimal TaxRate { get; set; }
    public decimal TaxAmount { get; set; }
    /// <summary>What the line adds to the bill's total, with tax. From BillFormat.Current on, the share of the bill discount is off.</summary>
    public decimal LineTotal { get; set; }
    /// <summary>This line's share of the bill discount (0 on bills made before it was recorded).</summary>
    public decimal BillDiscount { get; set; }
    /// <summary>On a customer return: the line of the original sale that is returned.</summary>
    public int? OriginalLineId { get; set; }
    /// <summary>Quantity × rate less the item discount, before the bill discount and tax.</summary>
    public decimal Gross => LineTotal - TaxAmount + BillDiscount;
}
