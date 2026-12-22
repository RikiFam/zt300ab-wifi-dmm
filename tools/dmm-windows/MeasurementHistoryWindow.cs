using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Microsoft.Win32;

namespace BluetoothDMM
{
    internal sealed class MeasurementHistoryWindow : Window
    {
        private const string AllSessions = "Все замеры";
        private const string AllModes = "Все режимы";
        private const int PageSize = 120;
        private readonly MeasurementHistory history;
        private readonly ComboBox sessions = new ComboBox { MinWidth = 250, MaxWidth = 440 };
        private readonly ComboBox modes = new ComboBox { MinWidth = 180 };
        private readonly ComboBox series = new ComboBox { MinWidth = 210 };
        private readonly TextBox note = new TextBox { MinWidth = 260, MaxLength = 400 };
        private readonly TextBlock status = new TextBlock { Margin = new Thickness(0, 7, 0, 7), TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Black };
        private readonly TextBlock pageInfo = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), Foreground = Brushes.Black };
        private Button newer;
        private Button older;
        private int page;
        private bool loading;
        private bool closed;
        private string preferredSession;
        private readonly TextBlock statistics = new TextBlock { Margin = new Thickness(0, 6, 0, 6), TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Black };
        private readonly DataGrid grid = new DataGrid
        {
            AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false,
            SelectionMode = DataGridSelectionMode.Single, EnableRowVirtualization = true
        };
        private readonly DockPanel graph = new DockPanel { Margin = new Thickness(7), Background = Brushes.White };
        private ScottPlot.WpfPlot plot;
        private List<MeasurementEvent> rows = new List<MeasurementEvent>();
        private List<MeasurementEvent> filtered = new List<MeasurementEvent>();
        private bool updating;
        private bool graphHasData;
        private int plottedMarkers;

        private sealed class Choice
        {
            public string Id { get; set; }
            public string Label { get; set; }
        }

        public MeasurementHistoryWindow(MeasurementHistory history)
        {
            this.history = history;
            Title = "Память мультиметра";
            Background = Brushes.White;
            Foreground = Brushes.Black;
            Width = 1100;
            Height = 680;
            MinWidth = 720;
            MinHeight = 450;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            var layout = new DockPanel { Margin = new Thickness(12) };
            var actions = new WrapPanel();
            actions.Children.Add(Label("Замер"));
            actions.Children.Add(sessions);
            actions.Children.Add(Label("Режим"));
            actions.Children.Add(modes);
            actions.Children.Add(Button("Обновить", Reload));
            actions.Children.Add(Button("Экспорт CSV", ExportCsv));
            actions.Children.Add(Button("Папка истории", OpenFolder));
            DockPanel.SetDock(actions, Dock.Top);
            layout.Children.Add(actions);

            var marks = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            marks.Children.Add(Label("Подпись точки или замера"));
            marks.Children.Add(note);
            marks.Children.Add(Button("Добавить отметку", AddMark));
            marks.Children.Add(Button("Новый замер", NewSession));
            note.KeyDown += (sender, e) =>
            {
                if (e.Key != System.Windows.Input.Key.Enter) return;
                AddMark();
                e.Handled = true;
            };
            DockPanel.SetDock(marks, Dock.Top);
            layout.Children.Add(marks);
            DockPanel.SetDock(status, Dock.Bottom);
            layout.Children.Add(status);

            var tabs = new TabControl();
            var journal = new DockPanel { Background = Brushes.White };
            var pager = new WrapPanel { Margin = new Thickness(0, 5, 0, 0), Background = Brushes.White };
            newer = Button("Свежее", () => { if (page > 0) ShowPage(page - 1); });
            older = Button("Раньше", () => { if ((page + 1) * PageSize < filtered.Count) ShowPage(page + 1); });
            pager.Children.Add(newer);
            pager.Children.Add(older);
            pager.Children.Add(pageInfo);
            DockPanel.SetDock(pager, Dock.Bottom);
            journal.Children.Add(pager);
            journal.Children.Add(grid);
            tabs.Items.Add(new TabItem { Header = "Журнал", Content = journal });

            var graphActions = new WrapPanel();
            graphActions.Children.Add(Label("Величина"));
            graphActions.Children.Add(series);
            graphActions.Children.Add(Button("Сохранить график (PNG)", SaveGraph));
            DockPanel.SetDock(graphActions, Dock.Top);
            graph.Children.Add(graphActions);
            DockPanel.SetDock(statistics, Dock.Bottom);
            graph.Children.Add(statistics);
            var graphTab = new TabItem { Header = "График", Content = graph };
            tabs.Items.Add(graphTab);
            tabs.SelectionChanged += (sender, e) =>
            {
                if (e.Source != tabs || tabs.SelectedItem != graphTab) return;
                if (plot == null)
                {
                    plot = new ScottPlot.WpfPlot();
                    graph.Children.Add(plot);
                }
                Dispatcher.BeginInvoke(new Action(DrawGraph), System.Windows.Threading.DispatcherPriority.Loaded);
            };
            layout.Children.Add(tabs);
            Content = layout;

            var headerStyle = new Style(typeof(DataGridColumnHeader));
            headerStyle.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.Black));
            headerStyle.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(Color.FromRgb(228, 235, 243))));
            headerStyle.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
            headerStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(7, 6, 7, 6)));
            headerStyle.Setters.Add(new Setter(FrameworkElement.MinHeightProperty, 32.0));
            grid.ColumnHeaderStyle = headerStyle;
            grid.RowHeaderWidth = 0;
            grid.RowHeight = 24;
            grid.GridLinesVisibility = DataGridGridLinesVisibility.Horizontal;
            grid.HorizontalGridLinesBrush = new SolidColorBrush(Color.FromRgb(217, 225, 233));
            grid.AlternatingRowBackground = new SolidColorBrush(Color.FromRgb(246, 249, 253));

            AddColumn("Время на ПК", nameof(MeasurementEvent.LocalTime), 170);
            AddColumn("От начала, с", nameof(MeasurementEvent.Elapsed), 115);
            AddColumn("Значение", nameof(MeasurementEvent.ValueText), 95);
            AddColumn("Режим", nameof(MeasurementEvent.ModeText), 142);
            AddColumn("Диапазон", nameof(MeasurementEvent.RangeText), 180);
            AddColumn("Разрешение", nameof(MeasurementEvent.ResolutionText), 110, "Цена младшего разряда на дисплее мультиметра");
            AddColumn("Индикаторы", nameof(MeasurementEvent.FlagsText), 100);
            AddColumn("Событие", nameof(MeasurementEvent.Kind), 115);
            AddColumn("Подпись", nameof(MeasurementEvent.Note), 180);
            AddColumn("Источник", nameof(MeasurementEvent.Source), 130);
            sessions.DisplayMemberPath = nameof(Choice.Label);
            modes.DisplayMemberPath = nameof(Choice.Label);
            series.DisplayMemberPath = nameof(Choice.Label);
            sessions.SelectionChanged += (sender, e) => { if (!updating) UpdateModes(); };
            modes.SelectionChanged += (sender, e) => { if (!updating) UpdateFilter(); };
            series.SelectionChanged += (sender, e) => { if (!updating) DrawGraph(); };
            status.Text = "Загрузка истории…";
            ContentRendered += (sender, e) => Reload();
            Closed += (sender, e) => closed = true;
        }

        private static TextBlock Label(string text) => new TextBlock
        {
            Text = text, Margin = new Thickness(4, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center,
            Foreground = Brushes.Black
        };

        private static Button Button(string text, Action action)
        {
            var button = new Button { Content = text, Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(6, 0, 0, 0) };
            button.Click += (sender, e) => action();
            return button;
        }

        private void AddColumn(string label, string field, double width, string tip = null)
        {
            grid.Columns.Add(new DataGridTextColumn
            {
                Header = new TextBlock { Text = label, Foreground = Brushes.Black, ToolTip = tip, TextTrimming = TextTrimming.CharacterEllipsis },
                SortMemberPath = field, Binding = new Binding(field), Width = new DataGridLength(width)
            });
        }

        private static string Selection(ComboBox box) => (box.SelectedItem as Choice)?.Id;

        private static void Choices(ComboBox box, List<Choice> items, string selected)
        {
            box.ItemsSource = items;
            box.SelectedItem = items.FirstOrDefault(item => item.Id == selected) ?? items.FirstOrDefault();
        }

        private async void Reload()
        {
            if (loading) return;
            loading = true;
            status.Text = "Загрузка истории…";
            try
            {
                var loaded = await Task.Run(() => history.Read());
                if (closed) return;
                var selected = preferredSession ?? Selection(sessions);
                preferredSession = null;
                rows = loaded;
                var options = new List<Choice> { new Choice { Label = AllSessions } };
                foreach (var group in rows.GroupBy(row => row.Session).OrderByDescending(group => group.Max(row => row.Utc)))
                {
                    var first = group.OrderBy(row => row.Sequence).First();
                    var label = first.Session.StartsWith("legacy-", StringComparison.Ordinal)
                        ? "Старый журнал · " + first.Session.Substring(7)
                        : first.LocalTime + " · " + (first.Note ?? first.Device ?? "Замер");
                    options.Add(new Choice { Id = group.Key, Label = label });
                }
                updating = true;
                Choices(sessions, options, selected);
                updating = false;
                UpdateModes();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                status.Text = "Не удалось открыть журнал. " + ex.Message;
            }
            finally
            {
                loading = false;
            }
        }

        private IEnumerable<MeasurementEvent> SessionRows()
        {
            var selected = Selection(sessions);
            return rows.Where(row => selected == null || row.Session == selected);
        }

        private void UpdateModes()
        {
            var selected = Selection(modes);
            var options = new List<Choice> { new Choice { Label = AllModes } };
            var observed = SessionRows().Where(row => row.Reading != null).Select(row => row.ModeText);
            options.AddRange(Measurement.SupportedModes.Concat(observed).Distinct().Select(mode => new Choice
            {
                Id = mode,
                Label = mode == "Бесконтактная проверка" ? mode + " (NCV)" :
                    mode == "Коэффициент заполнения" ? mode + " (%)" : mode
            }));
            updating = true;
            Choices(modes, options, selected);
            updating = false;
            UpdateFilter();
        }

        private void UpdateFilter()
        {
            var selected = Selection(modes);
            var plotSelection = Selection(series);
            var scope = SessionRows();
            if (selected != null)
            {
                var matchingSessions = new HashSet<string>(scope.Where(row => row.Reading != null
                    && row.ModeText == selected).Select(row => row.Session));
                scope = scope.Where(row => row.Reading == null
                    ? matchingSessions.Contains(row.Session)
                    : row.ModeText == selected);
            }
            filtered = scope.OrderBy(row => row.Utc, StringComparer.Ordinal).ThenBy(row => row.Sequence).ToList();
            ShowPage(0);
            var options = filtered.Where(row => row.Reading != null)
                .GroupBy(SeriesKey).OrderBy(group => group.Key).Select(group => new Choice
                {
                    Id = group.Key, Label = group.Key
                }).ToList();
            updating = true;
            Choices(series, options, plotSelection);
            updating = false;
            status.Text = history.Error == null
                ? selected != null && filtered.Count == 0 ? $"В режиме «{selected}» пока нет замеров." : $"{filtered.Count:N0} событий · файл для Codex: {history.FilePath}"
                : "Запись не удалась. " + history.Error;
            DrawGraph();
        }

        private void ShowPage(int index)
        {
            page = index;
            grid.ItemsSource = filtered.AsEnumerable().Reverse().Skip(page * PageSize).Take(PageSize).ToArray();
            int first = Math.Min(page * PageSize + 1, filtered.Count);
            int last = Math.Min((page + 1) * PageSize, filtered.Count);
            pageInfo.Text = $"{first:N0}–{last:N0} из {filtered.Count:N0}";
            newer.IsEnabled = page > 0;
            older.IsEnabled = last < filtered.Count;
        }

        private static string SeriesKey(MeasurementEvent row)
        {
            var unit = Measurement.BaseUnit(row.Reading.Unit);
            return string.IsNullOrEmpty(unit) ? row.ModeText : row.ModeText + " · " + unit;
        }

        private void DrawGraph()
        {
            if (plot == null || !plot.IsVisible) return;
            var key = Selection(series);
            plot.Plot.Clear();
            plot.Plot.XLabel("Время от первой точки выбранных замеров, с");
            plot.Plot.YLabel(key ?? "");
            graphHasData = false;
            plottedMarkers = 0;
            var relevant = SessionRows().GroupBy(row => row.Session).ToList();
            if (key == null || relevant.Count == 0)
            {
                statistics.Text = "Нет записей для графика.";
                plot.Render();
                return;
            }

            var firstTime = relevant.SelectMany(group => group).Min(row => ParseTime(row));
            var values = new List<double>();
            foreach (var group in relevant)
            {
                var events = group.OrderBy(row => row.Sequence).ToList();
                if (!events.Any(row => row.Reading != null && SeriesKey(row) == key)) continue;
                var origin = ParseTime(events[0]);
                var firstElapsed = events[0].ElapsedMs.GetValueOrDefault();
                var start = (origin - firstTime).TotalSeconds;
                var x = new List<double>();
                var y = new List<double>();
                double? last = null;
                foreach (var row in events)
                {
                    var seconds = row.ElapsedMs.HasValue
                        ? start + (row.ElapsedMs.Value - firstElapsed) / 1000
                        : (ParseTime(row) - firstTime).TotalSeconds;
                    if (row.Kind == MeasurementHistory.Marked && !string.IsNullOrWhiteSpace(row.Note))
                        Marker(seconds, System.Drawing.Color.SteelBlue);
                    if (row.Reading == null && row.Kind != MeasurementHistory.Disconnected) continue;
                    bool sameSeries = row.Reading != null && SeriesKey(row) == key;
                    if (last.HasValue)
                    {
                        x.Add(seconds);
                        y.Add(last.Value);
                    }
                    if (sameSeries && row.Reading.PlotValue(out double value))
                    {
                        x.Add(seconds);
                        y.Add(value);
                        values.Add(value);
                        last = value;
                    }
                    else
                    {
                        AddTrace(x, y);
                        last = null;
                        if (row.Kind == MeasurementHistory.Disconnected)
                            Marker(seconds, System.Drawing.Color.DarkOrange);
                        else if (sameSeries && row.Reading.Value == "OL")
                            Marker(seconds, System.Drawing.Color.IndianRed);
                    }
                }
                AddTrace(x, y);
            }
            graphHasData = values.Count > 0 || plottedMarkers > 0;
            if (graphHasData) plot.Plot.AxisAuto();
            var info = values.Count == 0 ? "Числовых точек нет." :
                $"Точек {values.Count:N0} · минимум {values.Min():G6} · максимум {values.Max():G6}";
            statistics.Text = info + "   Красный — OL, оранжевый — разрыв связи, синий — отметка. Между точками показано последнее принятое значение.";
            plot.Render();
        }

        private void Marker(double seconds, System.Drawing.Color color)
        {
            plot.Plot.AddVerticalLine(seconds, color);
            plottedMarkers++;
        }

        private void AddTrace(List<double> x, List<double> y)
        {
            if (x.Count > 0) plot.Plot.AddScatter(x.ToArray(), y.ToArray(), System.Drawing.Color.FromArgb(25, 106, 170),
                markerSize: x.Count > 250 ? 0 : 3);
            x.Clear();
            y.Clear();
        }

        private static DateTimeOffset ParseTime(MeasurementEvent row) => DateTimeOffset.Parse(row.Utc, CultureInfo.InvariantCulture);

        private void NewSession()
        {
            preferredSession = history.NewSession(note.Text.Trim());
            note.Clear();
            Reload();
        }

        private void AddMark()
        {
            if (string.IsNullOrWhiteSpace(note.Text)) return;
            history.Mark(note.Text);
            note.Clear();
            Reload();
        }

        private void OpenFolder()
        {
            RunFileAction(() =>
            {
                var folder = Path.GetDirectoryName(history.FilePath);
                Directory.CreateDirectory(folder);
                Process.Start(new ProcessStartInfo { FileName = folder, UseShellExecute = true });
            });
        }

        private void SaveGraph()
        {
            if (!graphHasData) return;
            var dialog = new SaveFileDialog { Filter = "График PNG (*.png)|*.png", FileName = "График мультиметра.png" };
            if (dialog.ShowDialog(this) == true) RunFileAction(() => plot.Plot.SaveFig(dialog.FileName));
        }

        private void ExportCsv()
        {
            var dialog = new SaveFileDialog { Filter = "Таблица CSV (*.csv)|*.csv", FileName = "История мультиметра.csv" };
            if (dialog.ShowDialog(this) != true) return;
            RunFileAction(() =>
            {
                using (var file = new StreamWriter(dialog.FileName, false, new UTF8Encoding(true)))
                {
                    file.WriteLine("Время UTC;Замер;Номер;Мс от начала;Прибор;Событие;Значение;Индикация;Единица;Режим;Тип сигнала;Диапазон;Цена младшего разряда;Индикаторы;Второй экран;Подпись;Источник");
                    foreach (var row in filtered)
                    {
                        var reading = row.Reading;
                        var fields = new[]
                        {
                            row.Utc, row.Session, row.Sequence.ToString(CultureInfo.InvariantCulture),
                            row.ElapsedMs?.ToString("F3", CultureInfo.InvariantCulture), SafeText(row.Device), row.Kind,
                            SafeText(reading?.Value), SafeText(reading?.Display), reading?.Unit, SafeText(reading?.Mode),
                            SafeText(reading?.Current), reading?.RangeText, reading?.DisplayResolution, reading?.Flags,
                            SafeText(reading?.Secondary), SafeText(row.Note), SafeText(row.Source)
                        };
                        file.WriteLine(string.Join(";", fields.Select(Csv)));
                    }
                }
            });
        }

        private static string SafeText(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return text;
            char first = text.TrimStart()[0];
            if (first == '-' && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out _)) return text;
            return "=+-@".IndexOf(first) >= 0 ? "'" + text : text;
        }

        private static string Csv(string text) => "\"" + (text ?? "").Replace("\"", "\"\"") + "\"";

        private void RunFileAction(Action action)
        {
            try { action(); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
                                       ex is System.ComponentModel.Win32Exception || ex is ArgumentException)
            {
                MessageBox.Show(this, ex.Message, "Память мультиметра", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}
