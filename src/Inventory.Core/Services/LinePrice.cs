namespace Inventory.Core.Services;

/// <summary>
/// The price of one bill line. For an item priced by weight, Rate = metal value + making charge, and the making
/// charge can be entered as a percent, as an amount, or by typing the rate; the other figures follow.
/// </summary>
public class LinePrice
{
    private enum MakingSource { Product, TypedPercent, TypedAmount }

    private MakingSource _source;
    private decimal _percent;

    public decimal Weight { get; private set; }
    public decimal MetalValue { get; private set; }
    public decimal Making { get; private set; }
    public decimal Rate { get; private set; }
    public decimal MakingPercent => HasWeight ? _percent : 0;
    public bool HasWeight => Weight > 0;
    /// <summary>The item is priced by weight but its metal has no rate yet, and no price was typed either: it cannot be sold like this.</summary>
    public bool NeedsPrice => _rateMissing && Rate <= 0;
    private bool _rateMissing;

    /// <summary>The rate for this item is not known. It gets no price at all, rather than a fixed one that may be out of date.</summary>
    public void SetRateMissing()
    {
        Reprice(null);
        Rate = 0;
        _rateMissing = true;
    }

    /// <summary>
    /// Applies a new weight and metal value. A percent typed on the bill is worked out again on the new metal value,
    /// a typed amount stays as it is, and otherwise the product's own making charge is used.
    /// Null means the item is not priced by weight (or there is no rate yet); Rate is then left alone.
    /// </summary>
    public void Reprice(PriceBreakdown? b)
    {
        if (b == null)
        {
            Weight = MetalValue = Making = 0;
            if (_source == MakingSource.TypedAmount) _source = MakingSource.Product;
            return;
        }
        _rateMissing = false;
        Weight = b.Weight;
        MetalValue = b.MetalValue;
        switch (_source)
        {
            case MakingSource.TypedPercent:
                Making = AmountFromPercent();
                break;
            case MakingSource.TypedAmount:
                _percent = PricingService.MakingPercent(Making, MetalValue);
                break;
            default:
                Making = b.Making;
                _percent = b.MakingPercent;
                break;
        }
        Rate = MetalValue + Making;
    }

    /// <summary>Making charge typed as a percent of the metal value. Ignored for items not priced by weight.</summary>
    public void SetPercent(decimal percent)
    {
        if (!HasWeight) return;
        _source = MakingSource.TypedPercent;
        _percent = Math.Max(0, percent);
        Making = AmountFromPercent();
        Rate = MetalValue + Making;
    }

    /// <summary>Making charge typed as an amount. Ignored for items not priced by weight.</summary>
    public void SetMaking(decimal amount)
    {
        if (!HasWeight) return;
        SetTypedAmount(amount);
        Rate = MetalValue + Making;
    }

    /// <summary>Rate typed on the bill. For an item priced by weight the metal value stays and the making charge changes.</summary>
    public void SetRate(decimal rate)
    {
        Rate = rate;
        if (HasWeight) SetTypedAmount(rate - MetalValue);
    }

    private void SetTypedAmount(decimal amount)
    {
        _source = MakingSource.TypedAmount;
        Making = Math.Max(0, amount);
        _percent = PricingService.MakingPercent(Making, MetalValue);
    }

    private decimal AmountFromPercent() =>
        PricingService.MakingAmount(Models.MakingChargeType.Percent, _percent, Weight, MetalValue);
}
