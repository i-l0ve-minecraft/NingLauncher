// Contract tests for the real direct-launch orchestrator. Network, files, Java and Minecraft
// are replaced with deterministic fakes. Only a short-lived test child process is real.
using System.Diagnostics;
namespace NingLauncher
{
 public static class Probe
 {
  public static List<string> Calls = new(); public static bool Refresh = true, Reauth, Auth = true, Trial, MicrosoftFails, ModFails, WorldFails, Grant = true, ExpireOnGrant;
  public static int ExitCode; public static (string Version,int Ram,string Java,string Jvm,bool Console,bool Logs)? Launched;
  public static void Reset() { Calls.Clear(); Refresh = Auth = Grant = true; Reauth = Trial = MicrosoftFails = ModFails = WorldFails = ExpireOnGrant = false; ExitCode = 0; Launched = null; }
 }
 public static class Paths { public static string AppDir = ""; public static string ConfigFile => Path.Combine(AppDir,"config.json"); }
 public static class Log { public static void Info(string text) { } }
 public static class ServerInfo { public const string Name="test", Address="test.invalid"; }
 public class Instance
 {
  public string Id="test", Name="Test", VersionId="1.21.1", LastLogPath="test.log"; public bool ServerPackPending;
  public int? RamMbOverride; public string Dir => Path.Combine(Paths.AppDir,Id); public string SavesDir => Path.Combine(Dir,"saves");
 }
 public class Account { public string Key="test", Type="offline", Name="Fixture", Uuid="uuid", ApiToken="", AccessToken=""; public bool IsAdmin, InGamePasswordConfirmed; }
 public class Config
 {
  public static Config Current = new(); public List<Instance> Instances = new(); public List<Account> Accounts = new(); public string ActiveAccount="test", JvmArgs="-Dtest=true";
  public int DownloadLimitKiB=100, RamMb=4096; public bool BackupBeforeLaunch, BackupWorldsOnLaunch, ShowGameConsole;
  public static Config Load() => Current; public void Save(bool throwOnError=false) => Probe.Calls.Add("save");
 }
}
namespace CmlLib.Core.Auth { public class MSession { public string? Username="FixtureMS", UUID="ms-uuid", AccessToken="ms-token"; } }
namespace NingLauncher.Services
{
 public class ApiClient { public Func<Task<bool>>? ReauthorizeAsync; }
 public class AuthService
 {
  public AuthService(ApiClient a, Config c) { }
  public void LoadAccount(Account a) => Probe.Calls.Add("account"); public bool IsAuthenticated => Probe.Auth;
  public string? Token => "api-token"; public bool IsAdmin => false; public bool InGamePasswordConfirmed => true;
  public Task<bool> RefreshAsync() { Probe.Calls.Add("refresh"); return Task.FromResult(Probe.Refresh); }
  public Task<bool> TrySilentReauthAsync() { Probe.Calls.Add("reauth"); return Task.FromResult(Probe.Reauth); }
  public Task<bool> RequestGameGrantAsync() { Probe.Calls.Add("grant"); if(Probe.ExpireOnGrant) Probe.Auth=false; return Task.FromResult(Probe.Grant); }
 }
 public static class BackupService
 {
  public static Config? Settings; public static Func<bool>? GameRunning;
  private sealed class Batch:IDisposable { public void Dispose() => Probe.Calls.Add("batch-end"); }
  public static IDisposable BeginBatch() { Probe.Calls.Add("batch"); return new Batch(); }
  public static Task CreateAsync(Instance i) { Probe.Calls.Add("backup"); return Task.CompletedTask; }
 }
 public class DownloadManager { public static DownloadManager Shared=new(); public long BytesPerSecondLimit; }
 public static class CrashRecoveryService { public static void Restore(Instance i) => Probe.Calls.Add("restore"); public static bool HasTrial(Instance i) => Probe.Trial; }
 public static class InstanceStore { public static void EnsureLayout(Instance i) => Probe.Calls.Add("layout"); }
 public static class LauncherImportService { public static Task EnsureRuntimeAsync(Instance i,Config c,Action<string> s) { Probe.Calls.Add("runtime"); i.VersionId="fabric-exact"; return Task.CompletedTask; } }
 public static class GameService
 {
  public static Task InstallAsync(Instance i,string v) { Probe.Calls.Add("install:"+v); return Task.CompletedTask; }
  public static Task<CmlLib.Core.Auth.MSession> MicrosoftLoginAsync(bool interactive) { Probe.Calls.Add("microsoft:"+interactive); if(Probe.MicrosoftFails) throw new IOException("expired"); return Task.FromResult(new CmlLib.Core.Auth.MSession()); }
  public static Task<Process> LaunchAsync(Instance i,string n,string u,string t,int ram,string java,string jvm,bool showConsole,bool captureLogs)
  {
   Probe.Calls.Add("launch"); Probe.Launched=(i.VersionId,ram,java,jvm,showConsole,captureLogs);
   var si = OperatingSystem.IsWindows()
     ? new ProcessStartInfo("cmd.exe", "/c exit " + Probe.ExitCode)
     : new ProcessStartInfo("/bin/sh", "-c \"exit " + Probe.ExitCode + "\"");
   si.UseShellExecute=false; si.CreateNoWindow=true; return Task.FromResult(Process.Start(si)!);
  }
 }
 public static class ServersDat { public static void EnsureServer(string d,string n,string a) => Probe.Calls.Add("server"); }
 public static class ModCatalog { public static Task<object> LoadAsync(ApiClient api) { Probe.Calls.Add("catalog"); if(Probe.ModFails) throw new IOException("catalog unavailable"); return Task.FromResult(new object()); } }
 public class Report { public List<string> Failed=new(); }
 public static class ModManager { public static Task<Report> EnsureRequiredAsync(Instance i,object c) { Probe.Calls.Add("mods"); return Task.FromResult(new Report()); } }
 public static class WorldBackup { public static Task CreateAllAsync(Instance i) { Probe.Calls.Add("worlds"); if(Probe.WorldFails) throw new IOException("backup failed"); return Task.CompletedTask; } }
 public static class JavaRuntimeManager { public static Task<string> EnsureAsync(Instance i,Config c) { Probe.Calls.Add("java"); return Task.FromResult("selected-java"); } }
}
