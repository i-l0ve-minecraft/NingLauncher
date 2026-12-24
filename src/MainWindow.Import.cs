using System.Windows;
using NingLauncher.Services;
using NingLauncher.Views;
namespace NingLauncher;
public partial class MainWindow
{
    private bool _importDialogOpen;
    private async Task ShowLauncherImportAsync()
    {
        if (_importDialogOpen || _busy || IsGameRunning || OperationsView.MaintenanceBusy || ModalOverlay.Visibility == Visibility.Visible)
        { ShowNotification("Сначала завершите текущую операцию или закройте игру."); return; }
        var done = new TaskCompletionSource(); var view = new LauncherImportView(_cfg);
        _importDialogOpen = true;
        view.InstanceImported += instance =>
        {
            _instances.Add(instance); _versionsView.UpdateListState();
            if (ActiveInstance == null) { _homeView.InstanceBox.SelectedItem = instance; _cfg.ActiveInstance = instance.Id; _cfg.Save(); }
            UpdateHomeState();
        };
        view.CloseRequested += () =>
        {
            _cfg.ImportDiscoveryDone = true;
            try { _cfg.Save(throwOnError: true); }
            catch (Exception ex) { ShowNotification("Не удалось запомнить завершение импорта", true, ex.Message); }
            CloseModal(); _importDialogOpen = false; done.TrySetResult();
        };
        ShowModal(view); await done.Task;
    }
    private void CreateDesktopShortcut(Instance instance)
    {
        try { string path = DesktopShortcutService.Create(instance); ShowNotification("Ярлык создан на рабочем столе", false, path); }
        catch (Exception ex) { ShowNotification("Не удалось создать ярлык", true, ex.Message); }
    }
}
