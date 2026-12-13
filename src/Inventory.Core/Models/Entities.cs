namespace Inventory.Core.Models;

public class Shop
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Address { get; set; } = "";
    public string Phone { get; set; } = "";
    public string TaxNumber { get; set; } = "";
    public string CurrencySymbol { get; set; } = "₹";
    public PricingMode PricingMode { get; set; }
    /// <summary>Default tax rate in percent applied to new products.</summary>
    public decimal DefaultTaxRate { get; set; }
    /// <summary>Last rate per unit of weight used for rate-based pricing (e.g. gold rate per gram).</summary>
    public decimal CurrentRate { get; set; }
    public string BillFooter { get; set; } = "Thank you for shopping with us!";
    /// <summary>BCrypt hash of the owner's recovery code, used to reset a forgotten password.</summary>
    public string RecoveryCodeHash { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.Now;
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

/// <summary>A sale, purchase, return or stock adjustment.</summary>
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
    public decimal PaidAmount { get; set; }
    public PaymentMode PaymentMode { get; set; }
    /// <summary>Rate per unit of weight used for this bill (rate-based pricing).</summary>
    public decimal RateUsed { get; set; }
    public string Notes { get; set; } = "";
    public List<TxnLine> Lines { get; set; } = new();
    public decimal Balance => Total - PaidAmount;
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
    public decimal Discount { get; set; }
    public decimal TaxRate { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal LineTotal { get; set; }
}
