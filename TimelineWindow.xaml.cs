using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using DepartureBoardSimulator.Models;

namespace DepartureBoardSimulator;

public partial class TimelineWindow : Window
{
    private readonly BoardProject _project;
    private readonly Action _beforeChange;
    private readonly Action _changed;
    private readonly List<TriggerOption> _triggers =
    [
        new(SceneTriggerType.TimeRange, "時刻範囲"),
        new(SceneTriggerType.RelativeToDeparture, "発車時刻基準")
    ];
    private bool _updating;

    public TimelineWindow(BoardProject project, Action beforeChange, Action changed)
    {
        InitializeComponent();
        _project = project;
        _beforeChange = beforeChange;
        _changed = changed;
        TriggerCombo.ItemsSource = _triggers;
        SceneCombo.ItemsSource = _project.Scenes;
        RefreshRules();
        Loaded += (_, _) => DrawTimelines();
    }

    private void RefreshRules(DisplayRule? selected = null)
    {
        TimelineRuleList.ItemsSource = null;
        TimelineRuleList.ItemsSource = _project.Rules;
        TimelineRuleList.SelectedItem = selected ?? _project.Rules.FirstOrDefault();
        DrawTimelines();
    }

    private void TimelineRuleList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _updating = true;
        var rule = TimelineRuleList.SelectedItem as DisplayRule;
        EditorPanel.IsEnabled = rule is not null;
        if (rule is not null)
        {
            EnabledCheck.IsChecked = rule.Enabled;
            NameBox.Text = rule.Name;
            SceneCombo.SelectedItem = _project.Scenes.FirstOrDefault(scene => scene.Id == rule.SceneId);
            TriggerCombo.SelectedItem = _triggers.First(option => option.TriggerType == rule.TriggerType);
            StartTimeSlider.Value = rule.Start.ToTimeSpan().TotalSeconds;
            EndTimeSlider.Value = rule.End.ToTimeSpan().TotalSeconds;
            RelativeStartSlider.Value = Math.Clamp(rule.RelativeStartSeconds, -3600, 3600);
            RelativeEndSlider.Value = Math.Clamp(rule.RelativeEndSeconds, -3600, 3600);
            DepartureOffsetBox.Text = rule.DepartureOffset.ToString();
            PriorityBox.Text = rule.Priority.ToString();
        }
        _updating = false;
        UpdateRangeLabels();
        UpdateConditionPanels();
    }

    private void TriggerCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_updating) UpdateConditionPanels();
    }

    private void TimelineSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_updating && IsInitialized) UpdateRangeLabels();
    }

    private void UpdateConditionPanels()
    {
        var trigger = (TriggerCombo.SelectedItem as TriggerOption)?.TriggerType ?? SceneTriggerType.TimeRange;
        ClockRangePanel.Visibility = trigger == SceneTriggerType.TimeRange ? Visibility.Visible : Visibility.Collapsed;
        RelativeRangePanel.Visibility = trigger == SceneTriggerType.RelativeToDeparture ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateRangeLabels()
    {
        ClockRangeText.Text = $"{FormatSeconds(StartTimeSlider.Value)} ～ {FormatSeconds(EndTimeSlider.Value)}";
        RelativeRangeText.Text = $"{RelativeStartSlider.Value:0}秒 ～ {RelativeEndSlider.Value:0}秒";
    }

    private void AddRule_Click(object sender, RoutedEventArgs e)
    {
        var scene = SceneCombo.SelectedItem as BoardScene ?? _project.Scenes.FirstOrDefault();
        if (scene is null) return;
        _beforeChange();
        var rule = new DisplayRule
        {
            Name = $"表示ルール {_project.Rules.Count + 1}",
            SceneId = scene.Id,
            Start = new TimeOnly(0, 0), End = new TimeOnly(0, 0)
        };
        _project.Rules.Add(rule);
        _changed();
        RefreshRules(rule);
    }

    private void DeleteRule_Click(object sender, RoutedEventArgs e)
    {
        if (TimelineRuleList.SelectedItem is not DisplayRule rule) return;
        _beforeChange();
        _project.Rules.Remove(rule);
        _changed();
        RefreshRules();
    }

    private void ApplyRule_Click(object sender, RoutedEventArgs e)
    {
        if (TimelineRuleList.SelectedItem is not DisplayRule rule || SceneCombo.SelectedItem is not BoardScene scene ||
            TriggerCombo.SelectedItem is not TriggerOption trigger) return;
        _beforeChange();
        rule.Enabled = EnabledCheck.IsChecked == true;
        rule.Name = string.IsNullOrWhiteSpace(NameBox.Text) ? "表示ルール" : NameBox.Text.Trim();
        rule.SceneId = scene.Id;
        rule.TriggerType = trigger.TriggerType;
        rule.Start = TimeOnly.FromTimeSpan(TimeSpan.FromSeconds(Math.Round(StartTimeSlider.Value)));
        rule.End = TimeOnly.FromTimeSpan(TimeSpan.FromSeconds(Math.Round(EndTimeSlider.Value)));
        rule.RelativeStartSeconds = (int)Math.Round(Math.Min(RelativeStartSlider.Value, RelativeEndSlider.Value));
        rule.RelativeEndSeconds = (int)Math.Round(Math.Max(RelativeStartSlider.Value, RelativeEndSlider.Value));
        rule.DepartureOffset = int.TryParse(DepartureOffsetBox.Text, out var offset) ? Math.Max(0, offset) : 0;
        rule.Priority = int.TryParse(PriorityBox.Text, out var priority) ? priority : 0;
        _changed();
        RefreshRules(rule);
    }

    private void TimelineCanvas_SizeChanged(object sender, SizeChangedEventArgs e) => DrawTimelines();

    private void DrawTimelines()
    {
        if (!IsLoaded) return;
        DrawAxis(ClockCanvas, 24, value => $"{value:00}:00");
        DrawAxis(RelativeCanvas, 12, value => $"{value * 100 - 600:+0;-0;0}s");
        DrawClockRules();
        DrawRelativeRules();
    }

    private static void DrawAxis(Canvas canvas, int divisions, Func<int, string> label)
    {
        canvas.Children.Clear();
        var width = Math.Max(1, canvas.ActualWidth);
        for (var index = 0; index <= divisions; index++)
        {
            var x = width * index / divisions;
            var line = new Line { X1 = x, X2 = x, Y1 = 20, Y2 = canvas.Height, Stroke = new SolidColorBrush(Color.FromRgb(55, 55, 55)), StrokeThickness = 1 };
            canvas.Children.Add(line);
            if (index == divisions) continue;
            var text = new TextBlock { Text = label(index), Foreground = Brushes.Gray, FontSize = 10 };
            Canvas.SetLeft(text, x + 2); Canvas.SetTop(text, 2); canvas.Children.Add(text);
        }
    }

    private void DrawClockRules()
    {
        var rules = _project.Rules.Where(rule => rule.TriggerType == SceneTriggerType.TimeRange).ToList();
        ClockCanvas.Height = Math.Max(80, 28 + rules.Count * 28);
        for (var index = 0; index < rules.Count; index++)
        {
            var rule = rules[index];
            var start = rule.Start.ToTimeSpan().TotalSeconds / 86400;
            var end = rule.End.ToTimeSpan().TotalSeconds / 86400;
            if (rule.Start == rule.End) AddRuleBar(ClockCanvas, rule, 0, 1, index);
            else if (start < end) AddRuleBar(ClockCanvas, rule, start, end, index);
            else
            {
                AddRuleBar(ClockCanvas, rule, start, 1, index);
                AddRuleBar(ClockCanvas, rule, 0, end, index, false);
            }
        }
    }

    private void DrawRelativeRules()
    {
        var rules = _project.Rules.Where(rule => rule.TriggerType == SceneTriggerType.RelativeToDeparture).ToList();
        RelativeCanvas.Height = Math.Max(80, 28 + rules.Count * 28);
        for (var index = 0; index < rules.Count; index++)
        {
            var start = (Math.Clamp(rules[index].RelativeStartSeconds, -600, 600) + 600) / 1200d;
            var end = (Math.Clamp(rules[index].RelativeEndSeconds, -600, 600) + 600) / 1200d;
            AddRuleBar(RelativeCanvas, rules[index], Math.Min(start, end), Math.Max(start, end), index);
        }
    }

    private void AddRuleBar(Canvas canvas, DisplayRule rule, double start, double end, int lane, bool showText = true)
    {
        var width = Math.Max(1, canvas.ActualWidth);
        var color = SceneColor(rule.SceneId);
        var rectangle = new Rectangle
        {
            Width = Math.Max(2, (end - start) * width), Height = 20,
            Fill = new SolidColorBrush(Color.FromArgb(rule.Enabled ? (byte)210 : (byte)80, color.R, color.G, color.B)),
            Stroke = rule == TimelineRuleList.SelectedItem ? Brushes.White : Brushes.Transparent,
            StrokeThickness = 2, Tag = rule, ToolTip = rule.Name
        };
        rectangle.MouseLeftButtonDown += (_, _) => TimelineRuleList.SelectedItem = rule;
        Canvas.SetLeft(rectangle, start * width); Canvas.SetTop(rectangle, 26 + lane * 28); canvas.Children.Add(rectangle);
        if (!showText) return;
        var text = new TextBlock { Text = rule.Name, Foreground = Brushes.White, FontSize = 11, IsHitTestVisible = false };
        Canvas.SetLeft(text, start * width + 4); Canvas.SetTop(text, 28 + lane * 28); canvas.Children.Add(text);
    }

    private Color SceneColor(string sceneId)
    {
        var index = Math.Max(0, _project.Scenes.FindIndex(scene => scene.Id == sceneId));
        var colors = new[] { Colors.DeepSkyBlue, Colors.Orange, Colors.LimeGreen, Colors.Magenta, Colors.Gold, Colors.Coral };
        return colors[index % colors.Length];
    }

    private static string FormatSeconds(double seconds) => TimeSpan.FromSeconds(Math.Round(seconds)).ToString(@"hh\:mm\:ss");
    private sealed record TriggerOption(SceneTriggerType TriggerType, string Label);
}
