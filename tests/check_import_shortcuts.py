"""Static wiring contracts; not a Windows UI or actual-game test."""
from pathlib import Path
r=Path(__file__).resolve().parents[1]
read=lambda p:(r/p).read_text()
app=read('src/App.xaml.cs'); shell=read('src/MainWindow.xaml.cs'); direct=read('src/Services/DirectInstanceLauncher.cs')
view=read('src/Views/LauncherImportView.xaml.cs'); shortcut=read('src/Services/DesktopShortcutService.cs')
checks={
 'no automatic StartupUri': 'StartupUri=' not in read('src/App.xaml'),
 'explicit lifetime for windowless async startup': 'OnExplicitShutdown' in read('src/App.xaml'),
 'CLI home precedes path/log/config use': app.index('SetEnvironmentVariable("NINGLAUNCHER_HOME"')<app.index('Paths.AppDir')<app.index('Log.Info'),
 'data directory has explicit type initializer': 'static Paths() { }' in read('src/Config.cs'),
 'direct branch returns before MainWindow construction': app.index('await DirectInstanceLauncher.RunAsync')<app.index('Shutdown(exitCode); return;')<app.index('new MainWindow()'),
 'same-profile writer lease disposed on exit': 'LauncherDataLease.Acquire' in app and '_dataLease?.Dispose()' in app,
 'first entry waits for wizard before updater/notices': shell.index('if (!_cfg.ImportDiscoveryDone) await ShowLauncherImportAsync();')<shell.index('await CheckLauncherUpdatesAsync();')<shell.index('_noticesReady = true'),
 'manual import and per-instance shortcut events wired': 'DiscoverRequested += ' in shell and 'ShortcutRequested += CreateDesktopShortcut;' in shell,
 'main window close and Escape cancel import': shell.count('import.RequestClose();')>=3,
 'first-run skip is durable': '_cfg.ImportDiscoveryDone = true;' in read('src/MainWindow.Import.cs'),
 'instance choices start unchecked': 'IsChecked = false, IsEnabled = !imported && c.Supported' in view,
 'preview and copy are separate': 'ImportButton.Content = "Импортировать"' in view and 'if (_plans == null)' in view,
 'native shortcut, no shell command launcher': 'Type.GetTypeFromProgID("WScript.Shell")' in shortcut and 'link.TargetPath = executable; link.Arguments = args;' in shortcut and 'Process.Start' not in shortcut,
 'shortcut ID and explicit home, not name or credentials': 'LaunchArguments.ForShortcut(instance.Id, home)' in shortcut,
 'direct path contains no MainWindow construction/auth bypass/UI init': all(s not in direct for s in ('new MainWindow','NINGLAUNCHER_PLAY','SoundService.','ShowModal','Telemetry.')),
 'both play routes ensure exact imported runtime': 'LauncherImportService.EnsureRuntimeAsync' in direct and 'LauncherImportService.EnsureRuntimeAsync' in shell,
 'direct path retains authentication/Java/game-file checks': all(s in direct for s in ('auth.RefreshAsync()', 'auth.TrySilentReauthAsync()', 'JavaRuntimeManager.EnsureAsync', 'GameService.InstallAsync', 'ModManager.EnsureRequiredAsync', 'process.WaitForExitAsync')),
}
for name,ok in checks.items():
 assert ok,name
 print('PASS '+name)
print(f'{len(checks)}/{len(checks)} import/shortcut static contracts. Not WPF execution.')
