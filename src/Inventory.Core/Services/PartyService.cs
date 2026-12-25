using Inventory.Core.Data;
using Inventory.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Core.Services;

public class PartyService
{
    private readonly Database _db;
    public PartyService(Database db) => _db = db;

    public List<Party> List(int shopId, PartyType? type = null, string? search = null)
    {
        using var db = _db.Create();
        var q = db.Parties.AsNoTracking().Where(p => p.ShopId == shopId);
        if (type != null) q = q.Where(p => p.Type == type);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            q = q.Where(p => p.Name.ToLower().Contains(s) || p.Phone.Contains(s));
        }
        return q.OrderBy(p => p.Name).ToList();
    }

    public Party Save(Party party)
    {
        party.Name = party.Name.Trim();
        if (party.Name.Length == 0) throw new ArgumentException("Name is required.");
        using var db = _db.Create();
        if (party.Id == 0) db.Parties.Add(party); else db.Parties.Update(party);
        db.SaveChanges();
        return party;
    }

    public void Delete(int partyId)
    {
        using var db = _db.Create();
        if (db.Txns.Any(t => t.PartyId == partyId) || db.Payments.Any(p => p.PartyId == partyId))
            throw new InvalidOperationException("This contact has bills and cannot be deleted.");
        db.Parties.Where(p => p.Id == partyId).ExecuteDelete();
    }
}
