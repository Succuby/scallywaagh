using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using ScallyWaagh.Core;

namespace ScallyWaagh.App;

public partial class LibraryViewModel : ObservableObject
{
    readonly MainViewModel _main;
    public ICollectionView View { get; }
    public ObservableCollection<string> Warnings { get; } = [];

    [ObservableProperty] string search = "";
    [ObservableProperty] string summary = "";

    public MainViewModel Main => _main;

    public LibraryViewModel(MainViewModel main)
    {
        _main = main;
        View = CollectionViewSource.GetDefaultView(main.Games);
        View.Filter = o => o is GameRowViewModel g && (Search.Length == 0 || g.Game.Name.Contains(Search, StringComparison.OrdinalIgnoreCase) || g.Game.Source.Contains(Search, StringComparison.OrdinalIgnoreCase));
    }

    partial void OnSearchChanged(string value) => View.Refresh();

    public void Refresh(IReadOnlyList<string> warnings)
    {
        Warnings.Clear();
        foreach (var w in warnings) Warnings.Add(w);
        var games = _main.Games;
        var bySource = games.GroupBy(g => g.Game.Source).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} {g.Count()}");
        Summary = games.Count == 0
            ? "No games found yet. Add a game folder below or in Settings."
            : $"{games.Count} games found · {string.Join(" · ", bySource)}";
        View.Refresh();
    }

    [RelayCommand]
    async Task Rescan() => await _main.ScanGamesAsync();

    [RelayCommand]
    async Task AddGame()
    {
        var dlg = new OpenFolderDialog { Title = "Choose the folder a game is installed in" };
        if (dlg.ShowDialog() != true) return;
        var path = dlg.FolderName;
        var name = Path.GetFileName(path.TrimEnd('\\'));
        var game = new GameInstallation(GameInstallation.MakeId("manual", path), name, path, "Manual");
        _main.S.State.ManualGames.RemoveAll(g => GameInstallation.NormalizePath(g.InstallPath) == GameInstallation.NormalizePath(path));
        _main.S.State.ManualGames.Add(game);
        _main.S.Save();
        await _main.ScanGamesAsync();
    }
}
