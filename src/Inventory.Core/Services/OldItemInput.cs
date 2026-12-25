using Inventory.Core.Models;

namespace Inventory.Core.Services;

/// <summary>
/// An old item being entered. Value = net weight × rate, less the deduction. It can also be typed: a typed value is kept
/// until a weight, the rate or the deduction is changed and there is both a net weight and a rate to work it out from.
/// </summary>
public class OldItemInput
{
    private decimal _gross, _less, _rate, _deduction, _value;

    public string Description { get; set; } = "";
    public string Metal { get; set; } = "";
    public string Purity { get; set; } = "";
    public decimal GrossWeight { get => _gross; set => Change(ref _gross, value); }
    /// <summary>Weight of stones, dirt and so on that is not metal.</summary>
    public decimal LessWeight { get => _less; set => Change(ref _less, value); }
    public decimal NetWeight => GrossWeight - LessWeight;
    /// <summary>Buying rate per gram. It is entered for each item and is not the shop's selling rate.</summary>
    public decimal Rate { get => _rate; set => Change(ref _rate, value); }
    /// <summary>Percent taken off for melting or wastage.</summary>
    public decimal DeductionPercent { get => _deduction; set => Change(ref _deduction, value); }

    /// <summary>What the shop gives for the item. Setting it means the value was typed.</summary>
    public decimal Value
    {
        get => _value;
        set { _value = Round(value); IsValueTyped = true; }
    }
    public bool IsValueTyped { get; private set; }

    /// <summary>"Gold 22K", for lists.</summary>
    public string MetalText => $"{Metal} {Purity}".Trim();

    public static decimal Calculate(decimal netWeight, decimal rate, decimal deductionPercent) =>
        Round(netWeight * rate * (1 - deductionPercent / 100m));

    private static decimal Round(decimal d) => Math.Round(d, 2, MidpointRounding.AwayFromZero);

    private void Change(ref decimal field, decimal value)
    {
        if (field == value) return;
        field = value;
        if (NetWeight > 0 && Rate > 0)
        {
            _value = Calculate(NetWeight, Rate, DeductionPercent);
            IsValueTyped = false;
        }
        else if (!IsValueTyped) _value = 0;
    }

    public OldItemInput Copy() => (OldItemInput)MemberwiseClone();

    public void Validate()
    {
        if (GrossWeight < 0 || LessWeight < 0) throw new ArgumentException("Old item weights cannot be negative.");
        if (LessWeight > GrossWeight) throw new ArgumentException("The less weight cannot be more than the gross weight.");
        if (Rate < 0) throw new ArgumentException("The old item rate cannot be negative.");
        if (DeductionPercent is < 0 or > 100) throw new ArgumentException("The deduction must be between 0 and 100%.");
        if (Value < 0) throw new ArgumentException("The old item value cannot be negative.");
    }

    internal OldItem ToEntity() => new()
    {
        Description = Description.Trim(), Metal = Metal.Trim(), Purity = Purity.Trim(), GrossWeight = GrossWeight,
        LessWeight = LessWeight, Rate = Rate, DeductionPercent = DeductionPercent, Value = Value
    };
}
