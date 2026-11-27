using System;
using System.IO;
using System.Text.Json;

namespace BluetoothReceiver;

public sealed class Preferences
{
    public string? PhoneId { get; set; }
    public string? OutputId { get; set; }
    public string? OutputName { get; set; }
    public bool LockOutput { get; set; }
    public bool TrayTipShown { get; set; }
    public System.Collections.Generic.Dictionary<string, DeviceVolumePreference> DeviceVolumes { get; set; } = new();
}
public sealed class DeviceVolumePreference
{
    public float Volume { get; set; } = 1;
    public bool Muted { get; set; }
}
public static class Storage
{
    private const string FolderName = "BluetoothReceiver";
    public const string DisplayDirectory = @"%LOCALAPPDATA%\" + FolderName;
    public static readonly string DirectoryPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), FolderName);
    private static readonly object LogGate = new();
    public static Preferences Load()
    {
        try { return JsonSerializer.Deserialize<Preferences>(File.ReadAllText(Path.Combine(DirectoryPath,"settings.json"))) ?? new(); }
        catch (Exception ex) { Log("读取设置，使用默认值：" + ex.Message); return new(); }
    }
    public static void Save(Preferences settings)
    {
        try
        {
            Directory.CreateDirectory(DirectoryPath);
            string path = Path.Combine(DirectoryPath,"settings.json");
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(settings, new JsonSerializerOptions {WriteIndented=true}));
            File.Move(path + ".tmp", path, true);
        }
        catch (Exception ex) { Log("保存设置失败：" + ex.Message); }
    }
    public static void Log(string message)
    {
        lock (LogGate)
        {
            try
            {
                Directory.CreateDirectory(DirectoryPath);
                string path = Path.Combine(DirectoryPath,"diagnostic.log");
                if (File.Exists(path) && new FileInfo(path).Length > 512 * 1024) File.Move(path, path + ".1", true);
                File.AppendAllText(path, $"{DateTimeOffset.Now:O} {message}{Environment.NewLine}");
            }
            catch { /* Logging must never crash audio cleanup. */ }
        }
    }
}
