using NingLauncher.Models;

namespace NingLauncher.Services;

public sealed record LoginResult(bool Success, PlayerInfo? Player, string? ErrorCode, string? Message);

public sealed record PasswordChangeResult(bool Success, string? ErrorCode, string? Message);

public sealed class AuthService
{
    private readonly ApiClient _api;
    private readonly Config _cfg;

    /// <summary>Вызывается при смене активного игрока (вход, обновление сессии, выход).</summary>
    public event Action? PlayerChanged;

    public PlayerInfo? CurrentPlayer { get; private set; }
    public string? Token => _api.Token;

    public AuthService(ApiClient api, Config cfg)
    {
        _api = api;
        _cfg = cfg;
    }

    public bool IsAuthenticated => CurrentPlayer != null && _api.HasToken;
    public bool IsAdmin => _cfg.Session.IsAdmin || (CurrentPlayer?.IsAdmin ?? false);
    public bool InGamePasswordConfirmed => CurrentPlayer?.InGamePasswordConfirmed ?? false;

    public void LoadAccount(Account? acc)
    {
        if (acc == null || string.IsNullOrEmpty(acc.ApiToken))
        {
            _api.ClearToken();
            CurrentPlayer = null;
            PlayerChanged?.Invoke();
            return;
        }

        _api.SetToken(acc.ApiToken);
        CurrentPlayer = new PlayerInfo
        {
            Nick = acc.Name,
            Uuid = acc.Uuid,
            IsAdmin = acc.IsAdmin,
            InGamePasswordConfirmed = acc.InGamePasswordConfirmed,
        };
        PlayerChanged?.Invoke();
    }

    public async Task<LoginResult> LoginAsync(string nick, string password, CancellationToken ct = default)
    {
        try
        {
            var resp = await _api.PostAsync<LoginResponse>("auth/login", new { nick, password }, ct);
            if (string.IsNullOrEmpty(resp.Token))
                return new(false, null, "invalid_credentials", "Сервер вернул пустой токен");
            ApplySession(resp.Token, resp.Player);
            return new(true, resp.Player, null, null);
        }
        catch (ApiException ex)
        {
            return new(false, null, ex.ErrorCode, ex.Message);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            return new(false, null, "network_error", "Сервер недоступен: " + ex.Message);
        }
    }

    public async Task<bool> RefreshAsync(CancellationToken ct = default)
    {
        if (!_api.HasToken) return false;
        try
        {
            var player = await _api.GetAsync<PlayerInfo>("auth/me", ct);
            CurrentPlayer = player;
            _cfg.Session.Nick = player.Nick;
            _cfg.Session.Uuid = player.Uuid;
            _cfg.Session.IsAdmin = player.IsAdmin;
            _cfg.Session.InGamePasswordConfirmed = player.InGamePasswordConfirmed;
            _cfg.Save();
            PlayerChanged?.Invoke();
            return true;
        }
        catch (ApiException ex) when (ex.StatusCode == 401)
        {
            Logout();
            return false;
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            return false;
        }
    }

    public void Logout()
    {
        _api.ClearToken();
        _cfg.Session = new Session();
        _cfg.Save();
        CurrentPlayer = null;
        PlayerChanged?.Invoke();
    }

    /// <summary>
    /// Тихая повторная авторизация: если пароль сохранён (DPAPI), вход продлевается
    /// без вопросов к игроку — токен живёт ограниченно, а «сессия истекла» раздражает.
    /// </summary>
    public async Task<bool> TrySilentReauthAsync(CancellationToken ct = default)
    {
        var account = _cfg.Accounts.FirstOrDefault(a => a.Key == _cfg.ActiveAccount)
                      ?? _cfg.Accounts.FirstOrDefault();

        if (account == null || string.IsNullOrWhiteSpace(account.SavedPassword))
        {
            Log.Info("[Auth] Продлить сессию нельзя: пароль не сохранён");
            return false;
        }

        var login = await LoginAsync(account.Name, account.SavedPassword, ct);

        if (!login.Success)
        {
            Log.Info("[Auth] Авто-продление не удалось: " + login.Message);
            return false;
        }

        account.ApiToken = _api.Token ?? "";
        account.IsAdmin = login.Player?.IsAdmin ?? account.IsAdmin;
        account.InGamePasswordConfirmed = login.Player?.InGamePasswordConfirmed ?? account.InGamePasswordConfirmed;
        _cfg.Save();

        Log.Info("[Auth] Сессия продлена автоматически");
        return true;
    }

    /// <summary>
    /// Смена пароля без входа в игру. Пароль общий с сервером: сайт обновляет
    /// AuthData.yml NReg, поэтому /l принимает новый пароль сразу.
    /// </summary>
    public async Task<PasswordChangeResult> ChangePasswordAsync(string currentPassword, string newPassword,
        CancellationToken ct = default)
    {
        try
        {
            await _api.PostAsync("account/password", new { oldPassword = currentPassword, newPassword }, ct);

            // Молчаливое продление сессии должно использовать новый пароль.
            var account = _cfg.Accounts.FirstOrDefault(a => a.Key == _cfg.ActiveAccount)
                          ?? _cfg.Accounts.FirstOrDefault();

            if (account != null)
            {
                account.SavedPassword = account.RememberPassword ? newPassword : "";
                _cfg.Save();
            }

            Log.Info("[Auth] Пароль изменён через лаунчер");
            return new(true, null, null);
        }
        catch (ApiException ex)
        {
            string message = ex.ErrorCode switch
            {
                "wrong_password" => "Текущий пароль неверен",
                "weak_password" => "Новый пароль должен быть от 6 до 64 символов",
                "same_password" => "Новый пароль должен отличаться от текущего",
                "not_registered" => "Игровой аккаунт не найден — зарегистрируйтесь в игре (/register)",
                "rate_limited" => "Слишком много попыток, попробуйте через час",
                _ => ex.Message,
            };

            return new(false, ex.ErrorCode, message);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            return new(false, "network_error", "Сервер недоступен: " + ex.Message);
        }
    }

    /// <summary>
    /// Просит сайт разрешить автовход в игру (ник + IP, 3 минуты, одноразовый пропуск).
    /// Игра запускается даже если сайт недоступен — тогда просто будет /l.
    /// </summary>
    public async Task<bool> RequestGameGrantAsync(CancellationToken ct = default)
    {
        if (!IsAuthenticated) return false;

        try
        {
            await _api.PostAsync("auth/game-grant", new { clientId = _cfg.ClientId }, ct);
            Log.Info("[Auth] Пропуск автовхода в игру получен");
            return true;
        }
        catch (ApiException ex)
        {
            Log.Info($"[Auth] Автовход недоступен: {ex.ErrorCode ?? ex.Message}");
            return false;
        }
        catch (Exception ex)
        {
            Log.Info("[Auth] Автовход недоступен: " + ex.Message);
            return false;
        }
    }

    /// <summary>Запоминает пароль для авто-продления (или забывает, если remember = false).</summary>
    public void RememberPassword(Account account, string? password)
    {
        if (account.RememberPassword && !string.IsNullOrWhiteSpace(password))
            account.SavedPassword = password;
        else
            account.SavedPassword = "";

        _cfg.Save();
    }

    private void ApplySession(string token, PlayerInfo? player)
    {
        _api.SetToken(token);
        _cfg.Session.Token = token;
        _cfg.Session.Nick = player?.Nick ?? "";
        _cfg.Session.Uuid = player?.Uuid ?? "";
        _cfg.Session.IsAdmin = player?.IsAdmin ?? false;
        _cfg.Session.InGamePasswordConfirmed = player?.InGamePasswordConfirmed ?? false;
        _cfg.Session.SavedAt = DateTime.UtcNow;
        _cfg.Save();
        CurrentPlayer = player;
        PlayerChanged?.Invoke();
    }

    private sealed class LoginResponse
    {
        public string Token { get; set; } = "";
        public PlayerInfo? Player { get; set; }
    }
}
