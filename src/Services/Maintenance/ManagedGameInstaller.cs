using CmlLib.Core;
using CmlLib.Core.Files;
using CmlLib.Core.Installers;
namespace NingLauncher.Services;
/// <summary>Retains CmlLib validation, extraction and progress while sharing the transfer queue.</summary>
public sealed class ManagedGameInstaller : GameInstallerBase
{
    public ManagedGameInstaller() : base(new HttpClient()) { }
    protected override async ValueTask Install(IEnumerable<GameFile> gameFiles, CancellationToken cancellationToken)
    {
        var files = gameFiles.Where(f => !string.IsNullOrEmpty(f.Path) && !string.IsNullOrEmpty(f.Url))
            .DistinctBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToArray();
        int done = 0;
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (IsExcludedPath(file.Path!)) continue;
            if (NeedUpdate(file))
            {
                FireFileProgress(files.Length, done, file.Name, InstallerEventType.Queued);
                await DownloadManager.Shared.DownloadAsync(file.Url!, file.Path!, "Minecraft", cancellationToken, file.Hash, "SHA1");
            }
            // Cached native archives still require their extraction/update callback.
            await file.ExecuteUpdateTask(cancellationToken);
            FireFileProgress(files.Length, ++done, file.Name, InstallerEventType.Done);
        }
    }
}
