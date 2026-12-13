using Inventory.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Core.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<Shop> Shops => Set<Shop>();
    public DbSet<User> Users => Set<User>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<CustomFieldDef> CustomFieldDefs => Set<CustomFieldDef>();
    public DbSet<ProductFieldValue> ProductFieldValues => Set<ProductFieldValue>();
    public DbSet<Party> Parties => Set<Party>();
    public DbSet<Txn> Txns => Set<Txn>();
    public DbSet<TxnLine> TxnLines => Set<TxnLine>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<User>().HasIndex(u => new { u.ShopId, u.Username }).IsUnique();
        b.Entity<Product>().HasIndex(p => new { p.ShopId, p.Sku }).IsUnique();
        b.Entity<Product>().HasIndex(p => new { p.ShopId, p.Name });
        b.Entity<Txn>().HasIndex(t => new { t.ShopId, t.Number }).IsUnique();
        b.Entity<Txn>().HasIndex(t => new { t.ShopId, t.Date });
        b.Entity<ProductFieldValue>().HasIndex(v => new { v.ProductId, v.FieldDefId }).IsUnique();

        b.Entity<Product>().HasMany(p => p.FieldValues).WithOne().HasForeignKey(v => v.ProductId)
            .OnDelete(DeleteBehavior.Cascade);
        b.Entity<Txn>().HasMany(t => t.Lines).WithOne().HasForeignKey(l => l.TxnId)
            .OnDelete(DeleteBehavior.Cascade);
        b.Entity<TxnLine>().HasOne(l => l.Product).WithMany().HasForeignKey(l => l.ProductId)
            .OnDelete(DeleteBehavior.Restrict);
        b.Entity<Category>().HasOne(c => c.Parent).WithMany().HasForeignKey(c => c.ParentId)
            .OnDelete(DeleteBehavior.Restrict);

        // SQLite has no native decimal type: store as TEXT to keep exact money values.
        foreach (var entity in b.Model.GetEntityTypes())
            foreach (var prop in entity.GetProperties().Where(p => p.ClrType == typeof(decimal)))
                prop.SetColumnType("TEXT");
    }
}
