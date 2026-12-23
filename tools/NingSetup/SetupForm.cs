using System.Drawing;
using System.Windows.Forms;

namespace NingSetup;

/// <summary>Маленькое окно установщика: прогресс, версия и одна кнопка.</summary>
internal sealed class SetupForm : Form
{
    private readonly string _appDir;
    private readonly bool _noRun;

    private readonly Label _title = new();
    private readonly Label _status = new();
    private readonly Label _path = new();
    private readonly ProgressBar _bar = new();
    private readonly Button _install = new();
    private readonly Button _cancel = new();

    public SetupForm(string appDir, bool noRun)
    {
        _appDir = appDir;
        _noRun = noRun;

        Text = "Установка NingLauncher";
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(520, 260);
        BackColor = Color.FromArgb(18, 18, 20);
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 9.5f);

        _title.Text = "NingLauncher";
        _title.Font = new Font("Segoe UI", 18f, FontStyle.Bold);
        _title.ForeColor = Color.FromArgb(27, 217, 106);
        _title.SetBounds(24, 18, 460, 34);

        _status.Text = "Сборка лаунчера и ярлыки на рабочем столе.";
        _status.ForeColor = Color.FromArgb(152, 160, 172);
        _status.SetBounds(26, 58, 470, 22);

        _path.Text = appDir;
        _path.ForeColor = Color.FromArgb(110, 118, 128);
        _path.SetBounds(26, 84, 470, 20);

        _bar.SetBounds(26, 118, 468, 8);
        _bar.Style = ProgressBarStyle.Continuous;
        _bar.Minimum = 0;
        _bar.Maximum = 100;

        _status.SetBounds(26, 136, 470, 22);

        _install.Text = "Установить";
        _install.SetBounds(286, 200, 100, 34);
        _install.BackColor = Color.FromArgb(27, 217, 106);
        _install.ForeColor = Color.FromArgb(4, 21, 11);
        _install.FlatStyle = FlatStyle.Flat;
        _install.FlatAppearance.BorderSize = 0;
        _install.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
        _install.Click += (_, _) => RunInstall();

        _cancel.Text = "Отмена";
        _cancel.SetBounds(394, 200, 100, 34);
        _cancel.BackColor = Color.FromArgb(36, 38, 42);
        _cancel.ForeColor = Color.White;
        _cancel.FlatStyle = FlatStyle.Flat;
        _cancel.FlatAppearance.BorderSize = 0;
        _cancel.DialogResult = DialogResult.Cancel;

        Controls.AddRange(new Control[] { _title, _status, _path, _bar, _install, _cancel });
        AcceptButton = _install;
        CancelButton = _cancel;

        // Обновление поверх — подписываем кнопку понятнее.
        if (File.Exists(Path.Combine(appDir, "NingLauncher.exe")))
        {
            _install.Text = "Обновить";
            _status.Text = $"Уже установлена версия {Installer.InstalledVersion(appDir)} — обновлю файлы.";
        }
    }

    private async void RunInstall()
    {
        _install.Enabled = false;
        _cancel.Enabled = false;
        _bar.Value = 0;

        try
        {
            // Лаунчеру нужен .NET Desktop Runtime: без него exe просто не запустится.
            if (!Installer.HasDesktopRuntime())
            {
                var answer = MessageBox.Show(
                    "Для работы NingLauncher нужен .NET Desktop Runtime 8.\n\nУстановить его сейчас? " +
                    "(скачается через winget; если winget недоступен — открою страницу загрузки)",
                    "Не хватает .NET", MessageBoxButtons.YesNo, MessageBoxIcon.Information);

                if (answer != DialogResult.Yes)
                {
                    _install.Enabled = true;
                    _cancel.Enabled = true;
                    _status.Text = "Без .NET Desktop Runtime 8 лаунчер не запустится.";
                    return;
                }

                _status.Text = "Устанавливаю .NET Desktop Runtime 8…";
                bool installed = await Task.Run(() => Installer.TryInstallDesktopRuntime(m => Invoke(new Action(() => _status.Text = m))));

                if (!installed || !Installer.HasDesktopRuntime())
                {
                    MessageBox.Show(
                        "Автоматическая установка .NET не удалась. Открою страницу загрузки — установите " +
                        "«.NET Desktop Runtime 8» и запустите установщик снова.",
                        "Нужен .NET Desktop Runtime 8", MessageBoxButtons.OK, MessageBoxIcon.Warning);

                    Installer.OpenRuntimeDownloadPage();
                    _install.Enabled = true;
                    _cancel.Enabled = true;
                    return;
                }
            }

            var progress = new Progress<(string Message, int Percent)>(p =>
            {
                _bar.Value = Math.Clamp(p.Percent, 0, 100);
                _status.Text = p.Message;
            });

            await Task.Run(() => Installer.Install(_appDir,
                (message, percent) => ((IProgress<(string, int)>)progress).Report((message, percent))));

            _bar.Value = 100;
            _status.Text = "Готово! Ярлык на рабочем столе, удаление — через «Программы и компоненты».";

            if (!_noRun) Installer.Launch(_appDir);

            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            Logger.Write("[Setup] " + ex);
            MessageBox.Show(ex.Message, "Ошибка установки", MessageBoxButtons.OK, MessageBoxIcon.Error);
            _install.Enabled = true;
            _cancel.Enabled = true;
            _status.Text = "Установка не завершена.";
        }
    }
}
