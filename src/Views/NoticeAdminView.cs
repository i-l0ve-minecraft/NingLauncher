using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using NingLauncher.Core.Notifications;
using NingLauncher.Services;

namespace NingLauncher.Views;

/// <summary>Structured announcement editor; no HTML, script or JSON editing required.</summary>
public sealed class NoticeAdminView : UserControl
{
    private readonly ApiClient _api;
    private readonly StackPanel _content = new() { Margin = new Thickness(12) };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 12) };
    private readonly StackPanel _editor = new();
    private readonly ComboBox _list = new() { MinWidth = 250, Margin = new Thickness(0, 8, 0, 8) };
    private NoticeCatalog? _catalog;
    private LauncherNotice? _draft;
    private ServerPack? _packDraft;
    private bool _canEdit, _saving;
    private static readonly string[] Types = { "create_pack", "rules", "screenshots", "instances", "link" };
    private static readonly string[] TypeNames = { "Создать серверную сборку", "Открыть правила", "Открыть скриншоты", "Открыть список сборок", "HTTPS-ссылка" };
    public NoticeAdminView(ApiClient api)
    {
        _api = api;
        Content = new ScrollViewer { Content = _content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        _content.Children.Add(new TextBlock { Text = "Уведомления при входе", FontSize = 23, FontWeight = FontWeights.Bold });
        Help(_content, "Новые уведомления получают и давние игроки. «Один раз» — для каждого уведомления отдельно. Изменение текста не сбрасывает отметки; для повторного показа используйте «Опубликовать заново». Получатели задаются UUID из карточек игроков.");
        _content.Children.Add(_status);
        var bar = new WrapPanel(); _content.Children.Add(bar);
        Button(bar, "Обновить", async () => await LoadAsync());
        Button(bar, "Новое", () => { if (Writable()) { _draft = new LauncherNotice { Pages = new() { new NoticePage() } }; Render(); } return Task.CompletedTask; });
        _content.Children.Add(_list); _content.Children.Add(_editor);
        _list.SelectionChanged += (_, _) => { if (_list.SelectedItem is LauncherNotice n) { _draft = Clone(n); Render(); } };
        Loaded += async (_, _) => { if (_catalog == null) await LoadAsync(); };
    }
    public void SetEditing(bool enabled) { _canEdit = enabled; _editor.IsEnabled = enabled && !_saving; }
    private bool Writable()
    {
        if (_catalog == null || !_canEdit || _saving) { _status.Text = "Включите режим редактирования и загрузите список."; return false; } return true;
    }
    private static T Clone<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value))!;
    private async Task LoadAsync()
    {
        try
        {
            var catalog = await _api.GetAsync<NoticeCatalog>("admin/launcher-notices");
            _catalog = catalog; _packDraft = Clone(catalog.Pack); _list.ItemsSource = catalog.Notices.OrderBy(n => n.Order).ToList();
            _draft = catalog.Notices.Count == 0 ? new LauncherNotice { Pages = new() { new NoticePage() } } : Clone(catalog.Notices.OrderBy(n => n.Order).First());
            _list.SelectedItem = catalog.Notices.FirstOrDefault(n => n.Id == _draft.Id);
            _status.Text = $"Загружено: {catalog.Notices.Count}. Редакция каталога: {catalog.Revision}."; Render();
        }
        catch (Exception ex) { _status.Text = "Не удалось загрузить уведомления: " + ex.Message; }
    }
    private async Task SaveAsync(bool republish)
    {
        if (!Writable() || _draft == null) return;
        if (republish && !await Confirm("Опубликовать заново?", "Уведомление снова получат все подходящие игроки, включая ранее отключивших его.")) return;
        await MutateAsync("admin/launcher-notices/save", new { expectedRevision = _catalog!.Revision, notice = _draft, republish });
    }
    private async Task MutateAsync(string path, object body)
    {
        _saving = true; _editor.IsEnabled = false;
        try { await _api.PostAsync(path, body); await LoadAsync(); _status.Text = "Изменения сохранены."; }
        catch (Exception ex) { _status.Text = "Не сохранено: " + ex.Message + " Ваш текст остался в форме. При конфликте скопируйте его перед обновлением списка."; }
        finally { _saving = false; _editor.IsEnabled = _canEdit; }
    }
    private Task<bool> Confirm(string title, string message) => ConfirmCore(title, message);
    private async Task<bool> ConfirmCore(string title, string message) =>
        Window.GetWindow(this) is MainWindow host && await host.ConfirmAsync(title, message, "Да", "Отмена") == true;
    private void Render()
    {
        _editor.Children.Clear(); _editor.IsEnabled = _canEdit && !_saving;
        if (_draft == null || _catalog == null) return;
        var n = _draft;
        Help(_editor, string.IsNullOrEmpty(n.Id) ? "Новое уведомление" : $"ID: {n.Id} · публикация {n.Revision}");
        Field(_editor, "Заголовок окна", n.Title, v => n.Title = v, 160);
        Check(_editor, "Опубликовано (доступно при входе)", n.Enabled, v => n.Enabled = v);
        Select(_editor, "Частота", new[] { "once", "every_login", "daily" }, new[] { "Один раз на игрока", "При каждом входе", "Раз в 24 часа" }, n.Frequency, v => n.Frequency = v);
        Check(_editor, "Показывать галочку «Больше не показывать»", n.AllowDismiss, v => n.AllowDismiss = v);
        Field(_editor, "Порядок (меньше — раньше)", n.Order.ToString(), v => { if (int.TryParse(v, out int x)) n.Order = x; }, 6);
        Field(_editor, "Получатели: пусто — все; иначе UUID через пробел, запятую или новую строку", string.Join("\n", n.Users), v => n.Users = v.Split(new[] { ' ', ',', ';', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.ToLowerInvariant()).Distinct().ToList(), 20000, true);
        var pageBar = new WrapPanel(); _editor.Children.Add(pageBar);
        Button(pageBar, "+ Страница", () => { if (n.Pages.Count < 12) { n.Pages.Add(new NoticePage()); Render(); } return Task.CompletedTask; });
        for (int i = 0; i < n.Pages.Count; i++)
        {
            int index = i; var page = n.Pages[i];
            var section = new StackPanel { Margin = new Thickness(0, 16, 0, 8) }; _editor.Children.Add(section);
            Help(section, $"Страница {i + 1} из {n.Pages.Count}");
            Field(section, "Заголовок страницы (необязательно)", page.Title, v => page.Title = v, 160);
            Field(section, "Текст (простой текст, до 20 000 символов)", page.Text, v => page.Text = v, 20000, true);
            var controls = new WrapPanel(); section.Children.Add(controls);
            Button(controls, "↑ Раньше", () => { if (index > 0) { n.Pages.RemoveAt(index); n.Pages.Insert(index - 1, page); Render(); } return Task.CompletedTask; });
            Button(controls, "Удалить страницу", () => { if (n.Pages.Count > 1) { n.Pages.Remove(page); Render(); } return Task.CompletedTask; });
            Button(controls, "+ Кнопка", () => { if (page.Actions.Count < 4) { page.Actions.Add(new NoticeAction()); Render(); } return Task.CompletedTask; });
            foreach (var a in page.Actions.ToList())
            {
                var action = new StackPanel { Margin = new Thickness(18, 8, 0, 8) }; section.Children.Add(action);
                Field(action, "Надпись кнопки", a.Label, v => a.Label = v, 60);
                Select(action, "Действие", Types, TypeNames, a.Type, v => { a.Type = v; if (v != "link") a.Value = ""; });
                Field(action, "Адрес https:// (только для ссылки)", a.Value, v => a.Value = v, 2048);
                Button(action, "Удалить кнопку", () => { page.Actions.Remove(a); Render(); return Task.CompletedTask; });
            }
        }
        var save = new WrapPanel { Margin = new Thickness(0, 12, 0, 16) }; _editor.Children.Add(save);
        Button(save, "Сохранить", () => SaveAsync(false));
        if (n.Id.Length > 0)
        {
            Button(save, "Опубликовать заново", () => SaveAsync(true));
            Button(save, "Удалить уведомление", async () => { if (Writable() && await Confirm("Удалить уведомление?", "Оно исчезнет из очереди игроков.")) await MutateAsync("admin/launcher-notices/delete", new { expectedRevision = _catalog.Revision, id = n.Id }); });
        }
        var p = _packDraft ??= Clone(_catalog.Pack);
        _editor.Children.Add(new TextBlock { Text = "Серверная сборка", FontSize = 21, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 20, 0, 8) });
        Help(_editor, "Кнопка «Создать» использует эти параметры и свежий каталог обязательных модов. Другая версия игры/загрузчика создаст отдельную сборку. Пустая версия загрузчика — последняя совместимая. Java должна быть установлена у игрока.");
        Check(_editor, "Разрешить создание", p.Enabled, v => p.Enabled = v);
        Field(_editor, "ID сборки (латиница, цифры, дефис)", p.Id, v => p.Id = v, 64);
        Field(_editor, "Название", p.Name, v => p.Name = v, 80);
        Field(_editor, "Minecraft", p.McVersion, v => p.McVersion = v, 40);
        Select(_editor, "Загрузчик", new[] { "neoforge", "fabric", "vanilla" }, new[] { "NeoForge", "Fabric", "Без загрузчика" }, p.Loader, v => p.Loader = v);
        Field(_editor, "Версия загрузчика (необязательно)", p.LoaderVersion, v => p.LoaderVersion = v, 40);
        Button(_editor, "Сохранить параметры сборки", async () => { if (Writable()) await MutateAsync("admin/server-pack", new { expectedRevision = _catalog.Revision, pack = p }); });
    }
    private static void Help(Panel parent, string text) => parent.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 6) });
    private static void Field(Panel parent, string label, string value, Action<string> change, int max, bool multiline = false)
    {
        Help(parent, label);
        var box = new TextBox { Text = value, MaxLength = max, Margin = new Thickness(0, 0, 0, 6), Padding = new Thickness(8), AcceptsReturn = multiline,
            TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap, MinHeight = multiline ? 90 : 34, MaxHeight = multiline ? 240 : 40, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        System.Windows.Automation.AutomationProperties.SetName(box, label);
        box.TextChanged += (_, _) => change(box.Text); parent.Children.Add(box);
    }
    private static void Check(Panel parent, string label, bool value, Action<bool> change)
    {
        var c = new CheckBox { Content = label, IsChecked = value, Margin = new Thickness(0, 8, 0, 8) };
        c.Checked += (_, _) => change(true); c.Unchecked += (_, _) => change(false); parent.Children.Add(c);
    }
    private static void Select(Panel parent, string label, string[] ids, string[] names, string value, Action<string> change)
    {
        Help(parent, label); var box = new ComboBox { ItemsSource = names, SelectedIndex = Array.IndexOf(ids, value), MinHeight = 34 };
        System.Windows.Automation.AutomationProperties.SetName(box, label);
        box.SelectionChanged += (_, _) => { if (box.SelectedIndex >= 0) change(ids[box.SelectedIndex]); }; parent.Children.Add(box);
    }
    private static void Button(Panel parent, string label, Func<Task> click)
    {
        var b = new Button { Content = label, Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 4, 8, 4) };
        b.SetResourceReference(StyleProperty, "GhostButton"); b.Click += async (_, _) => { b.IsEnabled = false; try { await click(); } finally { b.IsEnabled = true; } }; parent.Children.Add(b);
    }
}
