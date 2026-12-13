using Inventory.Core.Models;

namespace Inventory.Core.Services;

/// <summary>The signed-in user and their shop.</summary>
public class AppSession
{
    public Shop? Shop { get; set; }
    public User? User { get; set; }

    public int ShopId => Shop?.Id ?? throw new InvalidOperationException("No shop is signed in.");
    public int UserId => User?.Id ?? throw new InvalidOperationException("No user is signed in.");
    public bool IsOwner => User?.Role == UserRole.Owner;
}
