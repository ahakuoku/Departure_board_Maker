using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DepartureBoardSimulator.Models;
using DepartureBoardSimulator.Services;
using Microsoft.Win32;

namespace DepartureBoardSimulator;

public partial class MainWindow : Window
{
    private BoardProject _project = CreateStarterProject();
    private readonly SimulationClock _clock = new();
    private readonly DispatcherTimer _timer;
    private readonly List<BindingOption> _bindingOptions =
    [
        new(TileContentSource.StaticText, "固定文字"),
        new(TileContentSource.DepartureTime, "発時刻"),
        new(TileContentSource.TrainType, "列車種別"),
        new(TileContentSource.Destination, "行先"),
        new(TileContentSource.Platform, "番線"),
        new(TileContentSource.TrainNumber, "列車番号"),
        new(TileContentSource.TrainName, "列車名"),
        new(TileContentSource.Summary, "発時刻・種別・行先")
    ];
    private OudiaDocument? _oudia;
    private string? _projectPath;
    private bool _isEditing = true;
    private CellAddress? _selectionStart;
    private CellAddress? _selectionEnd;

    public MainWindow()
    {
        InitializeComponent();
        ContentSourceCombo.ItemsSource = _bindingOptions;
        ContentSourceCombo.SelectedIndex = 0;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) =>
        {
            _clock.Tick();
            ClockText.Text = _clock.Current.ToString("HH:mm:ss");
            if (!_isEditing) RenderCurrentScene();
        };
        _timer.Start();
        RefreshAll();
    }

    private void RefreshAll(BoardScene? selectedScene = null)
    {
        EnsureDimensions();
        ClockText.Text = _clock.Current.ToString("HH:mm:ss");
        SceneList.ItemsSource = null;
        SceneList.ItemsSource = _project.Scenes;
        RuleList.ItemsSource = _project.Rules;
        SceneList.SelectedItem = selectedScene ?? _project.Scenes.FirstOrDefault();
        RenderCurrentScene();
        UpdateCellEditor();
    }

    private BoardScene? CurrentScene => SceneList.SelectedItem as BoardScene
        ?? (_isEditing ? _project.Scenes.FirstOrDefault() : _clock.GetActiveScene(_project) ?? _project.Scenes.FirstOrDefault());

    private void RenderCurrentScene() => Render(CurrentScene);

    private void Render(BoardScene? scene)
    {
        BoardGrid.Children.Clear();
        BoardGrid.RowDefinitions.Clear();
        BoardGrid.ColumnDefinitions.Clear();
        EnsureDimensions();

        for (var row = 0; row < _project.Rows; row++)
            BoardGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(_project.RowHeights[row]), MinHeight = 24 });
        for (var column = 0; column < _project.Columns; column++)
            BoardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(_project.ColumnWidths[column]), MinWidth = 32 });

        if (_isEditing)
        {
            for (var row = 0; row < _project.Rows; row++)
            for (var column = 0; column < _project.Columns; column++)
            {
                var address = new CellAddress(row, column);
                var cell = new Border
                {
                    Tag = address,
                    Background = IsSelected(address) ? new SolidColorBrush(Color.FromArgb(80, 33, 150, 243)) : Brushes.Transparent,
                    BorderBrush = new SolidColorBrush(Color.FromRgb(70, 70, 70)),
                    BorderThickness = new Thickness(1)
                };
                cell.MouseLeftButtonDown += Cell_MouseLeftButtonDown;
                Grid.SetRow(cell, row);
                Grid.SetColumn(cell, column);
                BoardGrid.Children.Add(cell);
            }
        }

        foreach (var tile in scene?.Tiles.Where(IsTileInBounds).OrderBy(tile => tile.Layer) ?? Enumerable.Empty<BoardTile>())
        {
            var visual = CreateTileVisual(tile);
            Grid.SetRow(visual, tile.Row);
            Grid.SetColumn(visual, tile.Column);
            Grid.SetRowSpan(visual, Math.Min(tile.RowSpan, _project.Rows - tile.Row));
            Grid.SetColumnSpan(visual, Math.Min(tile.ColumnSpan, _project.Columns - tile.Column));
            Panel.SetZIndex(visual, 10 + tile.Layer);
            BoardGrid.Children.Add(visual);
        }

        if (_isEditing) AddGridSplitters();
    }

    private Border CreateTileVisual(BoardTile tile)
    {
        var selected = SelectedBounds is { } bounds && Intersects(tile, bounds);
        var border = new Border
        {
            Tag = new CellAddress(tile.Row, tile.Column),
            Background = ToBrush(tile.BackgroundColor, Brushes.Black),
            BorderBrush = selected ? Brushes.DeepSkyBlue : (_isEditing ? Brushes.DimGray : Brushes.Black),
            BorderThickness = new Thickness(selected ? 3 : 1),
            ClipToBounds = true
        };
        border.MouseLeftButtonDown += Cell_MouseLeftButtonDown;
        var layers = new Grid();

        if (!string.IsNullOrWhiteSpace(tile.ImagePath) && File.Exists(tile.ImagePath))
        {
            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.UriSource = new Uri(tile.ImagePath, UriKind.Absolute);
                bitmap.EndInit();
                var image = new Image { Source = bitmap, Stretch = Stretch.Fill };
                RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
                layers.Children.Add(image);
            }
            catch { /* 壊れた画像でも編集画面全体は表示する */ }
        }

        var text = TileContentResolver.Resolve(tile, _project.Departures, _clock.Current.TimeOfDay);
        if (!string.IsNullOrEmpty(text))
        {
            layers.Children.Add(new TextBlock
            {
                Text = text,
                Foreground = ToBrush(tile.TextColor, Brushes.Orange),
                FontSize = Math.Max(6, tile.FontSize),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(4)
            });
        }
        border.Child = layers;
        return border;
    }

    private void AddGridSplitters()
    {
        for (var column = 0; column < _project.Columns - 1; column++)
        {
            var splitter = new GridSplitter
            {
                Width = 6,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Stretch,
                Background = Brushes.Transparent,
                ResizeDirection = GridResizeDirection.Columns,
                ResizeBehavior = GridResizeBehavior.CurrentAndNext,
                ShowsPreview = false,
                Tag = "Column"
            };
            splitter.DragCompleted += GridSplitter_DragCompleted;
            Grid.SetColumn(splitter, column);
            Grid.SetRowSpan(splitter, _project.Rows);
            Panel.SetZIndex(splitter, 1000);
            BoardGrid.Children.Add(splitter);
        }
        for (var row = 0; row < _project.Rows - 1; row++)
        {
            var splitter = new GridSplitter
            {
                Height = 6,
                VerticalAlignment = VerticalAlignment.Bottom,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Background = Brushes.Transparent,
                ResizeDirection = GridResizeDirection.Rows,
                ResizeBehavior = GridResizeBehavior.CurrentAndNext,
                ShowsPreview = false,
                Tag = "Row"
            };
            splitter.DragCompleted += GridSplitter_DragCompleted;
            Grid.SetRow(splitter, row);
            Grid.SetColumnSpan(splitter, _project.Columns);
            Panel.SetZIndex(splitter, 1000);
            BoardGrid.Children.Add(splitter);
        }
    }

    private void GridSplitter_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        for (var row = 0; row < _project.Rows; row++)
            _project.RowHeights[row] = Math.Max(24, BoardGrid.RowDefinitions[row].ActualHeight);
        for (var column = 0; column < _project.Columns; column++)
            _project.ColumnWidths[column] = Math.Max(32, BoardGrid.ColumnDefinitions[column].ActualWidth);
    }

    private void Cell_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!_isEditing || sender is not FrameworkElement { Tag: CellAddress address }) return;
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0 && _selectionStart is not null)
            _selectionEnd = address;
        else
            _selectionStart = _selectionEnd = address;
        UpdateCellEditor();
        RenderCurrentScene();
        e.Handled = true;
    }

    private void UpdateCellEditor()
    {
        CellEditorPanel.IsEnabled = _isEditing && _selectionStart is not null;
        if (_selectionStart is null)
        {
            SelectionText.Text = "セルを選択してください";
            return;
        }
        var bounds = SelectedBounds!.Value;
        SelectionText.Text = bounds.Row1 == bounds.Row2 && bounds.Column1 == bounds.Column2
            ? $"{bounds.Row1 + 1}行 {bounds.Column1 + 1}列"
            : $"{bounds.Row1 + 1}行{bounds.Column1 + 1}列 ～ {bounds.Row2 + 1}行{bounds.Column2 + 1}列";
        var tile = FindTileContaining(CurrentScene, _selectionStart.Value);
        ContentSourceCombo.SelectedItem = _bindingOptions.First(option => option.Source == (tile?.ContentSource ?? TileContentSource.StaticText));
        DepartureOffsetBox.Text = (tile?.DepartureOffset ?? 0).ToString();
        StaticTextBox.Text = tile?.Text ?? "";
        PrefixBox.Text = tile?.Prefix ?? "";
        SuffixBox.Text = tile?.Suffix ?? "";
        FontSizeBox.Text = (tile?.FontSize ?? 28).ToString("0.##");
        LayerBox.Text = (tile?.Layer ?? 0).ToString();
        TextColorBox.Text = tile?.TextColor ?? "#FFFFA000";
        BackgroundColorBox.Text = tile?.BackgroundColor ?? "#FF000000";
        ImagePathBox.Text = tile?.ImagePath ?? "";
    }

    private void ApplyCellProperties_Click(object sender, RoutedEventArgs e)
    {
        var scene = CurrentScene;
        if (scene is null || SelectedBounds is not { } bounds) return;
        var address = new CellAddress(bounds.Row1, bounds.Column1);
        var tile = FindTileContaining(scene, address);
        if (tile is null)
        {
            tile = new BoardTile { Row = address.Row, Column = address.Column };
            scene.Tiles.Add(tile);
        }
        tile.ContentSource = (ContentSourceCombo.SelectedItem as BindingOption)?.Source ?? TileContentSource.StaticText;
        tile.DepartureOffset = int.TryParse(DepartureOffsetBox.Text, out var offset) ? Math.Max(0, offset) : 0;
        tile.Text = StaticTextBox.Text;
        tile.Prefix = PrefixBox.Text;
        tile.Suffix = SuffixBox.Text;
        tile.FontSize = double.TryParse(FontSizeBox.Text, out var fontSize) ? Math.Max(6, fontSize) : 28;
        tile.Layer = int.TryParse(LayerBox.Text, out var layer) ? layer : 0;
        tile.TextColor = NormalizeColor(TextColorBox.Text, "#FFFFA000");
        tile.BackgroundColor = NormalizeColor(BackgroundColorBox.Text, "#FF000000");
        tile.ImagePath = string.IsNullOrWhiteSpace(ImagePathBox.Text) ? null : ImagePathBox.Text;
        RenderCurrentScene();
    }

    private void BrowseImage_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "画像 (*.png;*.jpg;*.jpeg;*.bmp;*.gif)|*.png;*.jpg;*.jpeg;*.bmp;*.gif|すべてのファイル (*.*)|*.*" };
        if (dialog.ShowDialog() == true) ImagePathBox.Text = dialog.FileName;
    }

    private void ClearImage_Click(object sender, RoutedEventArgs e) => ImagePathBox.Text = "";

    private void MergeCells_Click(object sender, RoutedEventArgs e)
    {
        var scene = CurrentScene;
        if (scene is null || SelectedBounds is not { } bounds) return;
        var anchor = BoardLayoutService.Merge(scene, bounds.Row1, bounds.Column1, bounds.Row2, bounds.Column2, out var error);
        if (anchor is null)
        {
            if (error.Length > 0) MessageBox.Show(error, "セル結合", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        _selectionStart = new CellAddress(bounds.Row1, bounds.Column1);
        _selectionEnd = new CellAddress(bounds.Row2, bounds.Column2);
        UpdateCellEditor();
        RenderCurrentScene();
    }

    private void UnmergeCell_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentScene is not { } scene || _selectionStart is null) return;
        var tile = FindTileContaining(scene, _selectionStart.Value);
        if (tile is null) return;
        BoardLayoutService.Unmerge(scene, _selectionStart.Value.Row, _selectionStart.Value.Column);
        _selectionStart = _selectionEnd = new CellAddress(tile.Row, tile.Column);
        UpdateCellEditor();
        RenderCurrentScene();
    }

    private void AddRow_Click(object sender, RoutedEventArgs e)
    {
        _project.Rows++;
        _project.RowHeights.Add(96);
        RenderCurrentScene();
    }

    private void RemoveRow_Click(object sender, RoutedEventArgs e)
    {
        BoardLayoutService.RemoveLastRow(_project);
        ClearSelectionAndRender();
    }

    private void AddColumn_Click(object sender, RoutedEventArgs e)
    {
        _project.Columns++;
        _project.ColumnWidths.Add(180);
        RenderCurrentScene();
    }

    private void RemoveColumn_Click(object sender, RoutedEventArgs e)
    {
        BoardLayoutService.RemoveLastColumn(_project);
        ClearSelectionAndRender();
    }

    private void ToggleEditMode_Click(object sender, RoutedEventArgs e)
    {
        _isEditing = !_isEditing;
        EditModeButton.Content = _isEditing ? "プレビューへ" : "編集へ戻る";
        CellEditorPanel.IsEnabled = _isEditing && _selectionStart is not null;
        RenderCurrentScene();
    }

    private void NewProject_Click(object sender, RoutedEventArgs e)
    {
        _project = CreateStarterProject();
        _projectPath = null;
        _oudia = null;
        ClearOudiaControls();
        _selectionStart = _selectionEnd = null;
        RefreshAll();
    }

    private async void OpenProject_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "発車標プロジェクト (*.dbs)|*.dbs|JSON (*.json)|*.json" };
        if (dialog.ShowDialog() != true) return;
        try
        {
            _project = await ProjectStore.LoadAsync(dialog.FileName);
            _projectPath = dialog.FileName;
            _selectionStart = _selectionEnd = null;
            RefreshAll();
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "読み込みエラー", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private async void SaveProject_Click(object sender, RoutedEventArgs e)
    {
        var path = _projectPath;
        if (path is null)
        {
            var dialog = new SaveFileDialog { Filter = "発車標プロジェクト (*.dbs)|*.dbs", FileName = "board.dbs" };
            if (dialog.ShowDialog() != true) return;
            path = dialog.FileName;
        }
        await ProjectStore.SaveAsync(path, _project);
        _projectPath = path;
    }

    private async void ImportOudia_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "OuDiaSecondV2 ファイルを選択", Filter = "OuDiaSecond V2 (*.oud2)|*.oud2" };
        if (dialog.ShowDialog() != true) return;
        try
        {
            _oudia = await new OudiaSecondV2Importer().ImportAsync(dialog.FileName);
            DiagramCombo.ItemsSource = _oudia.Diagrams.Select(item => item.Name).ToList();
            StationCombo.ItemsSource = _oudia.Stations.Select(item => item.Name).ToList();
            DirectionCombo.ItemsSource = new[] { "下り", "上り" };
            DiagramCombo.SelectedIndex = 0;
            StationCombo.SelectedIndex = 0;
            DirectionCombo.SelectedIndex = 0;
            ApplyOudiaSelection();
        }
        catch (Exception ex) { MessageBox.Show(ex.Message, "読み込みエラー", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private void OudiaSelection_Changed(object sender, SelectionChangedEventArgs e) => ApplyOudiaSelection();

    private void ApplyOudiaSelection()
    {
        if (_oudia is null || DiagramCombo.SelectedItem is not string diagram ||
            StationCombo.SelectedIndex < 0 || DirectionCombo.SelectedItem is not string directionLabel) return;
        var direction = directionLabel == "上り" ? "Nobori" : "Kudari";
        _project.Departures = _oudia.GetDepartures(diagram, StationCombo.SelectedIndex, direction).ToList();
        var board = _project.Scenes.FirstOrDefault(scene => scene.IsDepartureBoard);
        if (board is null)
        {
            board = new BoardScene { Name = "時刻表表示", IsDepartureBoard = true };
            _project.Scenes.Add(board);
        }
        if (board.Tiles.Count == 0) CreateDepartureBoardTemplate(board);
        ImportSummary.Text = $"{_oudia.RouteName} / {diagram} / {StationCombo.SelectedItem} / {directionLabel} / {_project.Departures.Count}本";
        _selectionStart = _selectionEnd = null;
        RefreshAll(board);
    }

    private void AddScene_Click(object sender, RoutedEventArgs e)
    {
        var scene = new BoardScene { Name = $"シーン {_project.Scenes.Count + 1}" };
        _project.Scenes.Add(scene);
        _selectionStart = _selectionEnd = null;
        RefreshAll(scene);
    }

    private void SceneList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _selectionStart = _selectionEnd = null;
        UpdateCellEditor();
        RenderCurrentScene();
    }

    private void ToggleClock_Click(object sender, RoutedEventArgs e) => _clock.Toggle();

    private void CreateDepartureBoardTemplate(BoardScene scene)
    {
        while (_project.Rows < 3) { _project.Rows++; _project.RowHeights.Add(96); }
        while (_project.Columns < 4) { _project.Columns++; _project.ColumnWidths.Add(180); }
        _project.ColumnWidths[0] = 105;
        _project.ColumnWidths[1] = 135;
        _project.ColumnWidths[2] = 300;
        _project.ColumnWidths[3] = 110;
        for (var row = 0; row < 3; row++)
        {
            scene.Tiles.Add(new BoardTile { Row = row, Column = 0, ContentSource = TileContentSource.DepartureTime, DepartureOffset = row });
            scene.Tiles.Add(new BoardTile { Row = row, Column = 1, ContentSource = TileContentSource.TrainType, DepartureOffset = row, FontSize = 24 });
            scene.Tiles.Add(new BoardTile { Row = row, Column = 2, ContentSource = TileContentSource.Destination, DepartureOffset = row });
            scene.Tiles.Add(new BoardTile { Row = row, Column = 3, ContentSource = TileContentSource.Platform, DepartureOffset = row, Suffix = "番線", FontSize = 24 });
        }
    }

    private static BoardProject CreateStarterProject()
    {
        var normal = new BoardScene
        {
            Name = "通常表示",
            Tiles =
            [
                new() { Row = 0, Column = 0, Text = "次の列車", ColumnSpan = 2 },
                new() { Row = 1, Column = 0, Text = "10:15  急行  新宿", ColumnSpan = 2 },
                new() { Row = 2, Column = 0, Text = "2番線", ColumnSpan = 2 }
            ]
        };
        return new BoardProject
        {
            Scenes = [normal],
            Rules = [new() { Start = new TimeOnly(0, 0), End = new TimeOnly(23, 59), SceneId = normal.Id }]
        };
    }

    private void EnsureDimensions()
    {
        _project.Rows = Math.Max(1, _project.Rows);
        _project.Columns = Math.Max(1, _project.Columns);
        while (_project.RowHeights.Count < _project.Rows) _project.RowHeights.Add(96);
        while (_project.ColumnWidths.Count < _project.Columns) _project.ColumnWidths.Add(180);
        if (_project.RowHeights.Count > _project.Rows) _project.RowHeights.RemoveRange(_project.Rows, _project.RowHeights.Count - _project.Rows);
        if (_project.ColumnWidths.Count > _project.Columns) _project.ColumnWidths.RemoveRange(_project.Columns, _project.ColumnWidths.Count - _project.Columns);
    }

    private void ClearSelectionAndRender()
    {
        _selectionStart = _selectionEnd = null;
        UpdateCellEditor();
        RenderCurrentScene();
    }

    private void ClearOudiaControls()
    {
        DiagramCombo.ItemsSource = null;
        StationCombo.ItemsSource = null;
        DirectionCombo.ItemsSource = null;
        ImportSummary.Text = "";
    }

    private BoardTile? FindTileContaining(BoardScene? scene, CellAddress address) => scene?.Tiles
        .Where(tile => address.Row >= tile.Row && address.Row < tile.Row + tile.RowSpan &&
                       address.Column >= tile.Column && address.Column < tile.Column + tile.ColumnSpan)
        .OrderByDescending(tile => tile.Layer).FirstOrDefault();

    private SelectionBounds? SelectedBounds => _selectionStart is null || _selectionEnd is null ? null : new SelectionBounds(
        Math.Min(_selectionStart.Value.Row, _selectionEnd.Value.Row),
        Math.Min(_selectionStart.Value.Column, _selectionEnd.Value.Column),
        Math.Max(_selectionStart.Value.Row, _selectionEnd.Value.Row),
        Math.Max(_selectionStart.Value.Column, _selectionEnd.Value.Column));

    private bool IsSelected(CellAddress address) => SelectedBounds is { } bounds &&
        address.Row >= bounds.Row1 && address.Row <= bounds.Row2 &&
        address.Column >= bounds.Column1 && address.Column <= bounds.Column2;

    private bool IsTileInBounds(BoardTile tile) => tile.Row >= 0 && tile.Row < _project.Rows && tile.Column >= 0 && tile.Column < _project.Columns;

    private static bool Intersects(BoardTile tile, SelectionBounds bounds) =>
        tile.Row <= bounds.Row2 && tile.Row + tile.RowSpan - 1 >= bounds.Row1 &&
        tile.Column <= bounds.Column2 && tile.Column + tile.ColumnSpan - 1 >= bounds.Column1;

    private static Brush ToBrush(string value, Brush fallback)
    {
        try { return (Brush)new BrushConverter().ConvertFromString(value)!; }
        catch { return fallback; }
    }

    private static string NormalizeColor(string value, string fallback)
    {
        try { return ((SolidColorBrush)new BrushConverter().ConvertFromString(value)!).Color.ToString(); }
        catch { return fallback; }
    }

    private readonly record struct CellAddress(int Row, int Column);
    private readonly record struct SelectionBounds(int Row1, int Column1, int Row2, int Column2);
    private sealed record BindingOption(TileContentSource Source, string Label);
}
