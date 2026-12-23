using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using NingLauncher.Helpers;
using NingLauncher.Models;
using NingLauncher.Services;

namespace NingLauncher.Views;

public partial class EventModalView : UserControl
{
    public event Action? CloseRequested;

    public EventModalView(SeasonEvent ev)
    {
        InitializeComponent();
        TitleText.Text = ev.Title;
        DateText.Text = ev.DateText;

        // Рендерим HTML
        var textToRender = string.IsNullOrWhiteSpace(ev.LongDescription) ? ev.Description : ev.LongDescription;
        DescViewer.Document = RichTextHelper.Parse(textToRender);

        // Загружаем картинки
        var urls = ev.Images.Select(img => ApiClient.MediaUrl(img)).ToList();
        ImagesList.ItemsSource = urls;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();
}