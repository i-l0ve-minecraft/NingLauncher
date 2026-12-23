using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace NingLauncher.Views;

public partial class AddInstanceView : UserControl
{
    private List<McVersionInfo> _all = new();
    private (string Root, string? VersionId)? _resolved;

    public event Action? CloseRequested;
    public event Action<InstanceRequest>? InstanceRequested;

    public AddInstanceView()
    {
        InitializeComponent();
        Loaded += async (_, _) => await LoadVersionsAsync();
        Loaded += (_, _) => NameBox.Focus();
    }

    private async System.Threading.Tasks.Task LoadVersionsAsync()
    {
        try
        {
            _all = await VersionSources.GetMojangVersionsAsync();
            LoadStatus.Text = "";
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            LoadStatus.Text = "Не удалось получить список версий. Проверьте интернет или укажите путь к установленной.";
        }

        FillVersions();
    }

    private void FillVersions()
    {
        bool all = SnapBox.IsChecked == true;
        var ids = _all.Where(v => all || v.Type == "release").Select(v => v.Id).ToList();
        McBox.ItemsSource = ids;
        if (ids.Count > 0) McBox.SelectedIndex = 0;
    }

    private void Filter_Changed(object sender, RoutedEventArgs e)
    {
        if (McBox != null) FillVersions();
    }

    private void Mode_Changed(object sender, RoutedEventArgs e)
    {
        if (InstallPanel == null || PathPanel == null || OkButton == null) return;

        bool install = ModeInstall.IsChecked == true;
        InstallPanel.Visibility = install ? Visibility.Visible : Visibility.Collapsed;
        PathPanel.Visibility = install ? Visibility.Collapsed : Visibility.Visible;
        OkButton.Content = install ? "Создать" : "Добавить";
        ErrorText.Text = "";
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Выберите папку .minecraft" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
        {
            PathBox.Text = dialog.FolderName;
            ScanPath();
        }
    }

    private void PathBox_LostFocus(object sender, RoutedEventArgs e) => ScanPath();

    private void ScanPath()
    {
        _resolved = LocalVersions.Resolve(PathBox.Text.Trim());
        LocalBox.ItemsSource = null;

        if (_resolved == null)
        {
            PathStatus.Text = string.IsNullOrWhiteSpace(PathBox.Text)
                ? ""
                : "Не похоже на папку Minecraft: не найдена подпапка versions.";
            return;
        }

        var (root, only) = _resolved.Value;
        var list = only != null ? new List<string> { only } : LocalVersions.List(root);
        LocalBox.ItemsSource = list;
        if (list.Count > 0) LocalBox.SelectedIndex = 0;

        PathStatus.Text = list.Count == 0
            ? "В этой папке нет установленных версий."
            : $"Найдено версий: {list.Count}. Папка игры: {root}";
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        var name = NameBox.Text.Trim();
        if (name.Length == 0) { ErrorText.Text = "Введите название"; return; }

        if (ModeInstall.IsChecked == true)
        {
            if (McBox.SelectedItem is not string mc) { ErrorText.Text = "Выберите версию Minecraft"; return; }
            var loader = (LoaderBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "fabric";
            if (loader == "vanilla") loader = "";

            InstanceRequested?.Invoke(new InstanceRequest
            {
                Name = name,
                External = false,
                McVersion = mc,
                Loader = loader,
            });
            return;
        }

        ScanPath();
        if (_resolved == null) { ErrorText.Text = "Укажите корректную папку Minecraft"; return; }
        if (LocalBox.SelectedItem is not string versionId) { ErrorText.Text = "Выберите установленную версию"; return; }

        InstanceRequested?.Invoke(new InstanceRequest
        {
            Name = name,
            External = true,
            Root = _resolved.Value.Root,
            VersionId = versionId,
        });
    }
}
