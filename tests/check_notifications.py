"""Static integration contracts, not WPF execution or installation tests."""
from pathlib import Path
r=Path(__file__).resolve().parents[1]
main=(r/'src/MainWindow.Notifications.cs').read_text()
shell=(r/'src/MainWindow.xaml.cs').read_text()
view=(r/'src/Views/LauncherNoticeView.xaml').read_text()
config=(r/'src/Config.cs').read_text()
admin=(r/'src/Views/AdminView.xaml.cs').read_text()
catalog=(r/'src/Services/ModCatalog.cs').read_text()
checks={
 'notice startup gated and account reset': '_noticesReady' in main and '_noticeQueue.Clear()' in main and 'UpdateNoticeIdentity();' in shell,
 'stale async login callback guarded': 'session != _noticeSession' in main and 'ownerSession != _noticeSession' in main,
 'waits for other modal, game and maintenance': 'ModalOverlay.Visibility == Visibility.Visible' in main and 'IsGameRunning' in main and 'OperationsView.MaintenanceBusy' in main,
 'pending pack blocked at play entry': shell.index('if (instance.ServerPackPending)') > shell.index('private async void OnPlayRequested'),
 'pack reuses only owned nonexternal instance': '!i.IsExternal && i.ServerPackKey == key' in main,
 'fresh pack and strict required catalog': 'GetAsync<ServerPack>("launcher/server-pack")' in main and 'ModCatalog.LoadAsync(_api, requireValid: true)' in main,
 'strict catalog bypasses debug file': 'if (!requireValid && !string.IsNullOrWhiteSpace(debugFile)' in catalog and 'RequiredCatalog.Validate(json)' in catalog,
 'pending clears after game and required mods': main.index('instance.ServerPackPending = false') > main.index('await ModManager.EnsureRequiredAsync') > main.index('await GameService.InstallAsync'),
 'incomplete mods cannot report ready': 'report.HasFailures || report.Warnings.Count > 0' in main and '!m.IsCompatible' in main,
 'pending state persisted and failures propagated': 'public bool ServerPackPending { get; set; }' in config and 'public string ServerPackKey { get; set; }' in config and 'SaveManifest(instance, throwOnError: true)' in main and '_cfg.Save(throwOnError: true)' in main,
 'native editor follows editing mode': '_noticeAdmin?.SetEditing(isEnabled)' in admin,
 'notice text scrollable and live errors announced': 'VerticalScrollBarVisibility="Auto"' in view and 'AutomationProperties.LiveSetting="Polite"' in view,
}
for name,ok in checks.items():
 assert ok,name
 print('PASS '+name)
print(f'{len(checks)}/{len(checks)} notification integration contracts. Static only; no WPF runtime or game.')
