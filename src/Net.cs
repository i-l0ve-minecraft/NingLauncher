using System.Diagnostics;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace NingLauncher;

public sealed record ServerStatus(bool Online, int Players, int MaxPlayers, string Version, long PingMs);

/// <summary>Проверка сервера по протоколу Server List Ping (без сторонних библиотек).</summary>
public static class ServerPinger
{
    public static async Task<ServerStatus> PingAsync(string host, int port, CancellationToken ct = default)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(6));
            var token = cts.Token;

            var sw = Stopwatch.StartNew();
            using var client = new TcpClient();
            await client.ConnectAsync(host, port, token);
            var stream = client.GetStream();

            using (var hs = new MemoryStream())
            {
                WriteVarInt(hs, 0);          // packet id: handshake
                WriteVarInt(hs, 765);        // protocol (значение не критично для status)
                WriteString(hs, host);
                hs.WriteByte((byte)(port >> 8));
                hs.WriteByte((byte)(port & 0xFF));
                WriteVarInt(hs, 1);          // next state: status
                await SendPacket(stream, hs.ToArray(), token);
            }
            await SendPacket(stream, new byte[] { 0 }, token); // status request

            int length = await ReadVarInt(stream, token);
            if (length <= 0 || length > 1 << 22) return Offline();
            var packet = new byte[length];
            await stream.ReadExactlyAsync(packet, token);
            sw.Stop();

            int idx = 0;
            int packetId = DecodeVarInt(packet, ref idx);
            if (packetId != 0) return Offline();
            int strLen = DecodeVarInt(packet, ref idx);
            if (strLen < 0 || idx + strLen > packet.Length) return Offline();
            var json = Encoding.UTF8.GetString(packet, idx, strLen);

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            int online = 0, max = 0;
            string version = "";
            if (root.TryGetProperty("players", out var pl))
            {
                if (pl.TryGetProperty("online", out var o) && o.TryGetInt32(out var oi)) online = oi;
                if (pl.TryGetProperty("max", out var m) && m.TryGetInt32(out var mi)) max = mi;
            }
            if (root.TryGetProperty("version", out var ver) && ver.TryGetProperty("name", out var vn))
                version = vn.GetString() ?? "";
            return new ServerStatus(true, online, max, version, sw.ElapsedMilliseconds);
        }
        catch
        {
            return Offline();
        }
    }

    private static ServerStatus Offline() => new(false, 0, 0, "", 0);

    private static void WriteVarInt(Stream s, int value)
    {
        uint v = (uint)value;
        do
        {
            byte b = (byte)(v & 0x7F);
            v >>= 7;
            if (v != 0) b |= 0x80;
            s.WriteByte(b);
        } while (v != 0);
    }

    private static void WriteString(Stream s, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        WriteVarInt(s, bytes.Length);
        s.Write(bytes, 0, bytes.Length);
    }

    private static async Task SendPacket(NetworkStream stream, byte[] body, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        WriteVarInt(ms, body.Length);
        ms.Write(body, 0, body.Length);
        await stream.WriteAsync(ms.ToArray(), ct);
        await stream.FlushAsync(ct);
    }

    private static async Task<int> ReadVarInt(NetworkStream stream, CancellationToken ct)
    {
        int result = 0, shift = 0;
        var buf = new byte[1];
        while (true)
        {
            await stream.ReadExactlyAsync(buf, ct);
            result |= (buf[0] & 0x7F) << shift;
            if ((buf[0] & 0x80) == 0) return result;
            shift += 7;
            if (shift > 35) throw new InvalidDataException("VarInt too long");
        }
    }

    private static int DecodeVarInt(byte[] data, ref int index)
    {
        int result = 0, shift = 0;
        while (true)
        {
            if (index >= data.Length) throw new InvalidDataException("VarInt out of range");
            byte b = data[index++];
            result |= (b & 0x7F) << shift;
            if ((b & 0x80) == 0) return result;
            shift += 7;
            if (shift > 35) throw new InvalidDataException("VarInt too long");
        }
    }
}

public sealed record McVersionInfo(string Id, string Type);

/// <summary>Список версий Mojang и установка профиля Fabric (через meta.fabricmc.net).</summary>
public static class VersionSources
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("NingLauncher/2.0");
        return c;
    }

    public static async Task<List<McVersionInfo>> GetMojangVersionsAsync(CancellationToken ct = default)
    {
        var json = await Http.GetStringAsync("https://piston-meta.mojang.com/mc/game/version_manifest_v2.json", ct);
        using var doc = JsonDocument.Parse(json);
        var list = new List<McVersionInfo>();
        foreach (var v in doc.RootElement.GetProperty("versions").EnumerateArray())
        {
            var id = v.GetProperty("id").GetString() ?? "";
            var type = v.GetProperty("type").GetString() ?? "";
            if (id.Length > 0) list.Add(new McVersionInfo(id, type));
        }
        return list;
    }

    /// <summary>Скачивает профиль Fabric для версии игры в указанный каталог versions/.
    /// Возвращает id установленной версии или null, если Fabric эту версию не поддерживает.</summary>
    public static async Task<string?> InstallFabricProfileAsync(string versionsDir, string mcVersion, CancellationToken ct = default, string? loaderVersion = null)
    {
        var listUrl = $"https://meta.fabricmc.net/v2/versions/loader/{Uri.EscapeDataString(mcVersion)}";
        using var listDoc = JsonDocument.Parse(await Http.GetStringAsync(listUrl, ct));
        string? loader = null;
        foreach (var item in listDoc.RootElement.EnumerateArray())
        {
            var l = item.GetProperty("loader");
            var ver = l.GetProperty("version").GetString();
            if (ver == null) continue;
            bool stable = l.TryGetProperty("stable", out var st) && st.ValueKind == JsonValueKind.True;
            if (stable) { loader = ver; break; }
            loader ??= ver;
        }
        if (!string.IsNullOrWhiteSpace(loaderVersion))
        {
            if (!listDoc.RootElement.EnumerateArray().Any(x => x.GetProperty("loader").GetProperty("version").GetString() == loaderVersion))
                throw new InvalidOperationException("Указанная администратором версия Fabric недоступна для этой игры.");
            loader = loaderVersion;
        }
        if (loader == null) return null;

        var profileUrl = $"https://meta.fabricmc.net/v2/versions/loader/{Uri.EscapeDataString(mcVersion)}/{Uri.EscapeDataString(loader)}/profile/json";
        var profileJson = await Http.GetStringAsync(profileUrl, ct);
        using var pd = JsonDocument.Parse(profileJson);
        var id = pd.RootElement.GetProperty("id").GetString();
        if (string.IsNullOrEmpty(id)) return null;

        var dir = System.IO.Path.Combine(versionsDir, id);
        Directory.CreateDirectory(dir);
        await File.WriteAllTextAsync(System.IO.Path.Combine(dir, id + ".json"), profileJson, ct);
        return id;
    }
}

/// <summary>Поиск уже установленных версий в папке .minecraft.</summary>
public static class LocalVersions
{
    public static List<string> List(string root)
    {
        var result = new List<string>();
        var vdir = System.IO.Path.Combine(root, "versions");
        if (!Directory.Exists(vdir)) return result;
        foreach (var d in Directory.GetDirectories(vdir))
        {
            var id = System.IO.Path.GetFileName(d);
            if (File.Exists(System.IO.Path.Combine(d, id + ".json"))) result.Add(id);
        }
        result.Sort(StringComparer.OrdinalIgnoreCase);
        return result;
    }

    /// <summary>Принимает путь к .minecraft ИЛИ к папке самой версии. Возвращает корень и (если известна) версию.</summary>
    public static (string Root, string? VersionId)? Resolve(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return null;
        path = path.TrimEnd('\\', '/');

        if (Directory.Exists(System.IO.Path.Combine(path, "versions")))
            return (path, null);

        var id = System.IO.Path.GetFileName(path);
        if (File.Exists(System.IO.Path.Combine(path, id + ".json")))
        {
            var versionsDir = System.IO.Path.GetDirectoryName(path);
            var root = versionsDir == null ? null : System.IO.Path.GetDirectoryName(versionsDir);
            if (root != null && System.IO.Path.GetFileName(versionsDir!) == "versions")
                return (root, id);
        }
        return null;
    }
}
