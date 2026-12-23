namespace NingLauncher;

/// <summary>Данные формы «Новый инстанс».</summary>
public sealed class InstanceRequest
{
    public string Name { get; set; } = "";
    public bool External { get; set; }

    // установка
    public string McVersion { get; set; } = "";

    /// <summary>Загрузчик: fabric | neoforge | пусто (без загрузчика).</summary>
    public string Loader { get; set; } = "fabric";

    // внешняя .minecraft
    public string Root { get; set; } = "";
    public string VersionId { get; set; } = "";
}
