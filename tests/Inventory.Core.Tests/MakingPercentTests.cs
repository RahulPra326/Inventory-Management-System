using Inventory.Core.Models;
using Inventory.Core.Services;

namespace Inventory.Core.Tests;

/// <summary>Making charge entered as a percent on the bill.</summary>
public class MakingPercentTests
{
    private static Product Chain(MakingChargeType type, decimal value, string weight = "7.06") => new()
    {
        Name = "Chain", SalePrice = 500, MakingType = type, MakingValue = value,
        FieldValues = { new() { FieldDef = new CustomFieldDef { Role = CustomFieldRole.PricingWeight }, Value = weight } }
    };

    private static PriceBreakdown At(Product p, decimal rate) => PricingService.GetBreakdown(p, PricingMode.RateBased, rate)!;

    private static LinePrice Line(Product p, decimal rate)
    {
        var line = new LinePrice();
        line.Reprice(At(p, rate));
        return line;
    }

    [Fact]
    public void Typed_percent_sets_the_amount_and_rate()
    {
        var line = Line(Chain(MakingChargeType.None, 0), 151.50m);
        Assert.Equal(1069.59m, line.MetalValue);
        line.SetPercent(2);
        Assert.Equal(21.39m, line.Making);
        Assert.Equal(1090.98m, line.Rate);
        Assert.Equal(2m, line.MakingPercent);

        line.SetPercent(-5);
        Assert.Equal((0m, 0m, 1069.59m), (line.MakingPercent, line.Making, line.Rate));
    }

    [Fact]
    public void Typed_amount_or_rate_sets_the_percent()
    {
        var line = Line(Chain(MakingChargeType.None, 0, "10"), 100);
        line.SetMaking(125);
        Assert.Equal((12.5m, 1125m), (line.MakingPercent, line.Rate));
        line.SetRate(1200);
        Assert.Equal((20m, 200m, 1200m), (line.MakingPercent, line.Making, line.Rate));
        line.SetRate(900); // below the metal value: the typed rate stays, with no making charge
        Assert.Equal((0m, 0m, 900m), (line.MakingPercent, line.Making, line.Rate));
    }

    [Fact]
    public void Typed_percent_is_kept_when_the_rate_changes()
    {
        var p = Chain(MakingChargeType.PerGram, 5, "10");
        var line = Line(p, 100);
        line.SetPercent(3);
        line.Reprice(At(p, 200));
        Assert.Equal((3m, 60m, 2060m), (line.MakingPercent, line.Making, line.Rate));

        line.Reprice(null); // rate cleared, then entered again
        Assert.Equal(0m, line.MakingPercent);
        line.Reprice(At(p, 300));
        Assert.Equal((3m, 90m), (line.MakingPercent, line.Making));
    }

    [Fact]
    public void Typed_amount_is_kept_when_the_rate_changes()
    {
        var p = Chain(MakingChargeType.Percent, 12, "10");
        var line = Line(p, 100);
        line.SetMaking(50);
        line.Reprice(At(p, 200));
        Assert.Equal((2.5m, 50m, 2050m), (line.MakingPercent, line.Making, line.Rate));
    }

    [Theory]
    [InlineData(MakingChargeType.PerGram, 5, 50, 5)]
    [InlineData(MakingChargeType.Fixed, 33.33, 33.33, 3.33)]
    [InlineData(MakingChargeType.Percent, 12.5, 125, 12.5)]
    [InlineData(MakingChargeType.None, 0, 0, 0)]
    public void Saved_making_charges_give_the_same_amount_with_the_percent_shown(MakingChargeType type, double value, double making, double percent)
    {
        var line = Line(Chain(type, (decimal)value, "10"), 100);
        Assert.Equal((decimal)making, line.Making);
        Assert.Equal((decimal)percent, line.MakingPercent);
        Assert.Equal(1000m + (decimal)making, line.Rate);
    }

    [Fact]
    public void Items_without_weight_have_no_percent()
    {
        var line = new LinePrice();
        line.SetRate(500);
        line.Reprice(null);
        line.SetPercent(10);
        line.SetMaking(10);
        Assert.Equal((0m, 0m, 500m), (line.MakingPercent, line.Making, line.Rate));
    }

    [Fact]
    public void Percent_is_saved_on_the_bill_line_and_cannot_be_negative()
    {
        using var t = new TestDb(ShopTemplates.General);
        var p = new ProductService(t.Db).Save(new Product { ShopId = t.Shop.Id, Name = "Chain" }, new Dictionary<int, string>());
        var ts = new TxnService(t.Db);
        ts.Save(t.Shop.Id, t.Owner.Id, new TxnInput { Type = TxnType.Purchase, Lines = { new() { ProductId = p.Id, Qty = 2, Rate = 1 } } });
        TxnInput Sale(decimal percent) => new()
        {
            Type = TxnType.Sale,
            Lines = { new() { ProductId = p.Id, Qty = 1, Rate = 1090.98m, Weight = 7.06m, MakingCharge = 21.39m, MakingPercent = percent } }
        };
        var line = ts.Get(ts.Save(t.Shop.Id, t.Owner.Id, Sale(2)).Id)!.Lines.Single();
        Assert.Equal((2m, 21.39m, 1090.98m), (line.MakingPercent, line.MakingCharge, line.LineTotal));
        Assert.Throws<ArgumentException>(() => ts.Save(t.Shop.Id, t.Owner.Id, Sale(-1)));
    }

    [Fact]
    public void Editing_a_product_keeps_its_saved_making_charge()
    {
        using var t = new TestDb(ShopTemplates.General);
        var ps = new ProductService(t.Db);
        var id = ps.Save(new Product { ShopId = t.Shop.Id, Name = "Chain", MakingType = MakingChargeType.PerGram, MakingValue = 450 },
            new Dictionary<int, string>()).Id;
        var loaded = ps.Get(id)!;
        // The edit form no longer shows the making charge and passes back what the product had.
        ps.Save(new Product { Id = id, ShopId = t.Shop.Id, Name = "Chain, long", Sku = loaded.Sku, MakingType = loaded.MakingType, MakingValue = loaded.MakingValue },
            new Dictionary<int, string>());
        var saved = ps.Get(id)!;
        Assert.Equal(("Chain, long", MakingChargeType.PerGram, 450m), (saved.Name, saved.MakingType, saved.MakingValue));
    }
}
