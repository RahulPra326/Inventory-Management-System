using System.Text.RegularExpressions;
using Inventory.Core.Data;
using Inventory.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Core.Services;

/// <summary>The rate an item is priced at. Metal is blank for "Other items" (items without a metal).</summary>
/// <param name="CanSave">False when the rate can only be used on the bill: a gold item without a purity must not set a rate for all gold.</param>
public record RateNeed(string Metal, string Purity, decimal Rate, bool CanSave = true)
{
    public bool IsOther => Metal.Length == 0;
    /// <summary>An item with a metal has no price until its rate is known.</summary>
    public bool IsMissing => !IsOther && Rate <= 0;
    public string Label => IsOther ? "Other items" : $"{Metal} {Purity}".Trim();
    /// <summary>Same for every spelling of the same metal and purity.</summary>
    public string Key => RateBook.KeyFor(Metal, Purity);
}

/// <summary>A new rate for one metal and purity (blank metal = "Other items"). 0 clears it.</summary>
public record RateEdit(string Metal, string Purity, decimal Rate);

/// <summary>A rate with who set it and when, for the rates screens.</summary>
public record RateInfo(int Id, string Metal, string Purity, decimal Rate, DateTime? UpdatedAt, string UpdatedBy)
{
    public bool IsOther => Metal.Length == 0;
    public string Label => new RateNeed(Metal, Purity, Rate).Label;
    public bool UpdatedOn(DateTime day) => UpdatedAt?.Date == day.Date;
}

/// <summary>
/// The rates in use on a screen, and the rules for which one an item gets: its own metal and purity, else that metal's row
/// without a purity, else none. One purity's rate is never used for another, and never another metal's.
/// </summary>
public class RateBook
{
    private readonly List<MetalRate> _rows;
    private readonly Dictionary<string, RateNeed> _extra = new();
    private readonly Dictionary<string, decimal> _original;
    private readonly decimal _originalOther;

    /// <summary>Rate for weight-priced items that have no metal.</summary>
    public decimal Other { get; private set; }

    public RateBook(IEnumerable<MetalRate> rows, decimal other)
    {
        _rows = rows.Select(r => new MetalRate { Metal = r.Metal, Purity = r.Purity, Rate = r.Rate }).ToList();
        _original = _rows.GroupBy(r => KeyFor(r.Metal, r.Purity)).ToDictionary(g => g.Key, g => g.First().Rate);
        Other = _originalOther = other;
    }

    private static string Squash(string? s) => Regex.Replace(s ?? "", @"\s+", "").ToUpperInvariant();

    /// <summary>"22 K", "22k" and "22 kt" are all 22K; "925 Silver" on a silver item is 925.</summary>
    private static string PurityKey(string? metal, string? purity)
    {
        var p = Squash(purity);
        var m = Squash(metal);
        if (m.Length > 0) p = p.Replace(m, "");
        return Regex.Replace(p, @"^(\d+(?:\.\d+)?)(?:KARAT|CARAT|KT|CT|K)$", "$1K");
    }

    public static string KeyFor(string? metal, string? purity) => Squash(metal) is { Length: > 0 } m ? $"{m}|{PurityKey(metal, purity)}" : "";

    public RateNeed Find(string? metal, string? purity)
    {
        var key = KeyFor(metal, purity);
        if (key.Length == 0) return new RateNeed("", "", Other);
        var anyPurity = KeyFor(metal, "");
        var row = _rows.FirstOrDefault(r => KeyFor(r.Metal, r.Purity) == key) ?? _rows.FirstOrDefault(r => KeyFor(r.Metal, r.Purity) == anyPurity);
        if (row != null) return new RateNeed(row.Metal, row.Purity, row.Rate);
        if (_extra.TryGetValue(key, out var extra)) return extra;
        var canSave = key != anyPurity || _rows.All(r => Squash(r.Metal) != Squash(metal));
        return new RateNeed(metal!.Trim(), key == anyPurity ? "" : purity!.Trim(), 0, canSave);
    }

    /// <summary>The rate this product is priced at, or null when it is not priced by weight.</summary>
    public RateNeed? For(Product product, PricingMode mode) =>
        mode == PricingMode.RateBased && PricingService.GetRoleValue(product, CustomFieldRole.PricingWeight) > 0
            ? Find(PricingService.GetRoleText(product, CustomFieldRole.Metal), PricingService.GetRoleText(product, CustomFieldRole.Purity))
            : null;

    /// <summary>Changes a rate in this book only; Changes says what has to be saved.</summary>
    public void Set(RateNeed need, decimal rate)
    {
        if (need.IsOther) Other = rate;
        else if (_rows.FirstOrDefault(r => KeyFor(r.Metal, r.Purity) == need.Key) is { } row) row.Rate = rate;
        else _extra[need.Key] = need with { Rate = rate };
    }

    /// <summary>Rates that differ from the saved ones.</summary>
    public List<RateEdit> Changes()
    {
        var list = _rows.Where(r => r.Rate != _original[KeyFor(r.Metal, r.Purity)]).Select(r => new RateEdit(r.Metal, r.Purity, r.Rate)).ToList();
        list.AddRange(_extra.Values.Where(e => e is { CanSave: true, Rate: > 0 }).Select(e => new RateEdit(e.Metal, e.Purity, e.Rate)));
        if (Other != _originalOther) list.Add(new RateEdit("", "", Other));
        return list;
    }
}

/// <summary>Today's rates per gram by metal and purity. Any signed-in user may change them; every change is kept.</summary>
public class RateService
{
    private readonly Database _db;
    public RateService(Database db) => _db = db;

    private static readonly (string metal, string purity)[] DefaultRows =
        { ("Gold", "24K"), ("Gold", "22K"), ("Gold", "20K"), ("Gold", "18K"), ("Gold", "14K"), ("Silver", "") };

    /// <summary>Gives a shop that prices by weight and has a Metal field its first rows, without rates. Does nothing when it has rows.</summary>
    internal static void AddDefaultRows(AppDbContext db, Shop shop)
    {
        if (shop.PricingMode != PricingMode.RateBased || db.MetalRates.Any(r => r.ShopId == shop.Id) ||
            !db.CustomFieldDefs.Any(f => f.ShopId == shop.Id && f.Role == CustomFieldRole.Metal)) return;
        var order = 0;
        foreach (var (metal, purity) in DefaultRows)
            db.MetalRates.Add(new MetalRate { ShopId = shop.Id, Metal = metal, Purity = purity, SortOrder = order++ });
    }

    public RateBook GetBook(int shopId)
    {
        using var db = _db.Create();
        return new RateBook(Rows(db, shopId), db.Shops.Where(s => s.Id == shopId).Select(s => s.CurrentRate).First());
    }

    private static List<MetalRate> Rows(AppDbContext db, int shopId) =>
        db.MetalRates.Where(r => r.ShopId == shopId).OrderBy(r => r.SortOrder).ThenBy(r => r.Id).ToList();

    /// <summary>Every rate with who last changed it; "Other items" comes last.</summary>
    public List<RateInfo> List(int shopId)
    {
        using var db = _db.Create();
        var users = db.Users.Where(u => u.ShopId == shopId).ToDictionary(u => u.Id, u => u.FullName.Length > 0 ? u.FullName : u.Username);
        string Name(int? id) => id != null && users.TryGetValue(id.Value, out var n) ? n : "";
        var list = Rows(db, shopId).Select(r => new RateInfo(r.Id, r.Metal, r.Purity, r.Rate, r.UpdatedAt, Name(r.UserId))).ToList();
        var last = db.RateChanges.Where(c => c.ShopId == shopId && c.Metal == "").OrderByDescending(c => c.Id).FirstOrDefault();
        list.Add(new RateInfo(0, "", "", db.Shops.Where(s => s.Id == shopId).Select(s => s.CurrentRate).First(), last?.ChangedAt, Name(last?.UserId)));
        return list;
    }

    public List<RateChange> History(int shopId)
    {
        using var db = _db.Create();
        return db.RateChanges.AsNoTracking().Where(c => c.ShopId == shopId).OrderByDescending(c => c.Id).ToList();
    }

    /// <summary>More than 20% away from the last rate is probably a typing slip, so the user is asked first.</summary>
    public static bool IsUnusualChange(decimal oldRate, decimal newRate) =>
        oldRate > 0 && newRate > 0 && Math.Abs(newRate - oldRate) > oldRate * 0.2m;

    /// <summary>Saves the rates that really changed and writes each change to the history. Returns how many changed.</summary>
    public int Save(int shopId, int userId, IEnumerable<RateEdit> edits)
    {
        var list = edits.ToList();
        if (list.Any(e => e.Rate < 0)) throw new ArgumentException("Rates cannot be negative.");
        using var db = _db.Create();
        using var tx = db.Database.BeginTransaction();
        var rows = Rows(db, shopId);
        var now = DateTime.Now;
        var changed = 0;
        foreach (var e in list)
        {
            decimal old;
            string metal = "", purity = "";
            var key = RateBook.KeyFor(e.Metal, e.Purity);
            if (key.Length == 0)
            {
                var shop = db.Shops.First(s => s.Id == shopId);
                old = shop.CurrentRate;
                shop.CurrentRate = e.Rate;
            }
            else
            {
                var row = rows.FirstOrDefault(r => RateBook.KeyFor(r.Metal, r.Purity) == key);
                if (row == null) rows.Add(row = NewRow(db, shopId, rows, e.Metal, e.Purity));
                (old, metal, purity) = (row.Rate, row.Metal, row.Purity);
                if (old != e.Rate) (row.Rate, row.UpdatedAt, row.UserId) = (e.Rate, now, userId);
            }
            if (old == e.Rate) continue;
            changed++;
            db.RateChanges.Add(new RateChange { ShopId = shopId, UserId = userId, ChangedAt = now, Metal = metal, Purity = purity, OldRate = old, NewRate = e.Rate });
        }
        db.SaveChanges();
        tx.Commit();
        return changed;
    }

    private static MetalRate NewRow(AppDbContext db, int shopId, List<MetalRate> rows, string metal, string purity)
    {
        var row = new MetalRate
        {
            ShopId = shopId, Metal = metal.Trim(), Purity = purity.Trim(), SortOrder = rows.Count == 0 ? 0 : rows.Max(r => r.SortOrder) + 1
        };
        db.MetalRates.Add(row);
        return row;
    }

    /// <summary>Adds a metal and purity to the list. A blank purity covers all purities of that metal that have no row of their own.</summary>
    public void AddRow(int shopId, string metal, string purity)
    {
        if (string.IsNullOrWhiteSpace(metal)) throw new ArgumentException("Choose or type a metal.");
        using var db = _db.Create();
        var rows = Rows(db, shopId);
        if (rows.Any(r => RateBook.KeyFor(r.Metal, r.Purity) == RateBook.KeyFor(metal, purity)))
            throw new InvalidOperationException($"{new RateNeed(metal.Trim(), purity.Trim(), 0).Label} is already in the list.");
        NewRow(db, shopId, rows, metal, purity);
        db.SaveChanges();
    }

    /// <summary>Removes a row. Bills keep the rates they were made with, and the history stays.</summary>
    public void RemoveRow(int shopId, int id)
    {
        using var db = _db.Create();
        db.MetalRates.Where(r => r.ShopId == shopId && r.Id == id).ExecuteDelete();
    }

    /// <summary>The user has seen the note about rates being split by metal.</summary>
    public void DismissNotice(int shopId)
    {
        using var db = _db.Create();
        db.Shops.Where(s => s.Id == shopId).ExecuteUpdate(s => s.SetProperty(x => x.RatesNoticePending, false));
    }
}
