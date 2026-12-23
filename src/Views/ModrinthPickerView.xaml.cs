using System.Windows;
using System.Windows.Controls;
using NingLauncher.Models;
using NingLauncher.Services;

namespace NingLauncher.Views;

/// <summary>
/// Выбор мода на Modrinth для админского каталога: поиск и добавление в официальный список.
/// </summary>
public partial class ModrinthPickerView : UserControl
{
    private CancellationTokenSource? _searchCts;

    public event Action<ModrinthProject>? Selected;
    public event Action? CloseRequested;

    public ModrinthPickerView()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            SearchBox.Focus();
            await SearchAsync(string.Empty);
        };
    }

    private async void Search_TextChanged(object sender, TextChangedEventArgs e)
    {
        SearchPlaceholder.Visibility = string.IsNullOrWhiteSpace(SearchBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;

        _searchCts?.Cancel();
        var cts = new CancellationTokenSource();
        _searchCts = cts;

        try
        {
            await Task.Delay(350, cts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (!cts.IsCancellationRequested) await SearchAsync(SearchBox.Text.Trim());
    }

    private async Task SearchAsync(string query)
    {
        StatusText.Text = "Ищу на Modrinth…";
        EmptyText.Visibility = Visibility.Collapsed;
        PickButton.IsEnabled = false;

        try
        {
            var results = await ModrinthClient.SearchAsync(new ModrinthSearchQuery
            {
                ProjectType = "mod",
                Query = query,
                Limit = 30,
            });

            ResultsList.ItemsSource = results;
            EmptyText.Text = results.Count == 0
                ? "Ничего не найдено. Попробуйте другой запрос."
                : "";
            EmptyText.Visibility = results.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            StatusText.Text = results.Count == 0 ? "" : $"Найдено: {results.Count}";

            // Отладка: NINGLAUNCHER_MODRINTH_PICK_FIRST=1 — сразу выбрать первый результат.
            if (Environment.GetEnvironmentVariable("NINGLAUNCHER_MODRINTH_PICK_FIRST") == "1" && results.Count > 0)
            {
                ResultsList.SelectedIndex = 0;
                Pick_Click(this, new RoutedEventArgs());
            }
        }
        catch (Exception ex)
        {
            Log.Info("[Admin] Modrinth picker: " + ex.Message);
            ResultsList.ItemsSource = null;
            EmptyText.Text = ex.Message;
            EmptyText.Visibility = Visibility.Visible;
            StatusText.Text = "Modrinth недоступен: " + ex.Message;
        }
    }

    private void Results_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        PickButton.IsEnabled = ResultsList.SelectedItem is ModrinthProject;

    private void Pick_Click(object sender, RoutedEventArgs e)
    {
        if (ResultsList.SelectedItem is not ModrinthProject project) return;

        Selected?.Invoke(project);
        CloseRequested?.Invoke();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();
}
