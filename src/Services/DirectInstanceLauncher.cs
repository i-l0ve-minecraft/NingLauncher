namespace NingLauncher.Services;

/// <summary>No MainWindow, notification feed, updater, WebSocket, sounds or debug-auth bypass.</summary>
public static class DirectInstanceLauncher
{
    public static async Task<int> RunAsync(string id)
    {
        if (!File.Exists(Paths.ConfigFile)) throw new IOException("Профиль NingLauncher не найден. Откройте лаунчер и создайте ярлык заново.");
        var cfg = Config.Load();
        var instance = cfg.Instances.SingleOrDefault(i => i.Id == id)
            ?? throw new IOException("Инстанс из ярлыка удалён или отсутствует в этом профиле. Создайте новый ярлык в разделе «Инстансы».");
        if (!Directory.Exists(instance.Dir)) throw new IOException("Папка инстанса недоступна. Проверьте диск или откройте лаунчер.");
        if (instance.ServerPackPending) throw new IOException("Серверная сборка не завершена. Откройте лаунчер и завершите её установку.");
        var account = cfg.Accounts.FirstOrDefault(a => a.Key == cfg.ActiveAccount) ?? cfg.Accounts.FirstOrDefault()
            ?? throw new IOException("Сначала войдите в аккаунт через обычный NingLauncher.");
        var api = new ApiClient(); var auth = new AuthService(api, cfg);
        api.ReauthorizeAsync = () => auth.TrySilentReauthAsync(); auth.LoadAccount(account);
        Status("Проверяю вход…");
        if (!await auth.RefreshAsync() && !await auth.TrySilentReauthAsync())
            throw new IOException("Не удалось подтвердить вход. Проверьте интернет и войдите в аккаунт через обычный NingLauncher, затем повторите запуск ярлыка.");
        if (!auth.IsAuthenticated) throw new IOException("Для запуска игры требуется вход через NingLauncher.");
        account.ApiToken = auth.Token ?? ""; account.IsAdmin = auth.IsAdmin; account.InGamePasswordConfirmed = auth.InGamePasswordConfirmed;
        cfg.Save(throwOnError: true);
        string name = account.Name, uuid = account.Uuid, token = "0";
        if (account.Type == "microsoft")
        {
            CmlLib.Core.Auth.MSession session;
            try { session = await GameService.MicrosoftLoginAsync(interactive: false); }
            catch (Exception ex) { throw new IOException("Не удалось обновить вход Microsoft. Войдите заново через обычный NingLauncher.", ex); }
            name = session.Username ?? name; uuid = session.UUID ?? uuid; token = session.AccessToken ?? "0";
            account.Name = name; account.Uuid = uuid; account.AccessToken = token;
        }
        BackupService.Settings = cfg;
        DownloadManager.Shared.BytesPerSecondLimit = Math.Max(0L, cfg.DownloadLimitKiB) * 1024;
        using var batch = BackupService.BeginBatch();
        CrashRecoveryService.Restore(instance);
        if (CrashRecoveryService.HasTrial(instance)) throw new IOException("Предыдущий пробный запуск ещё работает.");
        InstanceStore.EnsureLayout(instance);
        if (cfg.BackupBeforeLaunch) { Status("Создаю снимок…"); await BackupService.CreateAsync(instance); }
        await LauncherImportService.EnsureRuntimeAsync(instance, cfg, Status);
        Status("Проверяю файлы игры…");
        await GameService.InstallAsync(instance, instance.VersionId);
        ServersDat.EnsureServer(instance.Dir, ServerInfo.Name, ServerInfo.Address);
        // Match normal-play policy: a temporary catalog failure is logged, not an auth bypass.
        try
        {
            var catalog = await ModCatalog.LoadAsync(api);
            var report = await ModManager.EnsureRequiredAsync(instance, catalog);
            if (report.Failed.Count > 0) Status("Обязательные моды: " + string.Join("; ", report.Failed));
        }
        catch (Exception ex) { Status("Обязательные моды не синхронизированы: " + ex.Message); }
        if (cfg.BackupWorldsOnLaunch && Directory.Exists(instance.SavesDir))
        {
            try { await WorldBackup.CreateAllAsync(instance); }
            catch (Exception ex) { Status("Автобэкап миров не выполнен: " + ex.Message); }
        }
        Status("Подбираю Java…"); string java = await JavaRuntimeManager.EnsureAsync(instance, cfg);
        if (!await auth.RequestGameGrantAsync()) Status("Автовход на сервер недоступен; может потребоваться обычный вход в игре.");
        if (!auth.IsAuthenticated) throw new IOException("Сессия истекла во время подготовки. Войдите заново через обычный NingLauncher.");
        Status("Запускаю «" + instance.Name + "»…");
        using var process = await GameService.LaunchAsync(instance, name, uuid, token, instance.RamMbOverride ?? cfg.RamMb,
            java, cfg.JvmArgs, cfg.ShowGameConsole, captureLogs: true);
        // Keep only this bootstrap alive for logs, exit hooks and exclusive access to this profile.
        // OnGameLaunch/OnGameExit window preferences deliberately do not open MainWindow here.
        BackupService.GameRunning = () => !process.HasExited;
        cfg.Save();
        await process.WaitForExitAsync();
        CrashRecoveryService.Restore(instance);
        int code = process.ExitCode;
        if (code != 0) throw new IOException($"Игра завершилась с кодом {code}. Откройте NingLauncher → Настройки → Управление для диагностики.\nЛог игры: {instance.LastLogPath}");
        return 0;
    }
    private static void Status(string text) => Log.Info("[DirectLaunch] " + text);
}
