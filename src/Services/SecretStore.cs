using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NingLauncher;

/// <summary>
/// Шифрование секретов (токенов) в config.json через DPAPI Windows.
/// Ключ привязан к текущему пользователю: чужой профиль или другая машина
/// такой блоб не расшифруют, поэтому утечка файла не даёт токены.
/// Если DPAPI недоступен (не Windows / ошибка вызова) — значение остаётся
/// как есть, чтобы лаунчер не терял вход.
/// </summary>
public static class SecretStore
{
    private const string Prefix = "dpapi:";
    private const int CryptProtectUiForbidden = 0x1;

    /// <summary>Дополнительная энтропия: блоб нельзя расшифровать даже другим приложением того же пользователя.</summary>
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("NingLauncher.Token.v1");

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int Size;
        public IntPtr Data;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DataBlob dataIn, string? description, ref DataBlob entropy,
        IntPtr reserved, IntPtr prompt, int flags, out DataBlob dataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref DataBlob dataIn, IntPtr description, ref DataBlob entropy,
        IntPtr reserved, IntPtr prompt, int flags, out DataBlob dataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr handle);

    public static string Protect(string? plain)
    {
        if (string.IsNullOrEmpty(plain)) return "";
        if (plain.StartsWith(Prefix, StringComparison.Ordinal)) return plain;

        try
        {
            var bytes = Encoding.UTF8.GetBytes(plain);
            var bytesBlob = MakeBlob(bytes);
            var entropyBlob = MakeBlob(Entropy);
            try
            {
                if (CryptProtectData(ref bytesBlob, "NingLauncher", ref entropyBlob, IntPtr.Zero, IntPtr.Zero,
                        CryptProtectUiForbidden, out var outBlob))
                {
                    try
                    {
                        var encrypted = new byte[outBlob.Size];
                        Marshal.Copy(outBlob.Data, encrypted, 0, outBlob.Size);
                        return Prefix + Convert.ToBase64String(encrypted);
                    }
                    finally { LocalFree(outBlob.Data); }
                }
            }
            finally
            {
                FreeBlob(bytesBlob);
                FreeBlob(entropyBlob);
            }
        }
        catch (Exception ex)
        {
            Log.Info($"[SecretStore] Не удалось зашифровать значение: {ex.Message}");
        }

        // Шифрование не удалось — лучше сохранить токен открытым, чем потерять вход.
        return plain;
    }

    public static string Unprotect(string? stored)
    {
        if (string.IsNullOrEmpty(stored)) return "";
        if (!stored.StartsWith(Prefix, StringComparison.Ordinal)) return stored; // старый формат, без шифрования

        try
        {
            var encrypted = Convert.FromBase64String(stored[Prefix.Length..]);
            var bytesBlob = MakeBlob(encrypted);
            var entropyBlob = MakeBlob(Entropy);
            try
            {
                if (CryptUnprotectData(ref bytesBlob, IntPtr.Zero, ref entropyBlob, IntPtr.Zero, IntPtr.Zero,
                        CryptProtectUiForbidden, out var outBlob))
                {
                    try
                    {
                        var plain = new byte[outBlob.Size];
                        Marshal.Copy(outBlob.Data, plain, 0, outBlob.Size);
                        return Encoding.UTF8.GetString(plain);
                    }
                    finally { LocalFree(outBlob.Data); }
                }
            }
            finally
            {
                FreeBlob(bytesBlob);
                FreeBlob(entropyBlob);
            }
        }
        catch (Exception ex)
        {
            Log.Info($"[SecretStore] Не удалось расшифровать значение: {ex.Message}");
        }

        // Не читается этим пользователем/машиной — считаем вход недействительным.
        return "";
    }

    /// <summary>Пара для отладочной проверки: NINGLAUNCHER_SECRETS_TEST=1 в логе оставляет результат.</summary>
    public static string SelfTest()
    {
        const string sample = "token-42 sample:юникод";
        var sealedText = Protect(sample);
        var opened = Unprotect(sealedText);
        bool roundtrip = opened == sample && sealedText.StartsWith(Prefix, StringComparison.Ordinal);

        // Проверяем и сериализацию модели: в JSON не должно остаться открытых токенов.
        var cfg = new Config
        {
            Accounts = { new Account { Name = "tester", Type = "offline", AccessToken = "at-1", RefreshToken = "rt-2", ApiToken = "api-3" } },
            Session = new Session { Token = "st-4", Nick = "tester" },
        };

        var opts = new JsonSerializerOptions { WriteIndented = true, PropertyNameCaseInsensitive = true };
        var json = JsonSerializer.Serialize(cfg, opts);
        var back = JsonSerializer.Deserialize<Config>(json, opts);
        var account = back?.Accounts.FirstOrDefault();

        bool model = account is { AccessToken: "at-1", RefreshToken: "rt-2", ApiToken: "api-3" }
                     && back?.Session.Token == "st-4"
                     && json.Contains(Prefix)
                     && !json.Contains("at-1") && !json.Contains("api-3");

        return roundtrip && model
            ? $"SecretStore: OK ({sealedText.Length} симв., токены в JSON зашифрованы)"
            : $"SecretStore: ОШИБКА (roundtrip={roundtrip}, модель={model})";
    }

    private static DataBlob MakeBlob(byte[] data)
    {
        var blob = new DataBlob { Size = data.Length, Data = Marshal.AllocHGlobal(data.Length) };
        Marshal.Copy(data, 0, blob.Data, data.Length);
        return blob;
    }

    private static void FreeBlob(DataBlob blob)
    {
        if (blob.Data != IntPtr.Zero) LocalFree(blob.Data);
    }
}

/// <summary>
/// Сериализует строку как DPAPI-блоб. Пустые значения остаются пустыми,
/// старые конфиги с открытыми токенами читаются и шифруются при следующем сохранении.
/// </summary>
public sealed class ProtectedStringConverter : JsonConverter<string>
{
    public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => SecretStore.Unprotect(reader.GetString());

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
        => writer.WriteStringValue(SecretStore.Protect(value));
}
