using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Inventory.Core.Models;
using Inventory.Core.Services;

namespace Inventory.App.ViewModels;

/// <summary>One rate in the list, as typed.</summary>
public partial class RateRowViewModel : ObservableObject
{
    public RateInfo Info { get; }
    public string Label => Info.IsOther ? "Other items" : Info.Label;
    [ObservableProperty] private string _text;
    /// <summary>Not entered, or last changed on an earlier day.</summary>
    public bool IsStale { get; }
    public string Updated { get; }
    public bool CanRemove { get; }

    public RateRowViewModel(RateInfo info, bool highlight, bool canRemove)
    {
        Info = info;
        CanRemove = canRemove && !info.IsOther;
        _text = info.Rate == 0 ? "" : info.Rate.ToString("0.00", CultureInfo.CurrentCulture);
        IsStale = highlight && !(info.Rate > 0 && info.UpdatedOn(DateTime.Today));
        Updated = info.Rate == 0 ? "Not entered"
            : info.UpdatedAt is not { } at ? "Not updated today"
            : $"{info.UpdatedBy}, {(at.Date == DateTime.Today ? "today" : at.ToString("d MMM"))} {at:HH:mm}";
    }
}

/// <summary>Today's rates by metal and purity, on the dashboard and in Settings. Any signed-in user may change the rates.</summary>
public partial class RatesViewModel : ObservableObject
{
    private static int ShopId => AppServices.Session.ShopId;

    [ObservableProperty] private List<RateRowViewModel> _rows = new();
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasNotice))] private string _notice = "";
    [ObservableProperty] private string _newMetal = "";
    [ObservableProperty] private string _newPurity = "";
    public bool HasNotice => Notice.Length > 0;
    /// <summary>Adding and removing rows is for the owner, in Settings.</summary>
    public bool CanEditRows { get; }
    public IReadOnlyList<string> Metals { get; } = FieldChoices.Metals();
    public IReadOnlyList<string> Purities { get; } = FieldChoices.Purities();

    public RatesViewModel(bool canEditRows)
    {
        CanEditRows = canEditRows;
        Load();
    }

    private void Load()
    {
        var rates = AppServices.Rates.List(ShopId);
        // Shops that name the metal on each item rarely use the "Other items" rate, so it is not chased every day.
        var hasMetals = rates.Any(r => !r.IsOther);
        Rows = rates.Select(r => new RateRowViewModel(r, highlight: !r.IsOther || !hasMetals, CanEditRows)).ToList();
        var shop = AppServices.Session.Shop!;
        Notice = !shop.RatesNoticePending ? ""
            : "Each metal and purity now has its own rate. Please enter today's rates below; items without a rate cannot be sold by weight."
              + (shop.CurrentRate > 0 ? $" The single rate used before was {Helpers.Format.Money(shop.CurrentRate)} per gram; it now applies only to items that have no metal." : "");
    }

    [RelayCommand]
    private void Save()
    {
        var edits = new List<RateEdit>();
        var unusual = new List<string>();
        foreach (var row in Rows)
        {
            var rate = 0m;
            if (row.Text.Trim().Length > 0 &&
                (!decimal.TryParse(row.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out rate) || rate < 0))
            {
                Ui.Error($"The rate for {row.Label} must be a number of 0 or more.");
                return;
            }
            if (rate == row.Info.Rate) continue;
            if (RateService.IsUnusualChange(row.Info.Rate, rate))
                unusual.Add($"{row.Label}: {Helpers.Format.Money(row.Info.Rate)} to {Helpers.Format.Money(rate)}");
            edits.Add(new RateEdit(row.Info.Metal, row.Info.Purity, rate));
        }
        if (edits.Count == 0) { Ui.Info("No rate was changed."); return; }
        if (unusual.Count > 0 && !Ui.Confirm($"This is a change of more than 20%:\n\n{string.Join("\n", unusual)}\n\nIs it right?")) return;
        if (!Ui.Try(() => AppServices.Rates.Save(ShopId, AppServices.Session.UserId, edits))) return;
        AppServices.Rates.DismissNotice(ShopId);
        AppServices.RefreshShop();
        Load();
    }

    [RelayCommand]
    private void DismissNotice()
    {
        AppServices.Rates.DismissNotice(ShopId);
        AppServices.RefreshShop();
        Notice = "";
    }

    [RelayCommand]
    private void AddRow()
    {
        if (!Ui.Try(() => AppServices.Rates.AddRow(ShopId, NewMetal, NewPurity))) return;
        NewMetal = NewPurity = "";
        Load();
    }

    [RelayCommand]
    private void RemoveRow(RateRowViewModel? row)
    {
        if (row == null || !Ui.Confirm($"Remove {row.Label} from the rates? Bills already made do not change.")) return;
        AppServices.Rates.RemoveRow(ShopId, row.Info.Id);
        Load();
    }
}

/// <summary>Metals and purities to choose from: the shop's own choices for those product fields, or common ones when it has none.</summary>
public static class FieldChoices
{
    public static IReadOnlyList<string> Metals() => For(CustomFieldRole.Metal, "Gold", "Silver", "Platinum");
    public static IReadOnlyList<string> Purities() => For(CustomFieldRole.Purity, "24K", "22K", "20K", "18K", "14K", "925 Silver");

    private static IReadOnlyList<string> For(CustomFieldRole role, params string[] common)
    {
        var own = AppServices.Shops.GetFields(AppServices.Session.ShopId).FirstOrDefault(f => f.Role == role)?.OptionList;
        return own is { Count: > 0 } ? own : common;
    }
}
