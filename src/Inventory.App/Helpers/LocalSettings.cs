using System.IO;
using System.Text.Json;

namespace Inventory.App.Helpers;

/// <summary>
/// Choices remembered on this computer only (not in the shop database): the colour theme and,
/// when "Remember me" is ticked, the last username, and where daily backups go. Passwords are never stored here.
/// </summary>
public class LocalSettings
{
    public string? Theme { get; set; }
    public string? RememberedUsername { get; set; }
    public int? RememberedShopId { get; set; }
    /// <summary>Folder chosen for daily backups; null = the default one. Kept here so that restoring a backup cannot change it.</summary>
    public string? BackupFolder { get; set; }
    public DateTime? LastBackupAt { get; set; }
    public string? LastBackupFile { get; set; }
    public DateTime? LastBackupFailureAt { get; set; }
    public string? LastBackupFailure { get; set; }

    private static string FilePath => Path.Combine(
        Path.GetDirectoryName(Path.GetFullPath(Inventory.Core.Data.Database.DefaultPath))!, "settings.json");

    public static LocalSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<LocalSettings>(File.ReadAllText(FilePath)) ?? new LocalSettings();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // A damaged settings file just means the defaults.
        }
        return new LocalSettings();
    }

    /// <summary>Loads the file, applies the change and saves it. A failed save is ignored: the choice still applies for this session.</summary>
    public static void Update(Action<LocalSettings> change)
    {
        var settings = Load();
        change(settings);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(settings));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
