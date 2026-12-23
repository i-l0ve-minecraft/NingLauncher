using System.ComponentModel;
using System.Text.Json.Serialization;
using System.Windows.Media;

namespace NingLauncher.Models;

/// <summary>Скин в локальной библиотеке лаунчера.</summary>
public sealed class SkinEntry : INotifyPropertyChanged
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string FileName { get; set; } = "";

    /// <summary>Тонкие руки (slim/Alex) вместо классических (classic/Steve).</summary>
    public bool Slim { get; set; }

    /// <summary>local — загружен пользователем, mojang — скачан с аккаунта, site — с сайта (NSkins).</summary>
    public string Source { get; set; } = "local";

    public DateTime AddedAt { get; set; } = DateTime.UtcNow;

    [JsonIgnore] public string FilePath => Path.Combine(Services.SkinLibrary.Folder, FileName);

    /// <summary>Превью головы для списка (заполняется при загрузке).</summary>
    [JsonIgnore] public ImageSource? Preview { get; set; }

    [JsonIgnore] public byte[]? Bytes { get; set; }

    [JsonIgnore]
    public string SourceLabel => Source switch
    {
        "mojang" => "Mojang",
        "site" => "NingSite",
        _ => "файл",
    };

    [JsonIgnore]
    public string ModelLabel => Slim ? "Slim" : "Classic";

    [JsonIgnore]
    public string SourceAndModel => $"{SourceLabel} · {ModelLabel}";

    private bool _isSelected;

    /// <summary>Подсветка выбранного скина в списке.</summary>
    [JsonIgnore]
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public override string ToString() => Name;
}
