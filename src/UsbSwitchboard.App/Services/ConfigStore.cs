using System.IO;
using System.Text.Json;

namespace UsbSwitchboard.App.Services;

public sealed class DeviceNameEntry
{
    public string IdentityKey { get; set; } = "";
    public string CustomName { get; set; } = "";
    public string? LastKnownWindowsName { get; set; }
    public string? Vid { get; set; }
    public string? Pid { get; set; }
    public string? Serial { get; set; }
}

public sealed class ProfileEntry
{
    public string Name { get; set; } = "";
    public Dictionary<string, bool> DeviceEnabled { get; set; } = new();
}

public sealed class HiddenDeviceEntry
{
    public string IdentityKey { get; set; } = "";
    public DateTime HiddenAt { get; set; } = DateTime.Now;
}

public sealed class AppConfig
{
    public bool ShowStaleDevices { get; set; }
    public bool ShowHiddenDevices { get; set; }
    public bool ConfirmBeforeDisable { get; set; } = true;
    public List<DeviceNameEntry> CustomNames { get; set; } = new();
    public List<ProfileEntry> Profiles { get; set; } = new();
    public List<HiddenDeviceEntry> HiddenDevices { get; set; } = new();
    public List<string> DeviceOrder { get; set; } = new(); // IdentityKeys in user-preferred order
}

public sealed class ConfigStore
{
    private readonly string _path;
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public AppConfig Config { get; private set; } = new();

    public ConfigStore()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "UsbSwitchboard");
        Directory.CreateDirectory(dir);
        _path = Path.Combine(dir, "config.json");
        Load();
    }

    public void Load()
    {
        try
        {
            if (File.Exists(_path))
                Config = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(_path)) ?? new();
        }
        catch (Exception ex)
        {
            AppLogger.Error("Failed to load config, backing up corrupt file and starting fresh.", ex);
            try
            {
                if (File.Exists(_path))
                    File.Copy(_path, _path + ".bak", overwrite: true);
            }
            catch { /* best-effort backup */ }
            Config = new();
        }
    }

    public void Save()
    {
        try
        {
            string tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Config, JsonOpts));
            File.Move(tmp, _path, overwrite: true);
        }
        catch (Exception ex)
        {
            AppLogger.Error("Failed to save config.", ex);
        }
    }

    public string? GetCustomName(string identityKey)
        => Config.CustomNames.FirstOrDefault(n => n.IdentityKey == identityKey)?.CustomName;

    public void SetCustomName(string identityKey, string? name, Core.Models.DeviceIdentity identity, string? windowsName)
    {
        var existing = Config.CustomNames.FirstOrDefault(n => n.IdentityKey == identityKey);
        if (string.IsNullOrEmpty(name))
        {
            if (existing != null) Config.CustomNames.Remove(existing);
        }
        else if (existing != null)
        {
            existing.CustomName = name;
            existing.LastKnownWindowsName = windowsName;
        }
        else
        {
            Config.CustomNames.Add(new DeviceNameEntry
            {
                IdentityKey = identityKey,
                CustomName = name,
                Vid = identity.Vid,
                Pid = identity.Pid,
                Serial = identity.Serial,
                LastKnownWindowsName = windowsName
            });
        }
        Save();
    }

    public bool IsHidden(string identityKey)
        => Config.HiddenDevices.Any(h => h.IdentityKey == identityKey);

    public void SetHidden(string identityKey, bool hidden)
    {
        var existing = Config.HiddenDevices.FirstOrDefault(h => h.IdentityKey == identityKey);
        if (hidden && existing == null)
            Config.HiddenDevices.Add(new HiddenDeviceEntry { IdentityKey = identityKey });
        else if (!hidden && existing != null)
            Config.HiddenDevices.Remove(existing);
        Save();
    }

    /// <summary>
    /// Updates the saved order by swapping <paramref name="keyA"/> and <paramref name="keyB"/>
    /// while preserving the positions of all hidden or disconnected devices not in <paramref name="visibleKeysInOrder"/>.
    /// </summary>
    public void SwapDeviceOrder(IReadOnlyList<string> visibleKeysInOrder, string keyA, string keyB)
    {
        Config.DeviceOrder = MergeSwappedOrder(Config.DeviceOrder, visibleKeysInOrder, keyA, keyB);
        Save();
    }

    internal static List<string> MergeSwappedOrder(
        IReadOnlyList<string> existingOrder,
        IReadOnlyList<string> visibleKeysInOrder,
        string keyA,
        string keyB)
    {
        var result = existingOrder.ToList();

        // Seed any visible keys not yet recorded so relative ordering is preserved
        foreach (var key in visibleKeysInOrder)
        {
            if (!result.Contains(key))
                result.Add(key);
        }

        int idxA = result.IndexOf(keyA);
        int idxB = result.IndexOf(keyB);
        if (idxA >= 0 && idxB >= 0 && idxA != idxB)
        {
            (result[idxA], result[idxB]) = (result[idxB], result[idxA]);
        }

        return result;
    }
}
