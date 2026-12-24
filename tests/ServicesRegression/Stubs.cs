// Minimal host contracts: tests execute the production service files, not a WPF window.
using NingLauncher.Services;
namespace NingLauncher
{
 public static class Paths
 {
  public static string AppDir { get; set; } = "";
  public static string InstancesDir => Path.Combine(AppDir, "instances");
  public static string SharedVersions => Path.Combine(AppDir, "shared", "versions");
  public static string SharedLibraries => Path.Combine(AppDir, "shared", "libraries");
 }
 public sealed class Instance
 {
  public string Id { get; set; } = Guid.NewGuid().ToString("N");
  public string Name { get; set; } = "Test";
  public string VersionId { get; set; } = "test";
  public string? RootDir { get; set; }
  public bool IsExternal => RootDir != null;
  public string Dir => RootDir ?? Path.Combine(Paths.InstancesDir, Id);
  public string ModsDir => Path.Combine(Dir, "mods");
  public DateTime? LastPlayedAt { get; set; }
  public string LastLogPath { get; set; } = "";
  public List<ManagedFileRecord> ManagedFiles { get; set; } = new();
 }
 public sealed class Config
 {
  public int BackupRetention { get; set; } = 3;
  public bool BackupBeforeModUpdate { get; set; } = true;
  public List<Instance> Instances { get; set; } = new();
  public string Accounts { get; set; } = "live-account";
  public string Session { get; set; } = "live-session";
  public int RamMb { get; set; } = 4096;
  public void Save() { }
 }
 public static class Log { public static void Info(string text) => Console.Error.WriteLine(text); }
}
namespace NingLauncher.Services
{
 public static class InstanceStore
 {
  public static string Slugify(string id) => id;
  public static void SaveManifest(Instance i) { }
 }
 public static class InstancePack { public static string SizeTextOf(long size) => size.ToString(); }
 public static class ModStateStore { public static ModState Load(Instance i) => new(); }
 public class ModState { public Dictionary<string, ModStateEntry> Mods { get; } = new(); }
 public class ModStateEntry { public string FileName { get; set; } = ""; public string Sha256 { get; set; } = ""; }
}
