// Network/Java installers and unrelated backup queue are NOT executed by this suite.
namespace NingLauncher.Services;
public static class ConfigBackupService { public static void Queue(string text, int retention) { } }
public static class JavaRuntimeManager { public static Task<string> EnsureAsync(Instance i, Config c) => throw new NotSupportedException("network not under test"); }
public static class NeoForgeInstaller
{
 public static Task<string> InstallAsync(string mc, string dir, string java, Action<string,double>? status = null, CancellationToken ct = default, string? loaderVersion = null) => throw new NotSupportedException("network not under test");
}
public static class VersionSources
{
 public static Task<string?> InstallFabricProfileAsync(string dir, string mc, CancellationToken ct = default, string? loaderVersion = null) => throw new NotSupportedException("network not under test");
}
