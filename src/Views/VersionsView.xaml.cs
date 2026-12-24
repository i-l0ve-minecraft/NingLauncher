using System;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NingLauncher.Models;
using NingLauncher.Services;

namespace NingLauncher.Views;

public partial class VersionsView : UserControl
{
    private readonly ObservableCollection<Instance> _instances;
    private readonly ApiClient _api;

    public event Action? AddInstanceRequested;
    public event Action? ServerPackRequested;
    private void ServerPack_Click(object sender, RoutedEventArgs e) => ServerPackRequested?.Invoke();
    public event Action<Instance>? DeleteInstanceRequested;
    public event Action<Instance>? InstanceSelected;
    public event Action<Instance>? CloneRequested;
    public event Action<Instance>? ExportRequested;
    public event Action? ImportRequested;
    public event Action? TrashRequested;
    public event Action? DiscoverRequested;
    public event Action<Instance>? ShortcutRequested;
    private void Discover_Click(object sender, RoutedEventArgs e) => DiscoverRequested?.Invoke();
    private void Shortcut_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: Instance instance }) { e.Handled = true; ShortcutRequested?.Invoke(instance); }
    }

    public VersionsView(ObservableCollection<Instance> instances, ApiClient api)
    {
        InitializeComponent();
        _instances = instances;
        _api = api;
        InstanceList.ItemsSource = _instances;
    }

    public void UpdateListState()
    {
        EmptyText.Visibility = _instances.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        _ = UpdateSizesAsync();
    }

    private bool _sizesBusy;

    /// <summary>Считает занятое место по инстансам в фоне и обновляет плитки.</summary>
    private async Task UpdateSizesAsync()
    {
        if (_sizesBusy) return;
        _sizesBusy = true;

        try
        {
            foreach (var instance in _instances.ToList())
            {
                var bytes = await System.Threading.Tasks.Task.Run(() => InstanceStore.GetSizeBytes(instance));
                instance.SizeText = InstancePack.SizeTextOf(bytes);
            }

            System.Windows.Data.CollectionViewSource.GetDefaultView(_instances).Refresh();
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
        finally
        {
            _sizesBusy = false;
        }
    }

    private void AddInstance_Click(object sender, RoutedEventArgs e) => AddInstanceRequested?.Invoke();

    /// <summary>Корзина открывается модальным окном внутри приложения.</summary>
    private void OpenTrash_Click(object sender, RoutedEventArgs e) => TrashRequested?.Invoke();

    private void Import_Click(object sender, RoutedEventArgs e) => ImportRequested?.Invoke();

    private void Clone_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: Instance instance })
        {
            e.Handled = true;
            CloneRequested?.Invoke(instance);
        }
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: Instance instance })
        {
            e.Handled = true;
            ExportRequested?.Invoke(instance);
        }
    }

    private void DeleteInstance_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is Instance instance)
        {
            e.Handled = true; // Останавливаем клик, чтобы не открылся инстанс
            DeleteInstanceRequested?.Invoke(instance);
        }
    }

    private void Instance_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement el && el.DataContext is Instance instance)
        {
            InstanceSelected?.Invoke(instance);
        }
    }
}