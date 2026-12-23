using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using NingLauncher.Helpers;
using NingLauncher.Models;
using NingLauncher.Services;

namespace NingLauncher.Views;

public partial class RulesView : UserControl
{
    private readonly ApiClient _api;
    private List<RuleCategory> _allCategories = new();

    public event Action<string, string>? ErrorOccurred;

    public RulesView(ApiClient api)
    {
        InitializeComponent();
        _api = api;
        Loaded += async (_, _) => await LoadRulesAsync();
    }

    private async System.Threading.Tasks.Task LoadRulesAsync()
    {
        try
        {
            var response = await _api.GetAsync<RulesResponse>("rules");
            _allCategories = response.Categories;
            UpdateView(_allCategories);
        }
        catch (Exception ex)
        {
            ErrorOccurred?.Invoke("Ошибка загрузки правил", ex.Message);
        }
    }

    private void UpdateView(List<RuleCategory> categories)
    {
        CategoriesList.ItemsSource = categories;

        // Принудительно применяем HTML-рендер к контенту после того, как ItemsControl сгенерирует элементы
        Dispatcher.InvokeAsync(() =>
        {
            RenderHtmlInVisualTree(CategoriesList);
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    // Рекурсивно ищем FlowDocumentScrollViewer и применяем парсер
    private void RenderHtmlInVisualTree(DependencyObject parent)
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);

            if (child is FlowDocumentScrollViewer viewer && viewer.DataContext is RuleItem rule)
            {
                viewer.Document = RichTextHelper.Parse(rule.Content);
            }
            else
            {
                RenderHtmlInVisualTree(child);
            }
        }
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        var query = SearchBox.Text.Trim().ToLower();

        if (string.IsNullOrEmpty(query))
        {
            UpdateView(_allCategories);
            return;
        }

        var filtered = new List<RuleCategory>();

        foreach (var cat in _allCategories)
        {
            // Ищем совпадения по названию правила или по тексту (очищенному от HTML)
            var matchingRules = cat.Rules.Where(r =>
                r.Title.ToLower().Contains(query) ||
                StripHtml(r.Content).ToLower().Contains(query)).ToList();

            if (matchingRules.Count > 0)
            {
                filtered.Add(new RuleCategory
                {
                    Id = cat.Id,
                    Name = cat.Name,
                    Rules = matchingRules
                });
            }
        }

        UpdateView(filtered);
    }

    private string StripHtml(string html)
    {
        if (string.IsNullOrEmpty(html)) return "";
        return System.Text.RegularExpressions.Regex.Replace(html, "<.*?>", string.Empty);
    }
}