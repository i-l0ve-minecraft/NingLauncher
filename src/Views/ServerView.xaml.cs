using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NingLauncher.Controls;
using NingLauncher.Models;
using NingLauncher.Services;

namespace NingLauncher.Views
{
    public partial class ServerView : UserControl
    {
        private readonly ApiClient _api;
        private List<Season> _allSeasons = new();
        private bool _seasonsLoaded;
        private int _loadToken;

        public event Action<string, string>? ErrorOccurred;

        public ServerView(ApiClient api)
        {
            InitializeComponent();
            _api = api;

            // Список сезонов меняется редко — грузим один раз за жизнь вкладки.
            Loaded += async (_, _) =>
            {
                if (!_seasonsLoaded) await LoadSeasonsListAsync();
            };
        }

        public void RefreshData()
        {
            if (SeasonSelector.SelectedItem is Season selected)
            {
                SeasonSelector_SelectionChanged(SeasonSelector, null!);
            }
        }

        private async Task LoadSeasonsListAsync()
        {
            try
            {
                var seasonsResp = await _api.GetAsync<SeasonsResponse>("seasons");
                _allSeasons = seasonsResp.Seasons;
                _seasonsLoaded = true;

                SeasonSelector.ItemsSource = _allSeasons;

                if (_allSeasons.Count > 0)
                {
                    var defaultSeason = _allSeasons.FirstOrDefault(s => s.Id == seasonsResp.DefaultSeason) ?? _allSeasons[0];
                    SeasonSelector.SelectedItem = defaultSeason;
                }
            }
            catch (Exception ex)
            {
                ErrorOccurred?.Invoke("Ошибка получения списка сезонов", ex.Message);
            }
        }

        private async void SeasonSelector_SelectionChanged(object sender, SelectionChangedEventArgs? e)
        {
            if (SeasonSelector.SelectedItem is not Season selectedShort) return;

            // Новый запрос отменяет предыдущий: при быстром переключении ответы приходили не по порядку.
            int token = ++_loadToken;

            PlayersGrid.ItemsSource = null;
            TimelineList.ItemsSource = null;
            SeasonTitle.Text = selectedShort.Name;
            SeasonDesc.Text = "Загрузка...";

            try
            {
                var fullSeason = await _api.GetAsync<Season>($"seasons/{selectedShort.Id}");
                if (token != _loadToken) return;

                // ОБХОД КЭША: добавляем ?t=время, чтобы сервер отдал свежие данные
                var allPlayers = await _api.GetAsync<List<PlayerProfile>>($"players?t={DateTime.Now.Ticks}");
                if (token != _loadToken) return;

                // Дубликаты ников раньше роняли ToDictionary.
                var playerDict = allPlayers
                    .GroupBy(p => p.Nick, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

                SeasonTitle.Text = fullSeason.Name;
                SeasonDesc.Text = StripHtml(fullSeason.Description ?? "Описание отсутствует");

                var playerCards = new List<PlayerCard>();

                for (int i = 0; i < fullSeason.Players.Count; i++)
                {
                    var card = new PlayerCard();
                    string nick = fullSeason.Players[i];

                    PlayerProfile profile = playerDict.TryGetValue(nick, out var p)
                        ? p
                        : new PlayerProfile { Nick = nick };

                    card.SetPlayer(profile, i + 1, isOnline: false);
                    card.PlayerClicked += ShowPlayerInfo;

                    playerCards.Add(card);
                }

                PlayersGrid.ItemsSource = playerCards;
                TimelineList.ItemsSource = fullSeason.Events.OrderBy(ev => ev.Year).ThenBy(ev => ev.Day);

                await TryLoadKingdomsAsync();
            }
            catch (Exception ex)
            {
                if (token != _loadToken) return;
                SeasonDesc.Text = "Ошибка загрузки данных сезона.";
                ErrorOccurred?.Invoke($"Ошибка загрузки сезона {selectedShort.Id}", ex.Message);
            }
        }

        private async void ShowPlayerInfo(PlayerProfile basicPlayer)
        {
            if (string.IsNullOrEmpty(basicPlayer.Nick)) return;

            try
            {
                var fullPlayer = await _api.GetAsync<PlayerProfile>($"players/{basicPlayer.Nick}");

                var modal = new PlayerModalView(fullPlayer);
                modal.CloseRequested += CloseModal;
                ShowModal(modal);
            }
            catch (Exception ex)
            {
                ErrorOccurred?.Invoke($"Не удалось загрузить профиль {basicPlayer.Nick}", ex.Message);
            }
        }

        private void Event_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (sender is Border border && border.DataContext is SeasonEvent ev)
            {
                if (!ev.Clickable) return;

                var modal = new EventModalView(ev);
                modal.CloseRequested += CloseModal;
                ShowModal(modal);
            }
        }

        private void ShowModal(UserControl content)
        {
            if (Window.GetWindow(this) is MainWindow mainWindow)
            {
                mainWindow.ShowModal(content);
            }
        }

        private void CloseModal()
        {
            if (Window.GetWindow(this) is MainWindow mainWindow)
            {
                mainWindow.CloseModal();
            }
        }

        private async Task TryLoadKingdomsAsync()
        {
            if (KingdomsSection.Visibility == Visibility.Visible) return;

            try
            {
                var kingdoms = await _api.GetAsync<List<Kingdom>>("kingdoms");
                if (kingdoms == null || kingdoms.Count == 0) return;

                KingdomsList.ItemsSource = kingdoms;
                KingdomsSection.Visibility = Visibility.Visible;
            }
            catch (ApiException ex) when (ex.StatusCode == 404) { }
            catch (Exception ex) { Log.Error(ex); }
        }

        private string StripHtml(string html)
        {
            if (string.IsNullOrEmpty(html)) return "";
            return System.Text.RegularExpressions.Regex.Replace(html, "<.*?>", string.Empty);
        }

        private class SeasonsResponse
        {
            public string DefaultSeason { get; set; } = "";
            public List<Season> Seasons { get; set; } = new();
        }
    }
}