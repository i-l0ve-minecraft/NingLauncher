using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using NingLauncher.Helpers;
using NingLauncher.Models;
using NingLauncher.Services;

namespace NingLauncher.Views;

public partial class NewsView : UserControl
{
    private readonly ApiClient _api;
    private List<NewsItem> _allNews = new();

    public event Action<string, string>? ErrorOccurred;

    public NewsView(ApiClient api)
    {
        InitializeComponent();
        _api = api;
        Loaded += async (_, _) => await LoadNewsAsync();
    }

    private async System.Threading.Tasks.Task LoadNewsAsync()
    {
        try
        {
            var response = await _api.GetAsync<NewsResponse>("news?limit=50&offset=0");
            _allNews = response.Items;
            NewsList.ItemsSource = _allNews;
        }
        catch (Exception ex)
        {
            ErrorOccurred?.Invoke("Ошибка загрузки новостей", ex.Message);
        }
    }

    // Логика поиска
    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        var query = SearchBox.Text.Trim().ToLower();

        if (string.IsNullOrEmpty(query))
        {
            NewsList.ItemsSource = _allNews;
        }
        else
        {
            var filtered = _allNews.Where(n =>
                n.Title.ToLower().Contains(query) ||
                n.Author.ToLower().Contains(query)).ToList();
            NewsList.ItemsSource = filtered;
        }
    }

    private async void NewsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (NewsList.SelectedItem is not NewsItem selected) return;

        EmptyText.Visibility = Visibility.Collapsed;
        ReaderPanel.Visibility = Visibility.Visible;

        NewsTitle.Text = selected.Title;
        NewsAuthor.Text = selected.Author;
        NewsDate.Text = selected.CreatedAt > 0
            ? DateTimeOffset.FromUnixTimeMilliseconds(selected.CreatedAt).LocalDateTime.ToString("dd.MM.yyyy HH:mm")
            : "Дата не указана";

        try
        {
            NewsContent.Document = RichTextHelper.Parse(selected.Content);
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            var fallback = new System.Windows.Documents.FlowDocument();
            fallback.Blocks.Add(new System.Windows.Documents.Paragraph(
                new System.Windows.Documents.Run("Не удалось отобразить содержимое новости.")));
            NewsContent.Document = fallback;
        }

        // Картинка грузится через общий кэш и не роняет окно, если её нет.
        NewsImage.Source = null;
        NewsImageBorder.Visibility = Visibility.Collapsed;

        if (string.IsNullOrEmpty(selected.ImageUrl)) return;

        var image = await ImageCache.GetAsync(selected.ImageUrl, 900);

        // Пока грузилось, пользователь мог выбрать другую новость.
        if (NewsList.SelectedItem != selected) return;

        if (image != null)
        {
            NewsImage.Source = image;
            NewsImageBorder.Visibility = Visibility.Visible;
        }
    }

    private class NewsResponse
    {
        public int Total { get; set; }
        public List<NewsItem> Items { get; set; } = new();
    }
}