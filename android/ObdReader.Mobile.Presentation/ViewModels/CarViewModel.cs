using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ObdReader.Mobile.Presentation.Driving;

namespace ObdReader.Mobile.Presentation.ViewModels;

public sealed record TileChoice(LiveKey Key, string Name);

public sealed partial class ThemeChoice(CarTheme theme, string name) : ObservableObject
{
    public CarTheme Theme { get; } = theme;

    public string Name { get; } = name;

    [ObservableProperty]
    public partial bool IsSelected { get; internal set; }
}

/// <summary>Más → Auto: los colores del tablero de Android Auto, qué tarjetas lleva y en qué orden.</summary>
public sealed partial class CarViewModel : ObservableObject
{
    public CarViewModel(CarDashboard dashboard)
    {
        Dashboard = dashboard;
        dashboard.ThemeChanged += RefreshTheme;  // también se cambia desde el auto
        RefreshTheme();
        Refresh();
    }

    public CarDashboard Dashboard { get; }

    public IReadOnlyList<ThemeChoice> Themes { get; } =
        [new(CarTheme.Radio, "Según el radio"), new(CarTheme.Light, "Claro"), new(CarTheme.Dark, "Oscuro")];

    [RelayCommand]
    private void SelectTheme(ThemeChoice choice) => Dashboard.Theme = choice.Theme;

    private void RefreshTheme()
    {
        foreach (var choice in Themes)
        {
            choice.IsSelected = choice.Theme == Dashboard.Theme;
        }
    }

    /// <summary>Las que van, en orden.</summary>
    public ObservableCollection<TileChoice> Chosen { get; } = [];

    public ObservableCollection<TileChoice> Others { get; } = [];

    /// <summary>"4 de 6 tarjetas".</summary>
    [ObservableProperty]
    public partial string Count { get; private set; } = string.Empty;

    private bool HasRoom => Dashboard.Tiles.Count < CarDashboard.MaxTiles;

    [RelayCommand(CanExecute = nameof(HasRoom))]
    private void Add(TileChoice tile) => Apply([.. Dashboard.Tiles, tile.Key]);

    [RelayCommand]
    private void Remove(TileChoice tile) => Apply(Dashboard.Tiles.Where(t => t != tile.Key));

    [RelayCommand]
    private void MoveUp(TileChoice tile)
    {
        var tiles = Dashboard.Tiles.ToList();
        int index = tiles.IndexOf(tile.Key);
        if (index > 0)
        {
            (tiles[index - 1], tiles[index]) = (tiles[index], tiles[index - 1]);
            Apply(tiles);
        }
    }

    [RelayCommand]
    private void Restore()
    {
        Dashboard.RestoreTiles();
        Refresh();
    }

    private void Apply(IEnumerable<LiveKey> tiles)
    {
        Dashboard.SetTiles(tiles);
        Refresh();
    }

    private void Refresh()
    {
        Fill(Chosen, Dashboard.Tiles);
        Fill(Others, CarDashboard.Available.Except(Dashboard.Tiles));
        Count = $"{Chosen.Count} de {CarDashboard.MaxTiles} tarjetas";
        AddCommand.NotifyCanExecuteChanged();
    }

    private static void Fill(ObservableCollection<TileChoice> list, IEnumerable<LiveKey> keys)
    {
        list.Clear();
        foreach (var key in keys)
        {
            list.Add(new TileChoice(key, LiveReader.NameOf(key)));
        }
    }
}
