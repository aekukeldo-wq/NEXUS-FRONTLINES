using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace NexusFrontlines;

public sealed class Nation
{
    public string Name { get; init; } = "";
    public string Tag { get; init; } = "";
    public Color Color { get; init; }
    public long Population { get; set; }
    public long Coders { get; set; }
    public int Education { get; set; }
    public int Life { get; set; }
    public long Wealth { get; set; }
    public int Ai { get; set; }
    public int Schools { get; set; } = 2;
    public int Roads { get; set; } = 2;
    public int Academies { get; set; }
    public int Factories { get; set; }
    public int Tanks { get; set; }

    public long Income
    {
        get
        {
            long income = 100;
            income = AddBounded(income, (long)Roads * 25);
            income = AddBounded(income, (long)Factories * 55);
            income = AddBounded(income, (long)Academies * 30);
            income = AddBounded(income, (long)Ai * 12);
            return income;
        }
    }

    private static long AddBounded(long left, long right) =>
        left >= GameRules.MaxIncome - right ? GameRules.MaxIncome : left + right;
}

internal static class GameRules
{
    public const long MaxMoney = 1_000_000_000_000_000;
    public const long MaxIncome = 1_000_000_000;
    public const long MaxPopulation = 1_000_000_000_000;
    public const long MaxCoders = 1_000_000_000_000;

    public static long AddClamped(long value, long delta, long maximum)
    {
        if (delta <= 0) return Math.Max(0, value + delta);
        return value >= maximum - delta ? maximum : value + delta;
    }

    public static int IncrementClamped(int value) =>
        value == int.MaxValue ? value : value + 1;
}

public partial class MainWindow : Window
{
    private readonly List<Nation> nations = new();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly Random random = new();
    private int player = -1;
    private int selected = -1;
    private int month = 1;
    private int year = 1;
    private bool paused = true;

    private readonly Point[][] regions =
    {
        new[] { new Point(0,0), new Point(.25,0), new Point(.25,.48), new Point(0,.51) },
        new[] { new Point(.25,0), new Point(.50,0), new Point(.50,.47), new Point(.25,.48) },
        new[] { new Point(.50,0), new Point(.75,0), new Point(.75,.51), new Point(.50,.47) },
        new[] { new Point(.75,0), new Point(1,0), new Point(1,.49), new Point(.75,.51) },
        new[] { new Point(0,.51), new Point(.25,.48), new Point(.25,1), new Point(0,1) },
        new[] { new Point(.25,.48), new Point(.50,.47), new Point(.50,1), new Point(.25,1) },
        new[] { new Point(.50,.47), new Point(.75,.51), new Point(.75,1), new Point(.50,1) },
        new[] { new Point(.75,.51), new Point(1,.49), new Point(1,1), new Point(.75,1) }
    };

    public MainWindow()
    {
        InitializeComponent();
        timer.Tick += (_, _) => Tick();
        Loaded += (_, _) =>
        {
            DrawMap();
            UpdateUi();
            NewGame_Click(this, new RoutedEventArgs());
        };
        SizeChanged += (_, _) => DrawMap();
        Closed += (_, _) => timer.Stop();
        CreateInitialNations();
    }

    private void CreateInitialNations()
    {
        nations.Clear();
        string[] definitions =
        {
            "ChatGPT|CHATGPT|#E7EEE9|420000|42|54|1200|1|8400",
            "Grok|GROK|#333B43|510000|38|49|950|1|6500",
            "Claude|CLAUDE|#D97757|680000|61|67|1800|2|15400",
            "Gemini|GEMINI|#8C9CF4|350000|47|58|800|1|7200",
            "DeepSeek|DEEPSEEK|#4AA8E8|760000|72|74|2300|3|22000",
            "Kimi|KIMI|#536FC7|290000|33|43|550|1|3900",
            "Copilot|COPILOT|#8D80D8|470000|55|62|1250|2|10300",
            "Qwen|QWEN|#EAA04B|390000|45|56|900|1|6800"
        };

        foreach (string definition in definitions)
        {
            string[] parts = definition.Split('|');
            nations.Add(new Nation
            {
                Name = parts[0],
                Tag = parts[1],
                Color = (Color)ColorConverter.ConvertFromString(parts[2])!,
                Population = long.Parse(parts[3], CultureInfo.InvariantCulture),
                Education = int.Parse(parts[4], CultureInfo.InvariantCulture),
                Life = int.Parse(parts[5], CultureInfo.InvariantCulture),
                Wealth = long.Parse(parts[6], CultureInfo.InvariantCulture),
                Ai = int.Parse(parts[7], CultureInfo.InvariantCulture),
                Coders = long.Parse(parts[8], CultureInfo.InvariantCulture)
            });
        }
    }

    private void DrawMap()
    {
        if (MapCanvas.ActualWidth < 10 || MapCanvas.ActualHeight < 10 ||
            nations.Count != regions.Length)
            return;

        MapCanvas.Children.Clear();
        double width = MapCanvas.ActualWidth;
        double height = MapCanvas.ActualHeight;
        const double inset = 12;
        double mapWidth = Math.Max(1, width - inset * 2);
        double mapHeight = Math.Max(1, height - inset * 2);

        var background = new Ellipse
        {
            Width = mapWidth * .98,
            Height = mapHeight * .96,
            Fill = new SolidColorBrush(Color.FromRgb(197, 217, 213)),
            IsHitTestVisible = false
        };
        Canvas.SetLeft(background, inset + mapWidth * .01);
        Canvas.SetTop(background, inset + mapHeight * .02);
        MapCanvas.Children.Add(background);

        for (int i = 0; i < regions.Length; i++)
        {
            Point[] points = regions[i]
                .Select(p => new Point(inset + p.X * mapWidth, inset + p.Y * mapHeight))
                .ToArray();

            var polygon = new Polygon
            {
                Points = new PointCollection(points),
                Fill = new SolidColorBrush(nations[i].Color),
                Stroke = selected == i ? new SolidColorBrush(Color.FromRgb(24, 58, 67)) : Brushes.WhiteSmoke,
                StrokeThickness = selected == i ? 4 : 2,
                Tag = i,
                ToolTip = nations[i].Name
            };
            polygon.MouseLeftButtonDown += (_, args) =>
            {
                selected = (int)polygon.Tag;
                DrawMap();
                UpdateUi();
                args.Handled = true;
            };
            MapCanvas.Children.Add(polygon);

            double centerX = points.Average(p => p.X);
            double centerY = points.Average(p => p.Y);
            AddLabel(nations[i].Tag, centerX, centerY - 17, 15, true);
            AddLabel(Short(nations[i].Population), centerX, centerY + 5, 11, false);
            DrawSchoolMarker(nations[i], centerX + mapWidth * .065, centerY + mapHeight * .12);

            if (i == player)
            {
                var marker = new Ellipse
                {
                    Width = 11, Height = 11, Fill = Brushes.DarkGreen,
                    Stroke = Brushes.White, StrokeThickness = 2,
                    IsHitTestVisible = false
                };
                Canvas.SetLeft(marker, centerX - 5.5);
                Canvas.SetTop(marker, centerY - 38);
                MapCanvas.Children.Add(marker);
            }
        }
    }

    private void DrawSchoolMarker(Nation nation, double x, double y)
    {
        // A small school building and its count are drawn directly on the country's territory.
        var roof = new Polygon
        {
            Points = new PointCollection
            {
                new Point(x - 11, y), new Point(x, y - 9), new Point(x + 11, y)
            },
            Fill = new SolidColorBrush(Color.FromRgb(65, 77, 85)),
            IsHitTestVisible = false
        };
        MapCanvas.Children.Add(roof);

        var building = new Rectangle
        {
            Width = 18, Height = 12,
            Fill = new SolidColorBrush(Color.FromRgb(247, 241, 218)),
            Stroke = new SolidColorBrush(Color.FromRgb(65, 77, 85)),
            StrokeThickness = 1,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(building, x - 9);
        Canvas.SetTop(building, y);
        MapCanvas.Children.Add(building);

        var door = new Rectangle
        {
            Width = 4, Height = 7,
            Fill = new SolidColorBrush(Color.FromRgb(65, 77, 85)),
            IsHitTestVisible = false
        };
        Canvas.SetLeft(door, x - 2);
        Canvas.SetTop(door, y + 5);
        MapCanvas.Children.Add(door);

        AddLabel("ШК " + nation.Schools, x, y + 14, 9, true);
    }

    private void AddLabel(string value, double centerX, double y, double size, bool bold)
    {
        var label = new TextBlock
        {
            Text = value,
            Foreground = new SolidColorBrush(Color.FromRgb(28, 48, 59)),
            FontSize = size,
            FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
            IsHitTestVisible = false
        };
        label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(label, centerX - label.DesiredSize.Width / 2);
        Canvas.SetTop(label, y);
        MapCanvas.Children.Add(label);
    }

    private static string Num(long value) =>
        value.ToString("N0", CultureInfo.GetCultureInfo("ru-RU"));
    private static string Short(long value) => Num(value);
    private static string Cash(long value) => "₡ " + Num(value);

    private void UpdateUi()
    {
        bool hasSelection = selected >= 0 && selected < nations.Count;
        DevelopmentPanel.IsEnabled = hasSelection;
        if (!hasSelection)
        {
            CountryTitle.Text = "Государство не выбрано";
            SelectedInfo.Text = "Выбери государство на карте.";
            BuildingsText.Text = "";
            MoneyText.Text = PopulationText.Text = CodersText.Text =
                IncomeText.Text = LifeText.Text = EducationText.Text = "—";
            TurnLabel.Text = $"Год {year} · Месяц {month}";
            return;
        }

        Nation country = nations[selected];
        CountryTitle.Text = selected == player
            ? country.Name + " · ТВОЯ СТРАНА"
            : country.Name + " · УПРАВЛЕНИЕ";
        MoneyText.Text = Cash(country.Wealth);
        PopulationText.Text = Short(country.Population);
        CodersText.Text = Short(country.Coders);
        IncomeText.Text = Cash(country.Income);
        LifeText.Text = country.Life + "%";
        EducationText.Text = country.Education + "%";
        BuildingsText.Text =
            $"Школы: {country.Schools} · Дороги: {country.Roads}\n" +
            $"Академии: {country.Academies} · Заводы: {country.Factories}\n" +
            $"ИИ: {country.Ai} ур. · Техника: {country.Tanks}";
        TurnLabel.Text = $"Год {year} · Месяц {month}";
        SelectedInfo.Text = selected == player
            ? "Это государство, с которого началась твоя кампания. Выбирай любую страну на карте, чтобы переключить управление."
            : $"Ты управляешь страной «{country.Name}». Все покупки и улучшения будут применяться именно к ней. Твоя стартовая страна: {nations[player].Name}.";
    }

    private void Log(string message)
    {
        EventList.Items.Insert(0, $"Год {year}, месяц {month}: {message}");
        while (EventList.Items.Count > 25)
            EventList.Items.RemoveAt(EventList.Items.Count - 1);
    }

    private void Build_Click(object sender, RoutedEventArgs args)
    {
        if (selected < 0 || selected >= nations.Count ||
            sender is not Button button || button.Tag is not string key)
            return;

        Nation country = nations[selected];
        int cost = key switch
        {
            "school" => 300, "road" => 250, "academy" => 500,
            "factory" => 650, "ai" => 450, "tank" => 400, _ => 0
        };
        if (cost == 0) return;

        if (key == "tank" && country.Factories == 0)
        {
            Log($"Для техники сначала нужен завод в стране «{country.Name}».");
            return;
        }
        if (country.Wealth < cost)
        {
            Log($"В казне страны «{country.Name}» недостаточно средств.");
            return;
        }

        country.Wealth -= cost;
        switch (key)
        {
            case "school":
                country.Schools = GameRules.IncrementClamped(country.Schools);
                country.Education = Math.Min(100, country.Education + 2);
                break;
            case "road": country.Roads = GameRules.IncrementClamped(country.Roads); break;
            case "academy":
                country.Academies = GameRules.IncrementClamped(country.Academies);
                country.Coders = GameRules.AddClamped(country.Coders, 1_500, GameRules.MaxCoders);
                country.Education = Math.Min(100, country.Education + 3);
                break;
            case "factory": country.Factories = GameRules.IncrementClamped(country.Factories); break;
            case "ai": country.Ai = GameRules.IncrementClamped(country.Ai); break;
            case "tank": country.Tanks = GameRules.IncrementClamped(country.Tanks); break;
        }

        Log($"Страна «{country.Name}»: завершено улучшение «{key}».");
        UpdateUi();
        DrawMap();
    }

    private void Tick()
    {
        if (paused || player < 0 || player >= nations.Count) return;
        if (++month > 12)
        {
            month = 1;
            if (year < int.MaxValue) year++;
        }

        foreach (Nation country in nations)
        {
            country.Wealth = GameRules.AddClamped(country.Wealth, country.Income, GameRules.MaxMoney);
            if (country.Population < GameRules.MaxPopulation)
            {
                double grown = country.Population * 1.0015;
                country.Population = (long)Math.Min(GameRules.MaxPopulation, Math.Ceiling(grown));
            }
            double specialistGrowth = country.Population * (country.Education / 100.0) * .00008 * country.Ai;
            long addedSpecialists = specialistGrowth >= GameRules.MaxCoders
                ? GameRules.MaxCoders : Math.Max(0, (long)specialistGrowth);
            country.Coders = GameRules.AddClamped(country.Coders, addedSpecialists, GameRules.MaxCoders);
        }

        if (random.NextDouble() < .22)
        {
            int otherIndex = random.Next(nations.Count - 1);
            if (otherIndex >= player) otherIndex++;
            Log(nations[otherIndex].Name + " развивает свою экономику.");
        }
        UpdateUi();
        DrawMap();
    }

    private void Pause_Click(object sender, RoutedEventArgs args)
    {
        if (player < 0) return;
        paused = !paused;
        PauseButton.Content = paused ? "Продолжить" : "Пауза";
    }

    private void NewGame_Click(object sender, RoutedEventArgs args)
    {
        paused = true;
        timer.Stop();
        var dialog = new Window
        {
            Title = "Выбор государства", Width = 470, Height = 340,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this, ResizeMode = ResizeMode.NoResize,
            Background = new SolidColorBrush(Color.FromRgb(23, 38, 52)),
            Foreground = Brushes.White
        };
        var panel = new StackPanel { Margin = new Thickness(18) };
        panel.Children.Add(new TextBlock
        {
            Text = "Выбери стартовую нейросеть", FontSize = 22,
            FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 12)
        });
        var chooser = new ComboBox
        {
            ItemsSource = nations.Select(n => n.Name).ToList(),
            SelectedIndex = 0, Padding = new Thickness(8), FontSize = 15
        };
        panel.Children.Add(chooser);
        panel.Children.Add(new TextBlock
        {
            Text = "Выбери стартовую нейросеть. Во время игры можно переключать управление на любую страну прямо на карте.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 20),
            Foreground = Brushes.LightGray
        });
        var startButton = new Button
        {
            Content = "Начать игру", Padding = new Thickness(16, 10, 16, 10),
            Background = new SolidColorBrush(Color.FromRgb(39, 118, 95))
        };
        startButton.Click += (_, _) =>
        {
            int chosenPlayer = chooser.SelectedIndex;
            if (chosenPlayer < 0 || chosenPlayer >= nations.Count) return;
            CreateInitialNations();
            player = chosenPlayer;
            selected = chosenPlayer;
            month = 1; year = 1; paused = false;
            EventList.Items.Clear();
            timer.Start();
            dialog.DialogResult = true;
            dialog.Close();
            Log("Ты начал кампанию за «" + nations[player].Name + "».");
            PauseButton.Content = "Пауза";
            UpdateUi();
            DrawMap();
        };
        panel.Children.Add(startButton);
        dialog.Content = panel;
        dialog.ShowDialog();
        if (player < 0)
        {
            paused = true;
            timer.Stop();
            PauseButton.Content = "Пауза";
        }
    }
}