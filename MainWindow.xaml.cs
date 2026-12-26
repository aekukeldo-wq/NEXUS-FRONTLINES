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
            // The values are bounded before multiplication to prevent overflow.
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
        new[] { new Point(.03,.07), new Point(.26,.05), new Point(.30,.22), new Point(.25,.38), new Point(.06,.36), new Point(.02,.23) },
        new[] { new Point(.30,.05), new Point(.53,.05), new Point(.55,.22), new Point(.48,.38), new Point(.30,.22) },
        new[] { new Point(.58,.06), new Point(.97,.08), new Point(.96,.36), new Point(.77,.39), new Point(.55,.22) },
        new[] { new Point(.02,.41), new Point(.25,.40), new Point(.30,.62), new Point(.24,.95), new Point(.04,.91) },
        new[] { new Point(.30,.41), new Point(.47,.40), new Point(.53,.62), new Point(.46,.95), new Point(.25,.95), new Point(.30,.62) },
        new[] { new Point(.55,.41), new Point(.76,.42), new Point(.81,.64), new Point(.72,.95), new Point(.46,.95), new Point(.53,.62) },
        new[] { new Point(.78,.41), new Point(.97,.38), new Point(.98,.92), new Point(.74,.95), new Point(.81,.64) },
        new[] { new Point(.43,.24), new Point(.55,.22), new Point(.77,.39), new Point(.55,.41), new Point(.47,.40) }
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
            "Республика Нексус|NEXUS|#65BDA5|420000|42|54|1200|1|8400",
            "Грокландия|GROK|#E5A35C|510000|38|49|950|1|6500",
            "Клодия|CLOD|#A69BDB|680000|61|67|1800|2|15400",
            "Кимистан|KIMI|#DF8F9D|350000|47|58|800|1|7200",
            "Опенвиль|OPEN|#83A8D9|760000|72|74|2300|3|22000",
            "Мистралия|MIST|#C4B879|290000|33|43|550|1|3900",
            "Синтез|SYNT|#79B4C5|470000|55|62|1250|2|10300",
            "Нова|NOVA|#B1C98B|390000|45|56|900|1|6800"
        };

        foreach (string definition in definitions)
        {
            string[] parts = definition.Split('|');
            nations.Add(new Nation
            {
                Name = parts[0],
                Tag = parts[1],
                Color = ColorConverter.ConvertFromString(parts[2]) is Color parsedColor ? parsedColor : Colors.Gray,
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
        if (MapCanvas.ActualWidth < 10 || MapCanvas.ActualHeight < 10 || nations.Count != regions.Length)
            return;

        MapCanvas.Children.Clear();
        double width = MapCanvas.ActualWidth;
        double height = MapCanvas.ActualHeight;

        MapCanvas.Children.Add(new Ellipse
        {
            Width = width * .96,
            Height = height * .92,
            Fill = new SolidColorBrush(Color.FromRgb(197, 217, 213)),
            IsHitTestVisible = false
        });

        for (int i = 0; i < regions.Length; i++)
        {
            Point[] points = regions[i].Select(point => new Point(point.X * width, point.Y * height)).ToArray();
            var polygon = new Polygon
            {
                Points = new PointCollection(points),
                Fill = new SolidColorBrush(nations[i].Color),
                Stroke = selected == i ? Brushes.DarkSlateGray : Brushes.WhiteSmoke,
                StrokeThickness = selected == i ? 5 : 3,
                Tag = i
            };

            polygon.MouseLeftButtonDown += (_, args) =>
            {
                selected = (int)polygon.Tag;
                DrawMap();
                UpdateUi();
                args.Handled = true;
            };

            MapCanvas.Children.Add(polygon);

            Point center = new(points.Average(point => point.X), points.Average(point => point.Y));
            AddLabel(nations[i].Tag, center.X - 30, center.Y - 18, 18, true);
            AddLabel(Short(nations[i].Population), center.X - 30, center.Y + 5, 12, false);

            if (i == player)
            {
                var marker = new Ellipse
                {
                    Width = 13,
                    Height = 13,
                    Fill = Brushes.DarkGreen,
                    Stroke = Brushes.White,
                    StrokeThickness = 2,
                    IsHitTestVisible = false
                };
                Canvas.SetLeft(marker, center.X - 6);
                Canvas.SetTop(marker, center.Y - 48);
                MapCanvas.Children.Add(marker);
            }
        }
    }

    private void AddLabel(string value, double x, double y, double size, bool bold)
    {
        var label = new TextBlock
        {
            Text = value,
            Foreground = new SolidColorBrush(Color.FromRgb(28, 48, 59)),
            FontSize = size,
            FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(label, x);
        Canvas.SetTop(label, y);
        MapCanvas.Children.Add(label);
    }

    private static string Num(long value) =>
        value.ToString("N0", CultureInfo.GetCultureInfo("ru-RU"));

    private static string Short(long value) => Num(value);
    private static string Cash(long value) => "₡ " + Num(value);

    private void UpdateUi()
    {
        if (player < 0 || player >= nations.Count)
        {
            CountryTitle.Text = "Государство не выбрано";
            SelectedInfo.Text = "Начни новую игру и выбери государство.";
            return;
        }

        Nation country = nations[player];
        CountryTitle.Text = country.Name;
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

        if (selected >= 0 && selected < nations.Count)
        {
            Nation inspected = nations[selected];
            SelectedInfo.Text =
                $"{inspected.Name}\nНаселение: {Short(inspected.Population)}\n" +
                $"Образование: {inspected.Education}% · Уровень жизни: {inspected.Life}%\n" +
                $"ИИ: {inspected.Ai} уровень\n" +
                (selected == player ? "Это твоя страна." : "Независимое государство.");
        }
        else
        {
            SelectedInfo.Text = "Выбери государство на карте.";
        }
    }

    private void Log(string message)
    {
        EventList.Items.Insert(0, $"Год {year}, месяц {month}: {message}");
        while (EventList.Items.Count > 25)
            EventList.Items.RemoveAt(EventList.Items.Count - 1);
    }

    private void Build_Click(object sender, RoutedEventArgs args)
    {
        if (player < 0 || player >= nations.Count || sender is not Button button || button.Tag is not string key)
            return;

        Nation country = nations[player];
        int cost = key switch
        {
            "school" => 300,
            "road" => 250,
            "academy" => 500,
            "factory" => 650,
            "ai" => 450,
            "tank" => 400,
            _ => 0
        };

        if (cost == 0)
            return;

        if (key == "tank" && country.Factories == 0)
        {
            Log("Сначала построй завод.");
            return;
        }

        if (country.Wealth < cost)
        {
            Log("Недостаточно средств.");
            return;
        }

        country.Wealth -= cost;

        switch (key)
        {
            case "school":
                country.Schools = GameRules.IncrementClamped(country.Schools);
                country.Education = Math.Min(100, country.Education + 2);
                break;
            case "road":
                country.Roads = GameRules.IncrementClamped(country.Roads);
                break;
            case "academy":
                country.Academies = GameRules.IncrementClamped(country.Academies);
                country.Coders = GameRules.AddClamped(country.Coders, 1_500, GameRules.MaxCoders);
                country.Education = Math.Min(100, country.Education + 3);
                break;
            case "factory":
                country.Factories = GameRules.IncrementClamped(country.Factories);
                break;
            case "ai":
                country.Ai = GameRules.IncrementClamped(country.Ai);
                break;
            case "tank":
                country.Tanks = GameRules.IncrementClamped(country.Tanks);
                break;
        }

        Log("Постройка завершена: " + key);
        UpdateUi();
    }

    private void Tick()
    {
        if (paused || player < 0 || player >= nations.Count)
            return;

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
                ? GameRules.MaxCoders
                : Math.Max(0, (long)specialistGrowth);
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
        if (player < 0)
            return;

        paused = !paused;
        PauseButton.Content = paused ? "Продолжить" : "Пауза";
    }

    private void NewGame_Click(object sender, RoutedEventArgs args)
    {
        paused = true;
        timer.Stop();

        var dialog = new Window
        {
            Title = "Выбор государства",
            Width = 470,
            Height = 340,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            ResizeMode = ResizeMode.NoResize,
            Background = new SolidColorBrush(Color.FromRgb(23, 38, 52))
        };

        var panel = new StackPanel { Margin = new Thickness(18) };
        panel.Children.Add(new TextBlock
        {
            Text = "Выбери государство",
            FontSize = 22,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 12)
        });

        var chooser = new ComboBox
        {
            ItemsSource = nations.Select(nation => nation.Name).ToList(),
            SelectedIndex = 0,
            Padding = new Thickness(8),
            FontSize = 15
        };
        panel.Children.Add(chooser);
        panel.Children.Add(new TextBlock
        {
            Text = "Ты управляешь выбранной страной. Остальные государства развиваются самостоятельно.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 12, 0, 20),
            Foreground = Brushes.LightGray
        });

        var startButton = new Button
        {
            Content = "Начать игру",
            Padding = new Thickness(16, 10, 16, 10),
            Background = new SolidColorBrush(Color.FromRgb(39, 118, 95))
        };

        startButton.Click += (_, _) =>
        {
            int chosenPlayer = chooser.SelectedIndex;
            if (chosenPlayer < 0 || chosenPlayer >= nations.Count)
                return;

            // A new campaign always starts from clean baseline state.
            CreateInitialNations();
            player = chosenPlayer;
            selected = chosenPlayer;
            month = 1;
            year = 1;
            paused = false;
            EventList.Items.Clear();

            timer.Start();
            dialog.DialogResult = true;
            dialog.Close();

            Log("Ты возглавил государство «" + nations[player].Name + "».");
            PauseButton.Content = "Пауза";
            UpdateUi();
            DrawMap();
        };

        panel.Children.Add(startButton);
        dialog.Content = panel;
        dialog.ShowDialog();

        // Closing the chooser with Escape/X must never leave a running timer.
        if (player < 0)
        {
            paused = true;
            timer.Stop();
            PauseButton.Content = "Пауза";
        }
    }
}
