using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using NingLauncher.Core.Notifications;
using NingLauncher.Services;
using NingLauncher.Views;

namespace NingLauncher;
public partial class MainWindow
{
    private readonly NoticeQueue _noticeQueue = new();
    private readonly DispatcherTimer _noticeTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _noticesReady, _noticeFetching, _noticeFetched;
    private string _noticeIdentity = "", _noticeSession = "";
    private DateTime _noticeRetryAt;
    private bool _noticeFailureReported;
    private void InitializeNotices()
    {
        _noticeTimer.Tick += async (_, _) => await PumpNoticesAsync();
        _noticeTimer.Start();
        _versionsView.ServerPackRequested += async () =>
        {
            if (!_auth.IsAuthenticated) { ShowNotification("Сначала войдите в аккаунт NingSite.", true); return; }
            if (_busy || IsGameRunning || OperationsView.MaintenanceBusy) { ShowNotification("Сначала завершите текущую операцию или игру.", true); return; }
            if (await ConfirmAsync("Сборка сервера", "Создать или продолжить официальную сборку и скачать текущие обязательные моды? Другие сборки не изменятся.", "Создать", "Отмена") != true) return;
            try { ShowNotification(await CreateServerPackAsync()); }
            catch (Exception ex) { ShowNotification("Сборка не завершена. Повторите через «Сборка сервера».", true, ex.Message); }
        };
        Closed += (_, _) => { _noticesReady = false; _noticeTimer.Stop(); };
    }
    private void UpdateNoticeIdentity()
    {
        string identity = _auth.IsAuthenticated ? _auth.CurrentPlayer?.Uuid ?? "" : "";
        if (identity == _noticeIdentity) return;
        _noticeIdentity = identity; _noticeSession = Guid.NewGuid().ToString("N");
        _noticeFetched = false; _noticeQueue.Clear(); _noticeRetryAt = DateTime.MinValue; _noticeFailureReported = false;
        if (ModalContent.Content is LauncherNoticeView) CloseModal();
    }
    private async Task PumpNoticesAsync()
    {
        if (!_noticesReady || _busy || IsGameRunning || OperationsView.MaintenanceBusy || !_auth.IsAuthenticated || _noticeIdentity.Length == 0) return;
        if (!_noticeFetched && !_noticeFetching && DateTime.UtcNow >= _noticeRetryAt)
        {
            _noticeFetching = true;
            string session = _noticeSession;
            try
            {
                var feed = await _api.PostAsync<NoticeFeed>("launcher/notices", new { session });
                if (session != _noticeSession || !_noticesReady) return;
                _noticeQueue.Replace(feed.Notices); _noticeFetched = true;
            }
            catch (ApiException ex) when (ex.StatusCode is 404 or 405) { if (session == _noticeSession) _noticeFetched = true; }
            catch (Exception ex)
            {
                if (session == _noticeSession)
                {
                    _noticeRetryAt = DateTime.UtcNow.AddMinutes(1);
                    if (!_noticeFailureReported) { _noticeFailureReported = true; ShowNotification("Уведомления пока недоступны. Повторим запрос через минуту.", true, ex.Message); }
                }
            }
            finally { _noticeFetching = false; }
        }
        if (ModalOverlay.Visibility == Visibility.Visible || _busy || IsGameRunning || OperationsView.MaintenanceBusy || !_noticesReady) return;
        if (_noticeQueue.Current is not { } notice) return;
        string ownerSession = _noticeSession;
        var view = new LauncherNoticeView(notice, _noticeQueue.Count,
            async dismiss =>
            {
                if (ownerSession != _noticeSession) return;
                try { await _api.PostAsync("launcher/notices/ack", new { session = ownerSession, id = notice.Id, revision = notice.Revision, dismiss }); }
                catch (ApiException ex) when (ex.ErrorCode == "revision_conflict")
                {
                    if (ownerSession == _noticeSession) { _noticeQueue.Clear(); _noticeFetched = false; CloseModal(); }
                    return;
                }
                if (ownerSession != _noticeSession) return;
                _noticeQueue.Advance(); CloseModal();
            },
            async action =>
            {
                if (ownerSession != _noticeSession) throw new InvalidOperationException("Аккаунт изменился. Откройте уведомление заново.");
                switch (action.Type)
                {
                    case "create_pack": return await CreateServerPackAsync();
                    case "rules": NavRules.IsChecked = true; return "Правила открыты. Закройте уведомление, чтобы перейти к ним.";
                    case "screenshots": NavScreenshots.IsChecked = true; return "Скриншоты открыты. Закройте уведомление, чтобы перейти к ним.";
                    case "instances": NavVersions.IsChecked = true; return "Список сборок открыт. Закройте уведомление, чтобы перейти к нему.";
                    case "link" when action.IsSafeLink(): Process.Start(new ProcessStartInfo(action.Value) { UseShellExecute = true }); return "Ссылка открыта в браузере.";
                    default: throw new InvalidOperationException("Это действие не поддерживается. Обновите лаунчер.");
                }
            },
            () => { if (ownerSession == _noticeSession) { _noticeQueue.Advance(); CloseModal(); } });
        ShowModal(view);
    }
    private async Task<string> CreateServerPackAsync()
    {
        if (_busy || IsGameRunning || OperationsView.MaintenanceBusy) throw new InvalidOperationException("Закройте игру и дождитесь завершения других операций.");
        SetBusy(true);
        try
        {
            // Fetch at click time, never from an old notification snapshot.
            var pack = await _api.GetAsync<ServerPack>("launcher/server-pack"); pack.Validate();
            string key = pack.InstallationKey();
            var instance = _instances.FirstOrDefault(i => !i.IsExternal && i.ServerPackKey == key);
            if (instance == null)
            {
                instance = new Instance { Id = InstanceStore.NewId(pack.Name, _instances.Select(i => i.Id)), Name = pack.Name,
                    McVersion = pack.McVersion, Loader = pack.Loader == "vanilla" ? "" : pack.Loader, VersionId = pack.McVersion,
                    ServerPackKey = key, ServerPackPending = true };
                InstanceStore.EnsureLayout(instance); _instances.Add(instance); _cfg.Instances = _instances.ToList(); _cfg.Save(throwOnError: true);
                _versionsView.UpdateListState();
            }
            // Keep a resumable marker until game AND required mods have succeeded.
            instance.ServerPackPending = true; _cfg.Save(throwOnError: true); InstanceStore.SaveManifest(instance, throwOnError: true);
            string version = pack.McVersion;
            if (pack.Loader == "fabric")
                version = await VersionSources.InstallFabricProfileAsync(Paths.SharedVersions, pack.McVersion, loaderVersion: pack.LoaderVersion)
                    ?? throw new InvalidOperationException("Fabric для выбранной версии недоступен. Обычная версия вместо него не установлена.");
            else if (pack.Loader == "neoforge")
            {
                var javas = await Task.Run(() => JavaFinder.FindAll());
                int required = JavaFinder.RequiredMajor(pack.McVersion);
                var java = JavaFinder.Best(javas, required) ?? throw new InvalidOperationException($"Установите Java {required} и повторите создание сборки.");
                version = await NeoForgeInstaller.InstallAsync(pack.McVersion, Paths.SharedDir, java.Path,
                    (m, f) => Dispatcher.InvokeAsync(() => { SetProgress(f); ShowNotification(m); }), loaderVersion: pack.LoaderVersion);
            }
            instance.VersionId = version;
            await GameService.InstallAsync(instance, version, (m, f) => Dispatcher.InvokeAsync(() => { SetProgress(f); ShowNotification(m); }));
            var catalog = await ModCatalog.LoadAsync(_api, requireValid: true);
            ModCompat.EvaluateAll(catalog.Mods, instance);
            var incompatible = catalog.Mods.Where(m => m.Required && !m.IsCompatible).Select(m => m.Name + ": " + m.CompatNote).ToList();
            if (incompatible.Count > 0) throw new InvalidOperationException("Обязательные моды не подходят к параметрам сборки: " + string.Join("; ", incompatible));
            var report = await ModManager.EnsureRequiredAsync(instance, catalog);
            if (report.HasFailures || report.Warnings.Count > 0) throw new InvalidOperationException("Не все обязательные моды скачаны: " + string.Join("; ", report.Failed.Concat(report.Warnings)) + ". Повторите создание сборки.");
            instance.ServerPackPending = false; InstanceStore.SaveManifest(instance, throwOnError: true);
            _homeView.InstanceBox.SelectedItem = instance; _cfg.ActiveInstance = instance.Id; _cfg.Save(throwOnError: true);
            _versionsView.UpdateListState();
            return $"Сборка «{instance.Name}» готова: Minecraft {pack.McVersion}, {pack.Loader}. Обязательные моды установлены. Закройте уведомление и нажмите «Играть».";
        }
        finally { SetProgress(0); SetBusy(false); }
    }
}
