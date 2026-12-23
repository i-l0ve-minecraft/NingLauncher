using System;
using System.IO;
using System.Windows.Media;

namespace NingLauncher.Services;

public static class SoundService
{
    private static Config? _cfg;
    private static MediaPlayer? _player;
    private static readonly string SoundDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets", "Sounds");

    public static void Initialize(Config cfg)
    {
        _cfg = cfg;
        ApplyVolume(cfg);
    }

    /// <summary>Громкость из настроек применяется к уже созданному проигрывателю.</summary>
    public static void ApplyVolume(Config cfg)
    {
        if (_player != null) _player.Volume = VolumeOf(cfg);
    }

    public static void PlayClick()
    {
        if (_cfg == null || !_cfg.EnableUiSounds) return;
        Play("click.wav");
    }

    public static void PlayLaunch()
    {
        if (_cfg == null || !_cfg.EnableLaunchSound) return;
        Play("launch.wav");
    }

    private static double VolumeOf(Config cfg) => Math.Clamp(cfg.Volume / 100.0, 0, 1);

    private static void Play(string filename)
    {
        try
        {
            if (_cfg == null) return;

            string path = Path.Combine(SoundDir, filename);

            // Если файла нет — просто молчим. Раньше вместо звуков игрались
            // системные «бипы», хотя пользователь их не выбирал.
            if (!File.Exists(path)) return;

            _player ??= CreatePlayer();
            _player.Volume = VolumeOf(_cfg);
            _player.Open(new Uri(path));
            _player.Play();
        }
        catch (Exception ex)
        {
            Log.Info("[Sound] " + ex.Message);
        }
    }

    private static MediaPlayer CreatePlayer()
    {
        var player = new MediaPlayer();
        player.MediaFailed += (_, e) => Log.Info("[Sound] Не удалось воспроизвести: " + e.ErrorException?.Message);
        return player;
    }
}
