namespace Monitaris.Server.Components.Devices;

/// <summary>Modos da tela Dispositivos.</summary>
public static class DevicesView
{
    public const string Cards = "cards";
    public const string Inventory = "inventory";
    public const string Diagnostics = "diagnostics";
    public const string Map = "map";
}

/// <summary>Visualizações do modo Cartões.</summary>
public static class DeviceCardLayouts
{
    public const string Grid = "grid";
    public const string Compact = "compact";
    public const string List = "list";

    public static readonly (string Key, string Label, string Icon)[] All =
    [
        (Grid, "Cartões", "fa-solid fa-grip"),
        (Compact, "Compacto", "fa-solid fa-table-cells"),
        (List, "Lista", "fa-solid fa-list")
    ];

    public static string Normalize(string? value) => value is Compact or List ? value : Grid;
}
