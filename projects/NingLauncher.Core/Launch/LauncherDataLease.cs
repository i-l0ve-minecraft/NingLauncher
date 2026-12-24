using NingLauncher.Services;
namespace NingLauncher.Core.Launch;
/// <summary>One writer per data directory, including hidden shortcut sessions.</summary>
public static class LauncherDataLease
{
    public static FileStream Acquire(string home)
    {
        string file = Path.Combine(Path.GetFullPath(home), "launcher-session.lock");
        SafeFiles.RejectLinks(file); Directory.CreateDirectory(home);
        try { return new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException ex) { throw new IOException("Этот профиль NingLauncher уже открыт или игра запущена через ярлык. Закройте текущую сессию и повторите запуск.", ex); }
    }
}
