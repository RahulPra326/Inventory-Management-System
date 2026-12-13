using Inventory.Core.Data;
using Inventory.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Core.Services;

public class AuthService
{
    private readonly Database _db;
    public AuthService(Database db) => _db = db;

    public bool HasAnyShop()
    {
        using var db = _db.Create();
        return db.Shops.Any();
    }

    /// <summary>First-run setup: creates the shop, its owner account and the starter template.</summary>
    public Shop CreateShop(Shop shop, string ownerUsername, string ownerFullName, string password, string template)
    {
        ValidatePassword(password);
        if (string.IsNullOrWhiteSpace(shop.Name)) throw new ArgumentException("Shop name is required.");
        if (string.IsNullOrWhiteSpace(ownerUsername)) throw new ArgumentException("Username is required.");

        var t = ShopTemplates.Get(template);
        shop.PricingMode = t.Pricing;
        shop.DefaultTaxRate = t.TaxRate;

        using var db = _db.Create();
        using var tx = db.Database.BeginTransaction();
        db.Shops.Add(shop);
        db.SaveChanges();

        db.Users.Add(new User
        {
            ShopId = shop.Id, Username = ownerUsername.Trim().ToLowerInvariant(), FullName = ownerFullName.Trim(),
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(password), Role = UserRole.Owner
        });
        foreach (var c in t.Categories) db.Categories.Add(new Category { ShopId = shop.Id, Name = c });
        var order = 0;
        foreach (var f in t.Fields)
        {
            f.ShopId = shop.Id;
            f.SortOrder = order++;
            db.CustomFieldDefs.Add(f);
        }
        db.SaveChanges();
        tx.Commit();
        return shop;
    }

    /// <summary>Returns the user and shop when the credentials are right, otherwise null.</summary>
    public (User user, Shop shop)? Login(string username, string password)
    {
        using var db = _db.Create();
        var name = username.Trim().ToLowerInvariant();
        var user = db.Users.AsNoTracking().FirstOrDefault(u => u.Username == name && u.IsActive);
        if (user == null || !BCrypt.Net.BCrypt.Verify(password, user.PasswordHash)) return null;
        var shop = db.Shops.AsNoTracking().First(s => s.Id == user.ShopId);
        return (user, shop);
    }

    public List<User> GetUsers(int shopId)
    {
        using var db = _db.Create();
        return db.Users.AsNoTracking().Where(u => u.ShopId == shopId).OrderBy(u => u.Username).ToList();
    }

    public User CreateUser(int shopId, string username, string fullName, string password, UserRole role)
    {
        ValidatePassword(password);
        var name = username.Trim().ToLowerInvariant();
        if (name.Length == 0) throw new ArgumentException("Username is required.");
        using var db = _db.Create();
        if (db.Users.Any(u => u.ShopId == shopId && u.Username == name))
            throw new InvalidOperationException($"The username '{name}' is already taken.");
        var user = new User
        {
            ShopId = shopId, Username = name, FullName = fullName.Trim(), Role = role,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(password)
        };
        db.Users.Add(user);
        db.SaveChanges();
        return user;
    }

    public void SetPassword(int userId, string newPassword)
    {
        ValidatePassword(newPassword);
        using var db = _db.Create();
        var user = db.Users.Find(userId) ?? throw new InvalidOperationException("User not found.");
        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(newPassword);
        db.SaveChanges();
    }

    public void SetActive(int userId, bool active)
    {
        using var db = _db.Create();
        var user = db.Users.Find(userId) ?? throw new InvalidOperationException("User not found.");
        if (!active && user.Role == UserRole.Owner &&
            db.Users.Count(u => u.ShopId == user.ShopId && u.Role == UserRole.Owner && u.IsActive) <= 1)
            throw new InvalidOperationException("The shop needs at least one active owner.");
        user.IsActive = active;
        db.SaveChanges();
    }

    // ---- Password recovery ----

    /// <summary>Letters and digits that are hard to confuse when written down (no 0/O, 1/I/L).</summary>
    private const string CodeAlphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    public static string NormalizeCode(string code) =>
        new string(code.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    /// <summary>
    /// Creates a new recovery code for the shop, replacing any earlier one, and returns it.
    /// Only its hash is stored, so the plain code must be shown to the owner now.
    /// </summary>
    public string GenerateRecoveryCode(int shopId)
    {
        var chars = Enumerable.Range(0, 12)
            .Select(_ => CodeAlphabet[System.Security.Cryptography.RandomNumberGenerator.GetInt32(CodeAlphabet.Length)])
            .ToArray();
        var code = $"{new string(chars, 0, 4)}-{new string(chars, 4, 4)}-{new string(chars, 8, 4)}";
        using var db = _db.Create();
        var shop = db.Shops.Find(shopId) ?? throw new InvalidOperationException("Shop not found.");
        shop.RecoveryCodeHash = BCrypt.Net.BCrypt.HashPassword(NormalizeCode(code));
        db.SaveChanges();
        return code;
    }

    public bool HasRecoveryCode(int shopId)
    {
        using var db = _db.Create();
        return db.Shops.Where(s => s.Id == shopId).Select(s => s.RecoveryCodeHash).FirstOrDefault() is { Length: > 0 };
    }

    /// <summary>
    /// Sets a new password using the shop's recovery code. The used code stops working and a
    /// new one is returned, which must be shown to the owner.
    /// </summary>
    public string ResetPasswordWithRecoveryCode(string username, string recoveryCode, string newPassword)
    {
        ValidatePassword(newPassword);
        const string failed = "The username or recovery code is not right.";
        var name = username.Trim().ToLowerInvariant();
        var code = NormalizeCode(recoveryCode);
        if (name.Length == 0) throw new InvalidOperationException("Enter your username.");

        using var db = _db.Create();
        var candidates = db.Users.Where(u => u.Username == name).ToList();
        if (candidates.Count > 0 && candidates.All(u => db.Shops.Where(s => s.Id == u.ShopId).Select(s => s.RecoveryCodeHash).First().Length == 0))
            throw new InvalidOperationException(
                "This shop has no recovery code yet, so the password cannot be reset here. " +
                "Ask the owner to reset it in Settings > Users. If the owner's password is lost and there is no real data yet, " +
                "delete inventory.db in %LocalAppData%\\InventoryManagement and set the shop up again.");
        if (code.Length == 0) throw new InvalidOperationException("Enter the recovery code.");
        foreach (var user in candidates)
        {
            var hash = db.Shops.Where(s => s.Id == user.ShopId).Select(s => s.RecoveryCodeHash).First();
            if (hash.Length == 0 || !BCrypt.Net.BCrypt.Verify(code, hash)) continue;
            user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(newPassword);
            user.IsActive = true;
            db.SaveChanges();
            return GenerateRecoveryCode(user.ShopId);
        }
        throw new InvalidOperationException(failed);
    }

    private static void ValidatePassword(string password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < 6)
            throw new ArgumentException("Password must be at least 6 characters.");
    }
}
