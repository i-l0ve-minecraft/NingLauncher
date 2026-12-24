using System.Text.Json;
using NingLauncher.Core.Import;
namespace NingLauncher.Services;

public static class LauncherImportService
{
    public static async Task<Instance> ImportAsync(ImportPlan plan, Config cfg,
        IProgress<(long Done, long Total)>? progress = null, CancellationToken ct = default)
    {
        if (cfg.Instances.Any(i => i.ImportSourceKey == plan.Candidate.Key)) throw new IOException("Эта сборка уже импортирована.");
        if (ImportCopier.Overlaps(plan.Candidate.GameDirectory, Paths.AppDir)) throw new IOException("Нельзя импортировать папку данных самого NingLauncher.");
        var c = plan.Candidate;
        var instance = new Instance { Id = InstanceStore.NewId(c.Name, cfg.Instances.Select(i => i.Id)), Name = c.Name,
            McVersion = c.MinecraftVersion, VersionId = c.MinecraftVersion, Loader = c.Loader,
            ImportedLoaderVersion = c.LoaderVersion, ImportedRuntimePending = c.Loader.Length > 0,
            ImportSourceKey = c.Key, RamMbOverride = plan.Parts.HasFlag(ImportParts.Settings) ? c.MemoryMb : null };
        string stage = Path.Combine(Paths.AppDir, "import-staging", Guid.NewGuid().ToString("N"));
        string destination = instance.Dir; bool moved = false;
        try
        {
            SafeFiles.RejectLinks(destination);
            Directory.CreateDirectory(Paths.InstancesDir);
            var drive = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(destination))!);
            if (drive.IsReady && drive.AvailableFreeSpace < plan.Bytes + 64L * 1024 * 1024) throw new IOException("Недостаточно места для копии и резерва 64 МиБ.");
            await Task.Run(() => ImportCopier.CopyAsync(plan, stage, progress, ct), ct);
            // The manifest travels atomically with the data; recovery can find committed imports after a crash.
            await File.WriteAllTextAsync(Path.Combine(stage, "instance.json"), JsonSerializer.Serialize(instance, new JsonSerializerOptions { WriteIndented = true }), ct);
            ct.ThrowIfCancellationRequested();
            Directory.Move(stage, destination); moved = true;
            cfg.Instances.Add(instance);
            try { cfg.Save(throwOnError: true); }
            catch { cfg.Instances.Remove(instance); throw; }
            return instance;
        }
        catch
        {
            if (moved && Directory.Exists(destination)) Directory.Delete(destination, true);
            throw;
        }
        finally { if (Directory.Exists(stage)) Directory.Delete(stage, true); }
    }

    public static async Task EnsureRuntimeAsync(Instance instance, Config cfg, Action<string>? status = null)
    {
        if (!instance.ImportedRuntimePending) return;
        if (!LauncherDiscovery.SafeVersion(instance.McVersion) || !LauncherDiscovery.SafeVersion(instance.ImportedLoaderVersion))
            throw new IOException("Параметры импортированного загрузчика повреждены. Повторите импорт.");
        status?.Invoke("Устанавливаю точную версию загрузчика импортированной сборки…");
        string version;
        if (instance.Loader == "fabric")
            version = await VersionSources.InstallFabricProfileAsync(Paths.SharedVersions, instance.McVersion, loaderVersion: instance.ImportedLoaderVersion)
                ?? throw new IOException("Эта версия Fabric недоступна.");
        else if (instance.Loader == "neoforge")
        {
            var java = await JavaRuntimeManager.EnsureAsync(instance, cfg);
            version = await NeoForgeInstaller.InstallAsync(instance.McVersion, Paths.SharedDir, java,
                (text, _) => status?.Invoke(text), loaderVersion: instance.ImportedLoaderVersion);
        }
        else throw new IOException("Этот загрузчик не поддерживается автоматическим переносом.");
        instance.VersionId = version; instance.ImportedRuntimePending = false;
        InstanceStore.SaveManifest(instance, throwOnError: true); cfg.Save(throwOnError: true);
    }
}
