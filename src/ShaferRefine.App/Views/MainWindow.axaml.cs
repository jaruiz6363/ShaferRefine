using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using ShaferRefine.App.ViewModels;

namespace ShaferRefine.App.Views;

public partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();

    private MainViewModel Vm => (MainViewModel)DataContext!;

    private void ExitClick(object? sender, RoutedEventArgs e) => Close();

    private async void ExportTopClick(object? sender, RoutedEventArgs e) => await Vm.ExportAsync(Vm.TopRows());

    private async void ExportSelectedClick(object? sender, RoutedEventArgs e)
    {
        var grid = Vm.ResultsTab switch { MainViewModel.RefinedTab => RefinedGrid, MainViewModel.ColorTab => ColorGrid, _ => LayoutGrid };
        await Vm.ExportAsync(grid.SelectedItems.Cast<object>());
    }

    private async void SaveTableClick(object? sender, RoutedEventArgs e)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save the table as CSV",
            SuggestedFileName = Vm.TableFileName,
            DefaultExtension = "csv",
            FileTypeChoices = new[] { new FilePickerFileType("CSV") { Patterns = new[] { "*.csv" } } },
        });
        if (file?.TryGetLocalPath() is { } path) Vm.SaveTable(path);
    }

    private async void BrowseOutputClick(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Output folder" });
        if (folders.FirstOrDefault()?.TryGetLocalPath() is { } path) Vm.OutputFolder = path;
    }

    private void OpenFolderClick(object? sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(Vm.OutputFolder);
        string opener = OperatingSystem.IsWindows() ? "explorer.exe" : OperatingSystem.IsMacOS() ? "open" : "xdg-open";
        Process.Start(new ProcessStartInfo(opener, $"\"{Vm.OutputFolder}\"") { UseShellExecute = false });
    }

    /// <summary>Opens the user guide: the one beside the program as the packages install it, or, run from source, the
    /// repository's.</summary>
    private void UserGuideClick(object? sender, RoutedEventArgs e)
    {
        string? guide = null;
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null && guide is null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "docs", "USER_GUIDE.md"))) guide = Path.Combine(dir.FullName, "docs", "USER_GUIDE.md");
        if (guide is null) { Vm.StatusText = "The user guide, docs/USER_GUIDE.md, is not beside the program."; return; }
        try { Process.Start(new ProcessStartInfo(guide) { UseShellExecute = true }); }
        catch (Exception ex) { Vm.StatusText = $"Could not open the user guide ({guide}): {ex.Message}"; }
    }

    private async void AboutClick(object? sender, RoutedEventArgs e)
    {
        var version = typeof(MainViewModel).Assembly.GetName().Version;
        var about = new Window
        {
            Title = "About ShaferRefine", Width = 520, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
            Content = new TextBlock
            {
                Margin = new Avalonia.Thickness(20), TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                Text = $"ShaferRefine {version?.ToString(3)}\n\nLens synthesis by surface order, after D. Shafer, \"Simple method for designing lenses,\" "
                       + "Proc. SPIE 237 (1980): every surface concentric about the chief ray or aplanatic for the marginal ray, color by "
                       + "buried surfaces. Every layout of air-spaced singlets is optimized with model glasses, then the best are given real "
                       + "glasses and their color corrected. Then the best are refined: their radii are freed from the rules, a step at "
                       + "a time, and optimized on the real-ray spot.\n\nAnalyzed on AberrationCalculator.\n\nCopyright (c) 2026 Javier A Ruiz. MIT license.",
            },
        };
        await about.ShowDialog(this);
    }
}
