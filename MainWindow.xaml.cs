using System.Globalization;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;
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
    public int Troops { get; set; } = 100;
    public bool AtWar { get; set; }
    public double OccupationPercent { get; set; }
    public int OccupierIndex { get; set; } = -1;
    public int WarCooldownMonths { get; set; }
    public int RebellionCooldownMonths { get; set; }

    public long Income
    {
        get
        {
            long income = 100;
            income = AddBounded(income, (long)Schools * 15);
            income = AddBounded(income, (long)Roads * 35);
            income = AddBounded(income, (long)Factories * 90);
            income = AddBounded(income, (long)Academies * 55);
            income = AddBounded(income, (long)Ai * 35);
            long upkeep = (long)Schools * 8 + (long)Roads * 10 +
                          (long)Academies * 20 + (long)Factories * 35 +
                          (long)Ai * 20 + (long)Tanks * 8;
            return Math.Max(0, income - upkeep);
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

    public static long GetUpgradeCost(string key, int currentLevel)
    {
        long baseCost = key switch
        {
            "school" => 300, "road" => 250, "academy" => 500,
            "factory" => 650, "ai" => 450, "tank" => 400, _ => 0
        };
        double growth = key switch
        {
            "school" => 1.15, "road" => 1.14, "academy" => 1.17,
            "factory" => 1.18, "ai" => 1.25, "tank" => 1.16, _ => 1.0
        };
        if (baseCost == 0) return 0;
        double scaled = baseCost * Math.Pow(growth, Math.Max(0, currentLevel));
        return !double.IsFinite(scaled) || scaled >= MaxMoney
            ? MaxMoney : Math.Max(baseCost, (long)Math.Ceiling(scaled));
    }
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

    private bool lightTheme;

    private void ThemeToggle_Click(object sender, RoutedEventArgs args)
    {
        lightTheme = !lightTheme;
        ApplyTheme();
    }

    private void ApplyTheme()
    {
        SetThemeBrush("Theme.WindowBackground", lightTheme ? "#E9EEF2" : "#0D1721");
        SetThemeBrush("Theme.PanelBackground", lightTheme ? "#FFFFFF" : "#172635");
        SetThemeBrush("Theme.CardBackground", lightTheme ? "#F5F8FA" : "#1A2B3A");
        SetThemeBrush("Theme.ButtonBackground", lightTheme ? "#DCE7ED" : "#29485A");
        SetThemeBrush("Theme.ButtonBorder", lightTheme ? "#A9BBC5" : "#416579");
        SetThemeBrush("Theme.Text", lightTheme ? "#1B2B35" : "#E8F0F4");
        SetThemeBrush("Theme.MutedText", lightTheme ? "#536A77" : "#9FB4C0");
        SetThemeBrush("Theme.ListBackground", lightTheme ? "#EAF0F4" : "#111F2A");
        SetThemeBrush("Theme.Accent", lightTheme ? "#237A65" : "#79D9BC");
        SetThemeBrush("Theme.ButtonHover", lightTheme ? "#C6D9E2" : "#356078");
        SetThemeBrush("Theme.ButtonPressed", lightTheme ? "#B2C9D4" : "#1B394A");
        SetThemeBrush("Theme.MapBackground", lightTheme ? "#E4ECE6" : "#263B43");
        ThemeButton.Content = lightTheme ? "Тёмная тема" : "Светлая тема";
    }

    private void SetThemeBrush(string key, string color)
    {
        Resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)!);
    }

    public MainWindow()
    {
        InitializeComponent();
        ApplyTheme();
        timer.Tick += (_, _) => Tick();
        Loaded += (_, _) =>
        {
            DrawMap();
            UpdateUi();
            NewGame_Click(this, new RoutedEventArgs());
        };
        SizeChanged += (_, _) => DrawMap();
        Closed += (_, _) => timer.Stop();
        VersionLabel.Text = "Версия " + (System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.0.0");
        CreateInitialNations();
        foreach (Button button in DevelopmentPanel.Children.OfType<Button>())
            button.ToolTip = UpgradeDescription(button.Tag?.ToString() ?? "", nations[0]);
    }

    private void CreateInitialNations()
    {
        nations.Clear();
        string[] definitions =
        {
            "ChatGPT|CHATGPT|#E7EEE9|85000|42|54|12000|3|840",
            "Grok|GROK|#65717D|92000|45|49|11500|3|650",
            "Claude|CLAUDE|#D97757|105000|61|67|18000|4|1540",
            "Gemini|GEMINI|#8C9CF4|78000|47|58|10000|3|720",
            "DeepSeek|DEEPSEEK|#4AA8E8|115000|72|74|23000|4|2200",
            "Kimi|KIMI|#536FC7|68000|40|43|8500|3|390",
            "Copilot|COPILOT|#8D80D8|98000|55|62|14000|4|1030",
            "Qwen|QWEN|#EAA04B|82000|45|56|10500|3|680"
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
            DrawOccupationOverlay(i, points, nations[i]);

            double centerX = points.Average(p => p.X);
            double centerY = points.Average(p => p.Y);
            Color textColor = GetReadableTextColor(nations[i].Color);
            AddLabel(nations[i].Tag, centerX, centerY - 17, 15, true, textColor);
            AddLabel(Short(nations[i].Population), centerX, centerY + 5, 11, false, textColor);
            // Place infrastructure in a spread-out cluster rather than stacking it on the label.
            DrawInfrastructure(nations[i], centerX - mapWidth * .055, centerY + mapHeight * .12, mapWidth, mapHeight);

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


    private void DrawOccupationOverlay(int regionIndex, Point[] points, Nation nation)
    {
        if (nation.OccupationPercent <= 0 || nation.OccupierIndex < 0 ||
            nation.OccupierIndex >= nations.Count || nation.OccupierIndex == regionIndex) return;
        double share = Math.Clamp(nation.OccupationPercent, 0, 0.9);
        Point tl = points[0], tr = points[1], br = points[2], bl = points[3];
        Point st = new(tr.X - (tr.X - tl.X) * share, tr.Y - (tr.Y - tl.Y) * share);
        Point sb = new(br.X - (br.X - bl.X) * share, br.Y - (br.Y - bl.Y) * share);
        MapCanvas.Children.Add(new Polygon {
            Points = new PointCollection { st, tr, br, sb },
            Fill = new SolidColorBrush(nations[nation.OccupierIndex].Color),
            Stroke = Brushes.White, StrokeThickness = 1.5, IsHitTestVisible = false,
            ToolTip = "Захвачено: " + share.ToString("P0") + " · " + nations[nation.OccupierIndex].Name
        });
    }

    private void DrawInfrastructure(Nation nation, double x, double y, double mapWidth, double mapHeight)
    {
        // Roads are shown as visible routes across the territory.
        int roadLines = Math.Min(nation.Roads, 5);
        for (int i = 0; i < roadLines; i++)
        {
            double offset = (i - (roadLines - 1) / 2.0) * 5;
            var road = new Line
            {
                X1 = x - 18, Y1 = y + 34 + offset,
                X2 = x + 18, Y2 = y + 34 + offset,
                Stroke = new SolidColorBrush(Color.FromRgb(105, 92, 75)),
                StrokeThickness = 2.5,
                IsHitTestVisible = false
            };
            MapCanvas.Children.Add(road);
        }
        if (nation.Roads > roadLines)
            AddLabel("Д+" + (nation.Roads - roadLines), x + 26, y + 28, 8, true);

        // A separate little building is drawn for each school (up to a readable cap).
        int visibleSchools = Math.Min(nation.Schools, 4);
        for (int i = 0; i < visibleSchools; i++)
        {
            double sx = x - 24 + i * 16;
            DrawBuilding(sx, y - 2, 10, 9, Color.FromRgb(239, 233, 207), true);
        }
        if (nation.Schools > visibleSchools)
            AddLabel("Ш+" + (nation.Schools - visibleSchools), x + 29, y - 4, 8, true);

        // Academies and factories have distinct silhouettes and colors.
        if (nation.Academies > 0)
        {
            DrawBuilding(x - 19, y + 15, 13, 11, Color.FromRgb(106, 157, 196), false);
            AddLabel("А" + nation.Academies, x - 19, y + 27, 8, true);
        }
        if (nation.Factories > 0)
        {
            DrawBuilding(x + 3, y + 15, 15, 11, Color.FromRgb(184, 116, 75), false);
            AddLabel("З" + nation.Factories, x + 10, y + 27, 8, true);
        }

        // AI level is represented by a colored research node.
        if (nation.Ai > 0)
        {
            var node = new Ellipse
            {
                Width = 9, Height = 9,
                Fill = new SolidColorBrush(Color.FromRgb(91, 205, 190)),
                Stroke = Brushes.White, StrokeThickness = 1,
                IsHitTestVisible = false,
                ToolTip = "Уровень ИИ: " + nation.Ai
            };
            Canvas.SetLeft(node, x + 20);
            Canvas.SetTop(node, y - 18);
            MapCanvas.Children.Add(node);
            AddLabel("ИИ " + nation.Ai, x + 24, y - 30, 8, true);
        }

        // Vehicle count appears as a compact tank symbol.
        if (nation.Tanks > 0)
        {
            var tank = new Rectangle
            {
                Width = 15, Height = 7,
                RadiusX = 2, RadiusY = 2,
                Fill = new SolidColorBrush(Color.FromRgb(74, 103, 75)),
                Stroke = Brushes.WhiteSmoke, StrokeThickness = 1,
                IsHitTestVisible = false,
                ToolTip = "Техника: " + nation.Tanks
            };
            Canvas.SetLeft(tank, x - 7);
            Canvas.SetTop(tank, y + 43);
            MapCanvas.Children.Add(tank);
            AddLabel("×" + nation.Tanks, x + 15, y + 39, 8, true);
        }
    }

    private void DrawBuilding(double x, double y, double width, double height, Color color, bool school)
    {
        var roof = new Polygon
        {
            Points = new PointCollection
            {
                new Point(x - 2, y + 2),
                new Point(x + width / 2, y - 4),
                new Point(x + width + 2, y + 2)
            },
            Fill = new SolidColorBrush(Color.FromRgb(65, 77, 85)),
            IsHitTestVisible = false
        };
        MapCanvas.Children.Add(roof);

        var building = new Rectangle
        {
            Width = width, Height = height,
            Fill = new SolidColorBrush(color),
            Stroke = new SolidColorBrush(Color.FromRgb(65, 77, 85)),
            StrokeThickness = 1,
            IsHitTestVisible = false,
            ToolTip = school ? "Школа" : "Инфраструктура"
        };
        Canvas.SetLeft(building, x);
        Canvas.SetTop(building, y + 2);
        MapCanvas.Children.Add(building);

        var door = new Rectangle
        {
            Width = 3, Height = Math.Max(4, height - 4),
            Fill = new SolidColorBrush(Color.FromRgb(65, 77, 85)),
            IsHitTestVisible = false
        };
        Canvas.SetLeft(door, x + width / 2 - 1.5);
        Canvas.SetTop(door, y + height - 2);
        MapCanvas.Children.Add(door);
    }

    private static Color GetReadableTextColor(Color background)
    {
        double luminance = (0.2126 * background.R + 0.7152 * background.G + 0.0722 * background.B) / 255.0;
        return luminance < 0.48 ? Color.FromRgb(255, 255, 255) : Color.FromRgb(25, 38, 48);
    }

    private void AddLabel(string value, double centerX, double y, double size, bool bold, Color? textColor = null)
    {
        var label = new TextBlock
        {
            Text = value,
            Foreground = new SolidColorBrush(textColor ?? Color.FromRgb(28, 48, 59)),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = Colors.White, BlurRadius = 2, ShadowDepth = 0, Opacity = 0.7 },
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
    private static string Cash(long value) => "$ " + Num(value);

    private void UpdateUi()
    {
        bool hasSelection = selected >= 0 && selected < nations.Count;
        DevelopmentPanel.IsEnabled = hasSelection && selected == player;
        if (hasSelection) RefreshUpgradePanel(nations[selected]);
        AttackButton.IsEnabled = hasSelection && selected != player && player >= 0 && player < nations.Count;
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
            : country.Name + " · ПРОСМОТР";
        MoneyText.Text = Cash(country.Wealth);
        PopulationText.Text = Short(country.Population);
        CodersText.Text = Short(country.Coders);
        IncomeText.Text = Cash(country.Income);
        LifeText.Text = country.Life + "%";
        EducationText.Text = country.Education + "%";
        BuildingsText.Text =
            $"Школы: {country.Schools} · Дороги: {country.Roads}\n" +
            $"Академии: {country.Academies} · Заводы: {country.Factories}\n" +
            $"ИИ: {country.Ai} ур. · Техника: {country.Tanks}\n" +
            (country.OccupationPercent > 0 && country.OccupierIndex >= 0
                ? $"Оккупировано: {country.OccupationPercent:P0} · {nations[country.OccupierIndex].Name}"
                : "Территория: независимая");
        TurnLabel.Text = $"Год {year} · Месяц {month}";
        SelectedInfo.Text = selected == player
            ? $"Ты управляешь этой страной. Армия: {country.Troops:N0} · Техника: {country.Tanks}. Остальные государства развиваются самостоятельно."
            : $"Независимая страна. Армия: {country.Troops:N0} · Техника: {country.Tanks}. Оккупировано: {country.OccupationPercent:P0}. Можно продолжить наступление.";
    }

    private void Log(string message)
    {
        EventList.Items.Insert(0, $"Год {year}, месяц {month}: {message}");
        while (EventList.Items.Count > 25)
            EventList.Items.RemoveAt(EventList.Items.Count - 1);
    }

    private void Build_Click(object sender, RoutedEventArgs args)
    {
        if (player < 0 || player >= nations.Count || selected != player ||
            sender is not Button button || button.Tag is not string key)
            return;

        Nation country = nations[player];
        int level = GetUpgradeLevel(country, key);
        long cost = GameRules.GetUpgradeCost(key, level);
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

        Log($"Страна «{country.Name}»: улучшение «{UpgradeName(key)}» куплено за {Cash(cost)}. Новый уровень: {GetUpgradeLevel(country, key)}.");
        UpdateUi();
        DrawMap();
    }

    private void Attack_Click(object sender, RoutedEventArgs args)
    {
        if (player < 0 || player >= nations.Count || selected < 0 || selected >= nations.Count || selected == player)
            return;

        Nation attacker = nations[player];
        Nation defender = nations[selected];
        if (attacker.WarCooldownMonths > 0)
        {
            Log($"Армия восстанавливается. Следующее наступление через {attacker.WarCooldownMonths} мес.");
            return;
        }
        if (attacker.Troops < 25)
        {
            Log("Армия слишком мала. Нужно не менее 25 подразделений.");
            return;
        }

        // Turn-based fictional strategy calculation. A victory captures a share of territory.
        int attackPower = attacker.Troops * 2 + attacker.Tanks * 34 + attacker.Ai * 20 +
            attacker.Factories * 15 + attacker.Academies * 8 + attacker.Education * 2 + random.Next(0, 100);
        int defensePower = defender.Troops * 2 + defender.Tanks * 40 + defender.Ai * 24 +
            defender.Factories * 20 + defender.Academies * 10 + defender.Education * 2 +
            250 + random.Next(0, 180);

        attacker.AtWar = defender.AtWar = true;
        attacker.Troops = Math.Max(0, attacker.Troops - Math.Max(8, defensePower / 55));
        defender.Troops = Math.Max(0, defender.Troops - Math.Max(8, attackPower / 60));
        attacker.WarCooldownMonths = 2;

        if (attackPower > defensePower)
        {
            double landTaken = Math.Min(0.20, 1.0 - defender.OccupationPercent);
            if (landTaken > 0.001)
            {
                defender.OccupationPercent += landTaken;
                defender.OccupierIndex = player;
                long funds = Math.Max(0, (long)(defender.Wealth * landTaken));
                long people = Math.Max(0, (long)(defender.Population * landTaken));
                long specialists = Math.Max(0, (long)(defender.Coders * landTaken));
                defender.Wealth -= funds;
                defender.Population -= people;
                defender.Coders -= specialists;
                attacker.Wealth = GameRules.AddClamped(attacker.Wealth, funds, GameRules.MaxMoney);
                attacker.Population = GameRules.AddClamped(attacker.Population, people, GameRules.MaxPopulation);
                attacker.Coders = GameRules.AddClamped(attacker.Coders, specialists, GameRules.MaxCoders);
                Log($"Победа над {defender.Name}: захвачено {landTaken:P0} её территории. Передано {Cash(funds)}, жителей: {Num(people)}, специалистов: {Num(specialists)}.");
            }

            if (defender.OccupationPercent >= 0.999)
            {
                defender.OccupationPercent = 1;
                attacker.Wealth = GameRules.AddClamped(attacker.Wealth, defender.Wealth, GameRules.MaxMoney);
                attacker.Population = GameRules.AddClamped(attacker.Population, defender.Population, GameRules.MaxPopulation);
                attacker.Coders = GameRules.AddClamped(attacker.Coders, defender.Coders, GameRules.MaxCoders);
                defender.Wealth = 0;
                defender.Population = 0;
                defender.Coders = 0;
                defender.AtWar = false;
                Log($"{defender.Name} полностью присоединена к {attacker.Name}. Все оставшиеся ресурсы интегрированы.");
            }
        }
        else
        {
            Log($"Оборона {defender.Name} отбила наступление. Сила обороны: {defensePower:N0}, сила наступления: {attackPower:N0}.");
        }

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
            if (country.WarCooldownMonths > 0) country.WarCooldownMonths--;
            if (country.RebellionCooldownMonths > 0) country.RebellionCooldownMonths--;
            country.Wealth = GameRules.AddClamped(country.Wealth, country.Income, GameRules.MaxMoney);
            // Autonomous countries recruit gradually from their economic base.
            if (country.Troops < 500 && country.Wealth > 500)
                country.Troops = GameRules.IncrementClamped(country.Troops);
            if (country.Population < GameRules.MaxPopulation)
            {
                double grown = country.Population * 1.0015;
                country.Population = (long)Math.Min(GameRules.MaxPopulation, Math.Ceiling(grown));
            }
            double specialistGrowth = country.Population * (country.Education / 100.0) * .00008 * Math.Sqrt(Math.Max(0, country.Ai));
            long addedSpecialists = specialistGrowth >= GameRules.MaxCoders
                ? GameRules.MaxCoders : Math.Max(0, (long)specialistGrowth);
            country.Coders = GameRules.AddClamped(country.Coders, addedSpecialists, GameRules.MaxCoders);

            // Occupied populations may rebel when living standards and autonomy are low.
            if (country.OccupationPercent >= 0.20 && country.OccupierIndex >= 0 &&
                country.OccupierIndex < nations.Count && country.RebellionCooldownMonths == 0)
            {
                double unrest = Math.Clamp(country.OccupationPercent * 0.75 + (100 - country.Life) / 220.0, 0, 0.85);
                if (random.NextDouble() < unrest * 0.10)
                {
                    double liberated = Math.Min(0.18, country.OccupationPercent);
                    country.OccupationPercent -= liberated;
                    long people = Math.Min(country.Population / 18, 75_000);
                    long funds = Math.Min(country.Wealth / 10, 180_000);
                    country.Population = GameRules.AddClamped(country.Population, people, GameRules.MaxPopulation);
                    country.Wealth = GameRules.AddClamped(country.Wealth, funds, GameRules.MaxMoney);
                    Nation occupier = nations[country.OccupierIndex];
                    occupier.Population = Math.Max(0, occupier.Population - people);
                    occupier.Wealth = Math.Max(0, occupier.Wealth - funds);
                    country.Life = Math.Max(15, country.Life - 4);
                    country.RebellionCooldownMonths = 8;
                    if (country.OccupationPercent < 0.01) { country.OccupationPercent = 0; country.OccupierIndex = -1; }
                    Log($"Восстание в {country.Name}: освобождено {liberated:P0} территории. Оккупант потерял часть населения и казны.");
                }
            }

            // Rival AI nations invest in research, industry, education and their armed forces.
            if (country.Name != nations[player].Name && country.Wealth > 3_000 && random.NextDouble() < 0.30)
            {
                int choice = random.Next(5);
                if (choice == 0 && country.Ai < 25)
                {
                    long cost = GameRules.GetUpgradeCost("ai", country.Ai);
                    if (country.Wealth >= cost) { country.Ai++; country.Wealth -= cost; }
                }
                else if (choice == 1 && country.Factories < 35)
                {
                    long cost = GameRules.GetUpgradeCost("factory", country.Factories);
                    if (country.Wealth >= cost) { country.Factories++; country.Wealth -= cost; }
                }
                else if (choice == 2 && country.Academies < 35)
                {
                    long cost = GameRules.GetUpgradeCost("academy", country.Academies);
                    if (country.Wealth >= cost) { country.Academies++; country.Wealth -= cost; }
                }
                else if (choice == 3 && country.Schools < 45)
                {
                    long cost = GameRules.GetUpgradeCost("school", country.Schools);
                    if (country.Wealth >= cost) { country.Schools++; country.Wealth -= cost; country.Education = Math.Min(100, country.Education + 2); }
                }
                else if (choice == 4 && country.Troops < 900 && country.Wealth >= 700)
                {
                    country.Troops += 20;
                    country.Wealth -= 700;
                }
            }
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

    private static int GetUpgradeLevel(Nation country, string key) => key switch
    {
        "school" => country.Schools, "road" => country.Roads,
        "academy" => country.Academies, "factory" => country.Factories,
        "ai" => country.Ai, "tank" => country.Tanks, _ => 0
    };

    private static string UpgradeName(string key) => key switch
    {
        "school" => "Школа", "road" => "Дороги", "academy" => "Академия",
        "factory" => "Завод", "ai" => "ИИ", "tank" => "Техника", _ => key
    };

    private static string UpgradeEffect(Nation country, string key)
    {
        int next = GetUpgradeLevel(country, key);
        return key switch
        {
            "school" => $"Образование +{Math.Min(2, 100 - country.Education)} п.п.; доход +15 $/мес.; содержание −8 $/мес.",
            "road" => "Доход +35 $/мес.; содержание −10 $/мес.",
            "academy" => "Специалисты +1 500; образование +3 п.п.; доход +55 $/мес.; содержание −20 $/мес.",
            "factory" => "Доход +90 $/мес.; содержание −35 $/мес.; открывает производство техники.",
            "ai" => "ИИ +1 уровень; доход +35 $/мес.; содержание −20 $/мес.; рост специалистов ускоряется с убывающей отдачей.",
            "tank" => "Техника +1; содержание −8 $/мес.; повышает силу армии.",
            _ => "Нет описания."
        };
    }

    private static string UpgradeDescription(string key, Nation country)
    {
        if (string.IsNullOrWhiteSpace(key)) return "";
        int level = GetUpgradeLevel(country, key);
        long cost = GameRules.GetUpgradeCost(key, level);
        return $"{UpgradeName(key)} · уровень {level} → {level + 1}\nЦена: {Cash(cost)} долларов\nЭффект: {UpgradeEffect(country, key)}";
    }

    private void RefreshUpgradePanel(Nation country)
    {
        string[] keys = { "school", "road", "academy", "factory", "ai", "tank" };
        foreach (Button button in DevelopmentPanel.Children.OfType<Button>())
        {
            string key = button.Tag?.ToString() ?? "";
            int level = GetUpgradeLevel(country, key);
            long cost = GameRules.GetUpgradeCost(key, level);
            button.Content = $"{UpgradeName(key)} · {Cash(cost)}";
            button.ToolTip = UpgradeDescription(key, country);
        }
        BuildDetailsText.Text = string.Join("\n", keys.Select(key =>
            $"{UpgradeName(key)} ур. {GetUpgradeLevel(country, key)} → {GetUpgradeLevel(country, key) + 1}: {Cash(GameRules.GetUpgradeCost(key, GetUpgradeLevel(country, key)))} · {UpgradeEffect(country, key)}"));
    }

    private sealed class BackupData
    {
        public int FormatVersion { get; set; } = 1;
        public int Player { get; set; }
        public int Selected { get; set; }
        public int Month { get; set; }
        public int Year { get; set; }
        public bool Paused { get; set; }
        public List<NationBackup> Nations { get; set; } = new();
        public List<string> Events { get; set; } = new();
    }

    private sealed class NationBackup
    {
        public string Name { get; set; } = "";
        public long Population { get; set; }
        public long Coders { get; set; }
        public int Education { get; set; }
        public int Life { get; set; }
        public long Wealth { get; set; }
        public int Ai { get; set; }
        public int Schools { get; set; }
        public int Roads { get; set; }
        public int Academies { get; set; }
        public int Factories { get; set; }
        public int Tanks { get; set; }
        public int Troops { get; set; }
        public bool AtWar { get; set; }
        public double OccupationPercent { get; set; }
        public int OccupierIndex { get; set; } = -1;
        public int WarCooldownMonths { get; set; }
        public int RebellionCooldownMonths { get; set; }
    }

    private static readonly JsonSerializerOptions BackupJsonOptions = new() { WriteIndented = true };

    private void SaveBackup_Click(object sender, RoutedEventArgs args)
    {
        if (player < 0 || player >= nations.Count)
        {
            MessageBox.Show(this, "Сначала начни кампанию.", "NEXUS: FRONTLINES",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        string folder = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "NEXUS FRONTLINES", "Backups");
        Directory.CreateDirectory(folder);
        var dialog = new SaveFileDialog
        {
            Title = "Сохранить резервную копию кампании",
            InitialDirectory = folder,
            FileName = $"NEXUS-backup-{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.json",
            DefaultExt = ".json",
            Filter = "Резервная копия NEXUS (*.json)|*.json"
        };
        if (dialog.ShowDialog(this) != true) return;

        var backup = new BackupData
        {
            Player = player, Selected = selected, Month = month, Year = year,
            Paused = paused,
            Nations = nations.Select(n => new NationBackup
            {
                Name = n.Name, Population = n.Population, Coders = n.Coders,
                Education = n.Education, Life = n.Life, Wealth = n.Wealth, Ai = n.Ai,
                Schools = n.Schools, Roads = n.Roads, Academies = n.Academies,
                Factories = n.Factories, Tanks = n.Tanks, Troops = n.Troops, AtWar = n.AtWar,
                OccupationPercent = n.OccupationPercent, OccupierIndex = n.OccupierIndex,
                WarCooldownMonths = n.WarCooldownMonths, RebellionCooldownMonths = n.RebellionCooldownMonths
            }).ToList(),
            Events = EventList.Items.Cast<object>().Select(item => item.ToString() ?? "").ToList()
        };
        try
        {
            File.WriteAllText(dialog.FileName, JsonSerializer.Serialize(backup, BackupJsonOptions));
            Log("Резервная копия сохранена: " + System.IO.Path.GetFileName(dialog.FileName));
            MessageBox.Show(this, "Кампания сохранена. Файл находится на этом компьютере; после обновления выбери «Загрузить бэкап».",
                "Резервная копия создана", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Не удалось сохранить бэкап:\n" + ex.Message,
                "Ошибка сохранения", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void LoadBackup_Click(object sender, RoutedEventArgs args)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Загрузить резервную копию кампании",
            InitialDirectory = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "NEXUS FRONTLINES", "Backups"),
            DefaultExt = ".json",
            Filter = "Резервная копия NEXUS (*.json)|*.json"
        };
        if (dialog.ShowDialog(this) != true) return;

        try
        {
            BackupData? backup = JsonSerializer.Deserialize<BackupData>(File.ReadAllText(dialog.FileName));
            if (backup is null || backup.FormatVersion != 1 || backup.Nations.Count != 8 ||
                backup.Player < 0 || backup.Player >= backup.Nations.Count ||
                backup.Nations.Select(n => n.Name).Distinct(StringComparer.Ordinal).Count() != 8)
                throw new InvalidDataException("Файл не является поддерживаемой резервной копией NEXUS.");

            if (backup.Nations.Any(n => string.IsNullOrWhiteSpace(n.Name) || n.Population < 0 || n.Coders < 0 || n.Wealth < 0))
                throw new InvalidDataException("В резервной копии обнаружены некорректные значения.");

            CreateInitialNations();
            foreach (NationBackup saved in backup.Nations)
            {
                Nation? nation = nations.FirstOrDefault(n => n.Name == saved.Name);
                if (nation is null) throw new InvalidDataException("В резервной копии найдено неизвестное государство.");
                nation.Population = Math.Clamp(saved.Population, 0, GameRules.MaxPopulation);
                nation.Coders = Math.Clamp(saved.Coders, 0, GameRules.MaxCoders);
                nation.Education = Math.Clamp(saved.Education, 0, 100);
                nation.Life = Math.Clamp(saved.Life, 0, 100);
                nation.Wealth = Math.Clamp(saved.Wealth, 0, GameRules.MaxMoney);
                nation.Ai = Math.Clamp(saved.Ai, 0, 100_000);
                nation.Schools = Math.Clamp(saved.Schools, 0, 100_000);
                nation.Roads = Math.Clamp(saved.Roads, 0, 100_000);
                nation.Academies = Math.Clamp(saved.Academies, 0, 100_000);
                nation.Factories = Math.Clamp(saved.Factories, 0, 100_000);
                nation.Tanks = Math.Clamp(saved.Tanks, 0, 100_000);
                nation.Troops = Math.Clamp(saved.Troops, 0, 1_000_000);
                nation.AtWar = saved.AtWar;
                nation.OccupationPercent = Math.Clamp(saved.OccupationPercent, 0, 1);
                nation.OccupierIndex = saved.OccupierIndex >= 0 && saved.OccupierIndex < nations.Count ? saved.OccupierIndex : -1;
                nation.WarCooldownMonths = Math.Clamp(saved.WarCooldownMonths, 0, 120);
                nation.RebellionCooldownMonths = Math.Clamp(saved.RebellionCooldownMonths, 0, 120);
            }
            player = backup.Player;
            selected = backup.Selected >= 0 && backup.Selected < nations.Count ? backup.Selected : player;
            month = Math.Clamp(backup.Month, 1, 12);
            year = Math.Clamp(backup.Year, 1, int.MaxValue);
            paused = true;
            timer.Stop();
            EventList.Items.Clear();
            foreach (string entry in backup.Events.Take(25)) EventList.Items.Add(entry);
            Log("Кампания восстановлена из резервной копии.");
            PauseButton.Content = "Продолжить";
            UpdateUi();
            DrawMap();
            MessageBox.Show(this, "Кампания успешно восстановлена. Нажми «Продолжить», чтобы возобновить симуляцию.",
                "Бэкап загружен", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Не удалось загрузить бэкап:\n" + ex.Message,
                "Ошибка загрузки", MessageBoxButton.OK, MessageBoxImage.Error);
        }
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
            Text = "Выбери стартовую нейросеть. Другие страны можно изучать и атаковать, но управлять можно только выбранной страной.",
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