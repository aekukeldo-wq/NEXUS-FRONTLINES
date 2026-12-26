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
    public int OverlordIndex { get; set; } = -1;
    public int[] BorderTanks { get; set; } = new int[8];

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

public sealed class RegionState
{
    public int Id { get; set; }
    public int Owner { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public int Development { get; set; }
    public int Fortification { get; set; }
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
    private readonly List<RegionState> regions = new();
    private int selectedRegion = -1;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly Random random = new();
    private int player = -1;
    private int selected = -1;
    private int month = 1;
    private int year = 1;
    private bool paused = true;

    private static readonly Point[] EuropeOutline =
    {
        new(.08,.38), new(.15,.31), new(.20,.24), new(.29,.25), new(.34,.17),
        new(.42,.12), new(.48,.16), new(.51,.25), new(.57,.22), new(.61,.28),
        new(.69,.25), new(.77,.30), new(.82,.39), new(.91,.42), new(.87,.51),
        new(.80,.54), new(.78,.63), new(.71,.66), new(.69,.76), new(.62,.83),
        new(.58,.78), new(.54,.70), new(.49,.73), new(.46,.86), new(.41,.90),
        new(.37,.79), new(.34,.69), new(.29,.66), new(.26,.57), new(.20,.56),
        new(.16,.49), new(.10,.48)
    };
    private static readonly Point[] Capitals =
    {
        new(.30,.49), new(.49,.28), new(.42,.48), new(.59,.43),
        new(.71,.49), new(.64,.64), new(.22,.38), new(.80,.58)
    };
    private bool lightTheme;
    private double mapZoom = 1.0;
    private Vector mapPan = new(0, 0);
    private bool isPanning;
    private Point panStart;
    private Vector panOrigin;
    private bool restoringAutosave;

    private string AutosavePath => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NEXUS FRONTLINES", "autosave.json");

    private static bool AreNeighbors(int a, int b) =>
        a >= 0 && a < 8 && b >= 0 && b < 8 && a != b &&
        Math.Abs(a % 4 - b % 4) + Math.Abs(a / 4 - b / 4) == 1;

    private static bool IsInsideEurope(Point p)
    {
        bool inside = false;
        for (int i = 0, j = EuropeOutline.Length - 1; i < EuropeOutline.Length; j = i++)
        {
            Point a = EuropeOutline[i], b = EuropeOutline[j];
            if (((a.Y > p.Y) != (b.Y > p.Y)) &&
                p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
        }
        return inside;
    }

    private static double DistanceSquared(Point a, Point b)
    {
        double dx = a.X - b.X, dy = a.Y - b.Y;
        return dx * dx + dy * dy;
    }

    private static List<Point> ClipCell(List<Point> polygon, Point site, Point other)
    {
        if (polygon.Count == 0) return polygon;
        double nx = other.X - site.X, ny = other.Y - site.Y;
        double limit = (other.X * other.X + other.Y * other.Y - site.X * site.X - site.Y * site.Y) / 2;
        var output = new List<Point>();
        Point previous = polygon[^1];
        double pv = previous.X * nx + previous.Y * ny - limit;
        foreach (Point current in polygon)
        {
            double cv = current.X * nx + current.Y * ny - limit;
            bool ci = cv <= 0, pi = pv <= 0;
            if (ci != pi)
            {
                double t = pv / (pv - cv);
                output.Add(new Point(previous.X + (current.X - previous.X) * t,
                                     previous.Y + (current.Y - previous.Y) * t));
            }
            if (ci) output.Add(current);
            previous = current; pv = cv;
        }
        return output;
    }

    private void GenerateRegions()
    {
        regions.Clear();
        var sites = new List<Point>();
        var rng = new Random(241);
        const int columns = 15, rows = 11;
        for (int row = 0; row < rows; row++)
        for (int column = 0; column < columns; column++)
        {
            var p = new Point(
                .08 + (column + .5 + (rng.NextDouble() - .5) * .55) * .84 / columns,
                .12 + (row + .5 + (rng.NextDouble() - .5) * .55) * .78 / rows);
            if (IsInsideEurope(p)) sites.Add(p);
        }
        for (int i = 0; i < sites.Count; i++)
        {
            List<Point> cell = new() { new(0,0), new(1,0), new(1,1), new(0,1) };
            for (int j = 0; j < sites.Count && cell.Count > 0; j++)
                if (i != j) cell = ClipCell(cell, sites[i], sites[j]);
            if (cell.Count < 3 || !IsInsideEurope(sites[i])) continue;
            int owner = Enumerable.Range(0, Capitals.Length)
                .OrderBy(k => DistanceSquared(sites[i], Capitals[k])).First();
            regions.Add(new RegionState { Id = regions.Count, Owner = owner, X = sites[i].X, Y = sites[i].Y });
        }
        if (regions.Count < 60) throw new InvalidOperationException("Не удалось создать регионы Европы.");
    }

    private static bool AreRegionsNeighbors(RegionState a, RegionState b) =>
        a.Id != b.Id && DistanceSquared(new Point(a.X, a.Y), new Point(b.X, b.Y)) < .018;


    private bool IsPlayerControlled(int index) =>
        index == player || (index >= 0 && index < nations.Count && nations[index].OverlordIndex == player);

    private void RefreshBorderControls()
    {
        if (selected < 0 || selected >= nations.Count) return;
        Nation current = nations[selected];
        BorderTargetCombo.ItemsSource = Enumerable.Range(0, nations.Count)
            .Where(i => AreNeighbors(selected, i))
            .Select(i => new { Index = i, Label = nations[i].Name + " · " + current.BorderTanks[i] })
            .ToList();
        BorderTargetCombo.DisplayMemberPath = "Label";
        BorderTargetCombo.SelectedValuePath = "Index";
        BorderTargetCombo.SelectedValue = null;
        BorderTargetCombo.IsEnabled = IsPlayerControlled(selected) && current.Tanks > 0;
        BorderTankCountText.Text = "0";
        DeployTanksButton.IsEnabled = BorderTargetCombo.IsEnabled;
    }

    private void DeployTanks_Click(object sender, RoutedEventArgs args)
    {
        if (selected < 0 || selected >= nations.Count || !IsPlayerControlled(selected) ||
            BorderTargetCombo.SelectedValue is not int target || !AreNeighbors(selected, target)) return;
        if (!int.TryParse(BorderTankCountText.Text, out int requested) || requested < 0)
        {
            Log("Укажи неотрицательное количество техники.");
            return;
        }
        Nation country = nations[selected];
        int free = Math.Max(0, country.Tanks - country.BorderTanks.Sum());
        int delta = requested - country.BorderTanks[target];
        if (delta > free)
        {
            Log($"Свободно техники для распределения: {free}.");
            return;
        }
        country.BorderTanks[target] = requested;
        Log($"На границе с {nations[target].Name} назначено {requested} единиц техники.");
        RefreshBorderControls();
        UpdateUi();
        DrawMap();
    }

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
        SetThemeBrush("Theme.PositiveButton", lightTheme ? "#BFE2D3" : "#28614F");
        SetThemeBrush("Theme.SecondaryButton", lightTheme ? "#C9DCE8" : "#36566D");
        SetThemeBrush("Theme.DangerButton", lightTheme ? "#E8C9CC" : "#713D45");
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
            if (TryLoadAutosave())
            {
                paused = false;
                PauseButton.Content = "Пауза";
                timer.Start();
                Log("Автоматическое сохранение восстановлено. Кампания продолжается.");
                UpdateUi();
                DrawMap();
            }
            else
            {
                UpdateUi();
                NewGame_Click(this, new RoutedEventArgs());
            }
        };
        SizeChanged += (_, _) => DrawMap();
        Closing += (_, _) =>
        {
            timer.Stop();
            if (player >= 0 && player < nations.Count) SaveAutosave();
        };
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
            "ChatGPT|CHATGPT|#E7EEE9|90000|50|55|12000|3|900",
            "Grok|GROK|#65717D|90000|50|55|12000|3|900",
            "Claude|CLAUDE|#D97757|90000|50|55|12000|3|900",
            "Gemini|GEMINI|#8C9CF4|90000|50|55|12000|3|900",
            "DeepSeek|DEEPSEEK|#4AA8E8|90000|50|55|12000|3|900",
            "Kimi|KIMI|#536FC7|90000|50|55|12000|3|900",
            "Copilot|COPILOT|#8D80D8|90000|50|55|12000|3|900",
            "Qwen|QWEN|#EAA04B|90000|50|55|12000|3|900"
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
        GenerateRegions();
    }

    private void DrawMap()
    {
        if (MapCanvas.ActualWidth < 10 || MapCanvas.ActualHeight < 10 || nations.Count != 8 || regions.Count < 60) return;
        MapCanvas.Children.Clear();
        MapCanvas.RenderTransform = new MatrixTransform(new Matrix(mapZoom, 0, 0, mapZoom, mapPan.X, mapPan.Y));
        double width = MapCanvas.ActualWidth, height = MapCanvas.ActualHeight;
        double mw = Math.Max(1, width - 24), mh = Math.Max(1, height - 24);
        Point Screen(Point p) => new(12 + p.X * mw, 12 + p.Y * mh);
        MapCanvas.Children.Add(new Rectangle { Width = width, Height = height,
            Fill = new SolidColorBrush(Color.FromRgb(181,207,218)), IsHitTestVisible = false });
        var land = new StreamGeometry();
        using (var ctx = land.Open())
        {
            ctx.BeginFigure(Screen(EuropeOutline[0]), true, true);
            ctx.PolyLineTo(EuropeOutline.Skip(1).Select(Screen).ToList(), true, false);
        }
        land.Freeze();
        MapCanvas.Children.Add(new System.Windows.Shapes.Path { Data = land, Fill = new SolidColorBrush(Color.FromRgb(224,222,204)),
            Stroke = new SolidColorBrush(Color.FromRgb(95,112,111)), StrokeThickness = 2, IsHitTestVisible = false });

        for (int i = 0; i < regions.Count; i++)
        {
            RegionState region = regions[i];
            var cell = new List<Point> { new(0,0), new(1,0), new(1,1), new(0,1) };
            Point site = new(region.X, region.Y);
            for (int j = 0; j < regions.Count && cell.Count > 0; j++)
                if (i != j) cell = ClipCell(cell, site, new Point(regions[j].X, regions[j].Y));
            if (cell.Count < 3) continue;
            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open())
            {
                ctx.BeginFigure(Screen(cell[0]), true, true);
                ctx.PolyLineTo(cell.Skip(1).Select(Screen).ToList(), true, false);
            }
            var shape = new System.Windows.Shapes.Path
            {
                Data = new CombinedGeometry(GeometryCombineMode.Intersect, geometry, land),
                Fill = new SolidColorBrush(nations[region.Owner].Color),
                Stroke = selectedRegion == region.Id ? Brushes.White : new SolidColorBrush(Color.FromRgb(43,61,69)),
                StrokeThickness = selectedRegion == region.Id ? 2.4 : .8,
                Tag = region.Id,
                ToolTip = $"Регион {region.Id + 1} · {nations[region.Owner].Name} · развитие {region.Development}"
            };
            shape.MouseLeftButtonDown += (_, args) =>
            {
                selectedRegion = (int)shape.Tag;
                selected = regions[selectedRegion].Owner;
                DrawMap(); UpdateUi(); args.Handled = true;
            };
            MapCanvas.Children.Add(shape);
            if (region.Development > 0)
            {
                Point p = Screen(site);
                double size = 3 + Math.Min(5, region.Development) * .5;
                var marker = new Ellipse { Width = size, Height = size, Fill = Brushes.WhiteSmoke,
                    Stroke = Brushes.Black, StrokeThickness = .7, IsHitTestVisible = false,
                    ToolTip = "Развитие региона: " + region.Development };
                Canvas.SetLeft(marker, p.X - size / 2); Canvas.SetTop(marker, p.Y - size / 2);
                MapCanvas.Children.Add(marker);
            }
        }
        for (int i = 0; i < Capitals.Length; i++)
        {
            Point p = Screen(Capitals[i]);
            AddLabel(nations[i].Tag, p.X, p.Y - 12, 12, true, GetReadableTextColor(nations[i].Color));
            var capital = new Ellipse { Width = 9, Height = 9, Fill = Brushes.White,
                Stroke = Brushes.Black, StrokeThickness = 1.5, IsHitTestVisible = false };
            Canvas.SetLeft(capital, p.X - 4.5); Canvas.SetTop(capital, p.Y - 4.5);
            MapCanvas.Children.Add(capital);
        }
        AddLabel("ЕВРОПА · " + regions.Count + " РЕГИОНОВ", width / 2, 8, 11, true, Colors.White);
    }

    private void MapCanvas_MouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs args)
    {
        Point cursor = args.GetPosition(MapCanvas);
        double oldZoom = mapZoom;
        mapZoom = Math.Clamp(mapZoom * (args.Delta > 0 ? 1.15 : 1 / 1.15), 0.65, 3.5);
        double ratio = mapZoom / oldZoom;
        mapPan = new Vector(cursor.X - (cursor.X - mapPan.X) * ratio,
                            cursor.Y - (cursor.Y - mapPan.Y) * ratio);
        DrawMap();
        args.Handled = true;
    }

    private void MapCanvas_MouseRightButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs args)
    {
        isPanning = true;
        panStart = args.GetPosition(this);
        panOrigin = mapPan;
        MapCanvas.CaptureMouse();
        args.Handled = true;
    }

    private void MapCanvas_MouseRightButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs args)
    {
        isPanning = false;
        MapCanvas.ReleaseMouseCapture();
        args.Handled = true;
    }

    private void MapCanvas_MouseMove(object sender, System.Windows.Input.MouseEventArgs args)
    {
        if (!isPanning || args.RightButton != System.Windows.Input.MouseButtonState.Pressed) return;
        Point current = args.GetPosition(this);
        mapPan = panOrigin + (current - panStart);
        DrawMap();
    }

    private void DrawOccupationOverlay(int regionIndex, Point[] points, Nation nation)
    {
        if (nation.OccupationPercent <= 0 || nation.OccupierIndex < 0 ||
            nation.OccupierIndex >= nations.Count || nation.OccupierIndex == regionIndex) return;
        double share = Math.Clamp(nation.OccupationPercent, 0, 1.0);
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

    private void DrawInfrastructure(int regionIndex, Nation nation, Point[] points, double mapWidth, double mapHeight)
    {
        double left = points.Min(p => p.X), right = points.Max(p => p.X);
        double top = points.Min(p => p.Y), bottom = points.Max(p => p.Y);
        double w = right - left, h = bottom - top;

        for (int i = 0; i < Math.Min(nation.Roads, 5); i++)
        {
            double y = top + h * (.25 + i * .12);
            MapCanvas.Children.Add(new Line { X1 = left + w * .12, Y1 = y,
                X2 = right - w * .12, Y2 = y + h * .12,
                Stroke = new SolidColorBrush(Color.FromRgb(105,92,75)), StrokeThickness = 2.5,
                IsHitTestVisible = false });
        }
        for (int i = 0; i < Math.Min(nation.Academies, 5); i++)
        {
            double ax = left + w * (.14 + (i % 3) * .30), ay = top + h * (.17 + (i / 3) * .13);
            DrawBuilding(ax, ay, 17, 14, Color.FromRgb(106,157,196), false);
            AddLabel("А", ax + 8, ay + 15, 7, true);
        }
        for (int i = 0; i < Math.Min(nation.Factories, 5); i++)
        {
            double fx = left + w * (.15 + (i % 3) * .30), fy = top + h * (.35 + (i / 3) * .13);
            DrawFactory(fx, fy);
        }
        for (int i = 0; i < Math.Min(nation.Schools, 12); i++)
        {
            double sx = left + w * (.12 + (i % 4) * .21), sy = top + h * (.55 + (i / 4) * .13);
            DrawBuilding(sx, sy, 13, 11, Color.FromRgb(239,233,207), true);
        }
        if (nation.Schools > 12) AddLabel("Школ: " + nation.Schools, left + w * .5, bottom - 8, 8, true);
        if (nation.Roads > 5) AddLabel("Дорог: " + nation.Roads, left + w * .5, bottom - 20, 8, true);
        if (nation.Academies > 5) AddLabel("Академий: " + nation.Academies, left + w * .5, top + h * .12, 8, true);
        if (nation.Factories > 5) AddLabel("Заводов: " + nation.Factories, left + w * .5, top + h * .30, 8, true);
        if (nation.Ai > 0)
        {
            var node = new Ellipse { Width = 10, Height = 10, Fill = new SolidColorBrush(Color.FromRgb(91,205,190)),
                Stroke = Brushes.White, StrokeThickness = 1, IsHitTestVisible = false, ToolTip = "Уровень ИИ: " + nation.Ai };
            Canvas.SetLeft(node, left + w * .5); Canvas.SetTop(node, top + h * .08); MapCanvas.Children.Add(node);
            AddLabel("ИИ " + nation.Ai, left + w * .5 + 6, top + h * .06, 8, true);
        }
        for (int neighbor = 0; neighbor < nations.Count; neighbor++)
        {
            if (!AreNeighbors(regionIndex, neighbor)) continue;
            int deployed = nation.BorderTanks[neighbor];
            if (deployed <= 0) continue;
            double tx, ty;
            int dx = neighbor % 4 - regionIndex % 4, dy = neighbor / 4 - regionIndex / 4;
            if (dx < 0) { tx = left + 4; ty = top + h * .5; }
            else if (dx > 0) { tx = right - 22; ty = top + h * .5; }
            else if (dy < 0) { tx = left + w * .5; ty = top + 4; }
            else { tx = left + w * .5; ty = bottom - 18; }
            DrawTank(tx, ty, deployed);
        }
    }

    private void DrawFactory(double x, double y)
    {
        DrawBuilding(x, y, 19, 15, Color.FromRgb(184,116,75), false);
        var chimney = new Rectangle { Width = 4, Height = 10, Fill = Brushes.DimGray, IsHitTestVisible = false };
        Canvas.SetLeft(chimney, x + 12); Canvas.SetTop(chimney, y - 8); MapCanvas.Children.Add(chimney);
    }

    private void DrawTank(double x, double y, int count)
    {
        var track = new Rectangle { Width = 20, Height = 8, RadiusX = 3, RadiusY = 3,
            Fill = new SolidColorBrush(Color.FromRgb(57,75,58)), Stroke = Brushes.WhiteSmoke,
            StrokeThickness = 1, IsHitTestVisible = false, ToolTip = "Назначено на границу: " + count };
        var body = new Rectangle { Width = 13, Height = 6, RadiusX = 2, RadiusY = 2,
            Fill = new SolidColorBrush(Color.FromRgb(103,132,83)), Stroke = Brushes.Black,
            StrokeThickness = .5, IsHitTestVisible = false };
        var barrel = new Line { X1 = x + 10, Y1 = y + 3, X2 = x + 19, Y2 = y + 3,
            Stroke = Brushes.Black, StrokeThickness = 2, IsHitTestVisible = false };
        Canvas.SetLeft(track, x); Canvas.SetTop(track, y + 4); Canvas.SetLeft(body, x + 3); Canvas.SetTop(body, y + 1);
        MapCanvas.Children.Add(track); MapCanvas.Children.Add(body); MapCanvas.Children.Add(barrel);
        AddLabel(count.ToString(), x + 10, y + 13, 8, true);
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
        DevelopmentPanel.IsEnabled = hasSelection && IsPlayerControlled(selected);
        RegionUpgradeButton.IsEnabled = selectedRegion >= 0 && selectedRegion < regions.Count &&
            regions[selectedRegion].Owner == player;
        RegionInfoText.Text = selectedRegion >= 0 && selectedRegion < regions.Count
            ? $"Регион {regions[selectedRegion].Id + 1} · {nations[regions[selectedRegion].Owner].Name}\nРазвитие: {regions[selectedRegion].Development} · укрепление: {regions[selectedRegion].Fortification}"
            : $"Карта Европы · {regions.Count} регионов. Выбери регион на карте.";
        if (hasSelection) RefreshUpgradePanel(nations[selected]);
        if (hasSelection) RefreshBorderControls();
        AttackButton.IsEnabled = hasSelection && selected != player && !IsPlayerControlled(selected) &&
            player >= 0 && player < nations.Count && AreNeighbors(player, selected);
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
            : country.OverlordIndex == player
                ? country.Name + " · ТВОЯ АВТОНОМНАЯ ТЕРРИТОРИЯ"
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
            (country.OverlordIndex == player
                ? $"Подчинённая территория: {nations[player].Name} · объединено 100%"
                : country.OccupationPercent > 0 && country.OccupierIndex >= 0
                    ? $"Оккупировано: {country.OccupationPercent:P0} · {nations[country.OccupierIndex].Name}"
                    : "Территория: независимая");
        TurnLabel.Text = $"Год {year} · Месяц {month}";
        SelectedInfo.Text = selected == player
            ? $"Ты управляешь этой страной. Армия: {country.Troops:N0} · Техника: {country.Tanks}. Остальные государства развиваются самостоятельно."
            : country.OverlordIndex == player
                ? "Твоя подчинённая территория. Можно строить за её местную казну; отдельную войну отсюда объявить нельзя."
                : $"Независимая страна. Армия: {country.Troops:N0} · Техника на твоей границе: {country.BorderTanks[player]}. Оккупировано: {country.OccupationPercent:P0}. Можно продолжить наступление.";
    }

    private void Log(string message)
    {
        EventList.Items.Insert(0, $"Год {year}, месяц {month}: {message}");
        while (EventList.Items.Count > 25)
            EventList.Items.RemoveAt(EventList.Items.Count - 1);
    }

    private void RegionUpgrade_Click(object sender, RoutedEventArgs args)
    {
        if (selectedRegion < 0 || selectedRegion >= regions.Count || player < 0 || player >= nations.Count) return;
        RegionState region = regions[selectedRegion];
        if (region.Owner != player) { Log("Развивать можно только регионы своей страны."); return; }
        long cost = GameRules.GetUpgradeCost("road", region.Development);
        Nation country = nations[player];
        if (country.Wealth < cost) { Log("В казне недостаточно средств для развития региона."); return; }
        country.Wealth -= cost;
        region.Development = GameRules.IncrementClamped(region.Development);
        region.Fortification = GameRules.IncrementClamped(region.Fortification);
        country.Roads = GameRules.IncrementClamped(country.Roads);
        country.Life = Math.Min(100, country.Life + 1);
        Log($"Регион {region.Id + 1} развит до уровня {region.Development} за {Cash(cost)}.");
        UpdateUi(); DrawMap(); SaveAutosave();
    }

    private void Build_Click(object sender, RoutedEventArgs args)
    {
        if (player < 0 || player >= nations.Count || selected < 0 || selected >= nations.Count ||
            !IsPlayerControlled(selected) || sender is not Button button || button.Tag is not string key)
            return;

        Nation country = nations[selected];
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
        if (selectedRegion < 0 || selectedRegion >= regions.Count || player < 0 || player >= nations.Count)
        { Log("Выбери соседний регион противника на карте."); return; }
        RegionState target = regions[selectedRegion];
        if (target.Owner == player) return;
        bool adjacent = regions.Any(owned => owned.Owner == player && AreRegionsNeighbors(owned, target));
        if (!adjacent) { Log("Наступать можно только на соседний регион."); return; }
        Nation attacker = nations[player], defender = nations[target.Owner];
        int attackPower = attacker.Troops + attacker.Tanks * 20 + attacker.Ai * 12 + attacker.Factories * 8 + random.Next(100);
        int defensePower = defender.Troops / 2 + defender.Tanks * 18 + defender.Ai * 10 +
            target.Fortification * 35 + target.Development * 12 + random.Next(100);
        attacker.Troops = Math.Max(0, attacker.Troops - Math.Max(2, defensePower / 45));
        defender.Troops = Math.Max(0, defender.Troops - Math.Max(2, attackPower / 50));
        if (attackPower > defensePower)
        {
            target.Owner = player;
            target.Development = Math.Max(0, target.Development - 1);
            attacker.Wealth = GameRules.AddClamped(attacker.Wealth, 250, GameRules.MaxMoney);
            selected = player;
            Log($"Регион {target.Id + 1} перешёл под контроль {attacker.Name}. Прежний владелец: {defender.Name}.");
        }
        else Log($"Оборона региона {target.Id + 1} ({defender.Name}) удержала позиции.");
        UpdateUi(); DrawMap(); SaveAutosave();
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
            if (country.AtWar)
            {
                country.Life = Math.Max(10, country.Life - 1);
                if (month % 3 == 0) country.Education = Math.Max(5, country.Education - 1);
            }
            else if (country.OverlordIndex == player)
            {
                int care = country.Schools + country.Roads + country.Academies * 2 + country.Factories;
                if (country.Income > 0 && care > 0)
                    country.Life = Math.Min(100, country.Life + Math.Max(1, care / 12));
                if (country.Life >= 65 && country.Education < 100 && month % 2 == 0)
                    country.Education = Math.Min(100, country.Education + 1);
            }
            else if (!country.AtWar && country.Life < 100 && month % 4 == 0)
                country.Life = Math.Min(100, country.Life + 1);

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

            // Rebellions are possible only during unmanaged occupation, never in an integrated puppet territory.
            if (country.OverlordIndex < 0 && country.OccupationPercent >= 0.20 && country.OccupierIndex >= 0 &&
                country.OccupierIndex < nations.Count && country.RebellionCooldownMonths == 0)
            {
                double care = Math.Clamp((country.Schools * 0.012 + country.Roads * 0.008 +
                    country.Academies * 0.018 + country.Factories * 0.008) * Math.Max(0.25, country.Life / 100.0), 0, 0.85);
                double unrest = Math.Clamp(country.OccupationPercent * 0.55 + (100 - country.Life) / 180.0 - care, 0, 0.85);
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

        if (month % 4 == 0) RunRegionalAiTurn();
        UpdateUi();
        DrawMap();
        SaveAutosave();
    }

    private void RunRegionalAiTurn()
    {
        for (int faction = 0; faction < nations.Count; faction++)
        {
            if (faction == player || nations[faction].OverlordIndex >= 0) continue;
            var frontier = regions.Where(r => r.Owner == faction &&
                regions.Any(other => other.Owner != faction && AreRegionsNeighbors(r, other))).ToList();
            var candidates = regions.Where(r => r.Owner != faction &&
                frontier.Any(owned => AreRegionsNeighbors(owned, r)))
                .OrderBy(r => r.Development + r.Fortification * 2).Take(4).ToList();
            if (candidates.Count == 0) continue;
            RegionState target = candidates[random.Next(candidates.Count)];
            int power = nations[faction].Ai * 3 + nations[faction].Troops / 8 +
                nations[faction].Factories * 5 + random.Next(100);
            int resistance = target.Fortification * 25 + nations[target.Owner].Ai * 2 +
                nations[target.Owner].Troops / 12 + target.Development * 8 + 30;
            if (power > resistance)
            {
                int oldOwner = target.Owner;
                target.Owner = faction;
                target.Development = Math.Max(0, target.Development - 1);
                Log($"{nations[faction].Name} захватила регион {target.Id + 1} у {nations[oldOwner].Name}.");
            }
        }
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
        public List<RegionState> Regions { get; set; } = new();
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
        public int OverlordIndex { get; set; } = -1;
        public int[] BorderTanks { get; set; } = new int[8];
    }

    private static readonly JsonSerializerOptions BackupJsonOptions = new() { WriteIndented = true };

    private BackupData CreateBackupSnapshot()
    {
        return new BackupData
        {
            Player = player, Selected = selected, Month = month, Year = year, Paused = paused,
            Nations = nations.Select(n => new NationBackup
            {
                Name = n.Name, Population = n.Population, Coders = n.Coders,
                Education = n.Education, Life = n.Life, Wealth = n.Wealth, Ai = n.Ai,
                Schools = n.Schools, Roads = n.Roads, Academies = n.Academies,
                Factories = n.Factories, Tanks = n.Tanks, Troops = n.Troops, AtWar = n.AtWar,
                OccupationPercent = n.OccupationPercent, OccupierIndex = n.OccupierIndex,
                WarCooldownMonths = n.WarCooldownMonths, RebellionCooldownMonths = n.RebellionCooldownMonths,
                OverlordIndex = n.OverlordIndex, BorderTanks = n.BorderTanks.ToArray()
            }).ToList(),
            Regions = regions.Select(r => new RegionState { Id = r.Id, Owner = r.Owner, X = r.X, Y = r.Y,
                Development = r.Development, Fortification = r.Fortification }).ToList(),
            Events = EventList.Items.Cast<object>().Select(item => item.ToString() ?? "").Take(25).ToList()
        };
    }

    private void SaveAutosave()
    {
        if (restoringAutosave || player < 0 || player >= nations.Count) return;
        try
        {
            string? directory = System.IO.Path.GetDirectoryName(AutosavePath);
            if (string.IsNullOrEmpty(directory)) return;
            Directory.CreateDirectory(directory);
            string temporary = AutosavePath + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(CreateBackupSnapshot(), BackupJsonOptions));
            File.Move(temporary, AutosavePath, true);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("NEXUS autosave failed: " + ex);
        }
    }

    private bool TryLoadAutosave()
    {
        if (!File.Exists(AutosavePath)) return false;
        try
        {
            BackupData? backup = JsonSerializer.Deserialize<BackupData>(File.ReadAllText(AutosavePath));
            if (backup is null || backup.FormatVersion != 1 || backup.Nations.Count != 8 ||
                backup.Player < 0 || backup.Player >= backup.Nations.Count ||
                backup.Nations.Select(n => n.Name).Distinct(StringComparer.Ordinal).Count() != 8 ||
                backup.Nations.Any(n => string.IsNullOrWhiteSpace(n.Name) || n.Population < 0 || n.Coders < 0 || n.Wealth < 0))
                throw new InvalidDataException("Автосохранение имеет неверный формат.");

            restoringAutosave = true;
            CreateInitialNations();
            foreach (NationBackup saved in backup.Nations)
            {
                Nation? nation = nations.FirstOrDefault(n => n.Name == saved.Name);
                if (nation is null) throw new InvalidDataException("В автосохранении обнаружена неизвестная страна.");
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
                nation.OverlordIndex = saved.OverlordIndex >= 0 && saved.OverlordIndex < nations.Count &&
                    saved.OverlordIndex != nations.IndexOf(nation) ? saved.OverlordIndex : -1;
                nation.BorderTanks = (saved.BorderTanks ?? Array.Empty<int>()).Take(8)
                    .Select(v => Math.Clamp(v, 0, 1_000_000))
                    .Concat(Enumerable.Repeat(0, 8)).Take(8).ToArray();
            }
            if (backup.Regions is { Count: >= 60 })
            {
                regions.Clear();
                regions.AddRange(backup.Regions.Where(r => r.Id >= 0 && r.Owner >= 0 && r.Owner < nations.Count &&
                    double.IsFinite(r.X) && double.IsFinite(r.Y) && r.X is >= 0 and <= 1 && r.Y is >= 0 and <= 1)
                    .OrderBy(r => r.Id).Take(250));
            }
            player = backup.Player;
            selected = backup.Selected >= 0 && backup.Selected < nations.Count ? backup.Selected : player;
            selectedRegion = -1;
            month = Math.Clamp(backup.Month, 1, 12);
            year = Math.Clamp(backup.Year, 1, int.MaxValue);
            EventList.Items.Clear();
            foreach (string entry in backup.Events.Take(25)) EventList.Items.Add(entry);
            return true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("NEXUS autosave could not be restored: " + ex);
            return false;
        }
        finally
        {
            restoringAutosave = false;
        }
    }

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

        var backup = CreateBackupSnapshot();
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
                nation.OverlordIndex = saved.OverlordIndex >= 0 && saved.OverlordIndex < nations.Count &&
                    saved.OverlordIndex != nations.IndexOf(nation) ? saved.OverlordIndex : -1;
                nation.BorderTanks = (saved.BorderTanks ?? Array.Empty<int>()).Take(8)
                    .Select(v => Math.Clamp(v, 0, 1_000_000))
                    .Concat(Enumerable.Repeat(0, 8)).Take(8).ToArray();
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
            SaveAutosave();
        };
        panel.Children.Add(startButton);
        dialog.Content = panel;
        bool? result = dialog.ShowDialog();
        if (result != true && player < 0)
        {
            // Closing the first-run chooser exits the application cleanly; it cannot leave
            // an invisible modal owner that appears frozen on the next launch.
            Close();
            return;
        }
        if (result != true && player >= 0)
        {
            paused = true;
            timer.Stop();
            PauseButton.Content = "Продолжить";
        }
    }
}