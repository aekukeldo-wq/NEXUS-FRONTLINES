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
    // -1 means an independent microstate; 0..7 are the eight neural powers.
    public int Owner { get; set; } = -1;
    public int IndependentStateId { get; set; }
    public string Name { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    public bool IsCapital { get; set; }
    public int Development { get; set; }
    public int Fortification { get; set; }
    public int Schools { get; set; }
    public int Roads { get; set; }
    public int Academies { get; set; }
    public int Factories { get; set; }
    public int Ai { get; set; }
    public int Population { get; set; }
    public int Wealth { get; set; }
    public int Troops { get; set; }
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

    private const double MinLongitude = -13, MaxLongitude = 45, MinLatitude = 34, MaxLatitude = 73;
    private readonly List<List<Point>> landPolygons = new();
    private GeometryGroup? landGeometry;
    private readonly List<Point[]> regionCells = new();
    private readonly List<Geometry> regionHitGeometries = new();
    private readonly List<int> regionHitIds = new();
    private readonly Dictionary<int, List<int>> regionNeighbors = new();
    private bool mapNeedsRebuild = true;
    private double lastMapWidth = -1, lastMapHeight = -1;
    private static readonly (double Longitude, double Latitude)[] CapitalLocations =
    {
        (-0.12, 51.51), (18.06, 59.33), (2.35, 48.86), (13.40, 52.52),
        (30.52, 50.45), (12.50, 41.90), (-3.70, 40.42), (28.98, 41.01)
    };
    private static readonly string[] IndependentNamePartsA =
        { "Валь", "Нор", "Эст", "Аль", "Рив", "Каль", "Мор", "Лан", "Тар", "Бел", "Ор", "Фаль", "Дор", "Сев", "Ар" };
    private static readonly string[] IndependentNamePartsB =
        { "дория", "марк", "вения", "ланд", "град", "ория", "стан", "бург", "вальд", "ния", "монт", "рия" };
    private bool lightTheme;
    private double mapZoom = 1.0;
    private Vector mapPan = new(0, 0);
    private bool isPanning;
    private Point panStart;
    private Vector panOrigin;
    private bool restoringAutosave;
    private string PreferencesPath => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NEXUS FRONTLINES", "preferences.json");
    private string BackupFolder => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "NEXUS FRONTLINES", "Backups");
    private sealed record BackupListItem(string Name, string Details, string Path)
    {
        public override string ToString() => Name + "   ·   " + Details;
    }

    private string AutosavePath => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NEXUS FRONTLINES", "autosave.json");

    private static bool AreNeighbors(int a, int b) =>
        a >= 0 && a < 8 && b >= 0 && b < 8 && a != b &&
        Math.Abs(a % 4 - b % 4) + Math.Abs(a / 4 - b / 4) == 1;

    private static Point GeoToMap(double longitude, double latitude) =>
        new((longitude - MinLongitude) / (MaxLongitude - MinLongitude),
            (MaxLatitude - latitude) / (MaxLatitude - MinLatitude));

    private void LoadEuropeLand()
    {
        landPolygons.Clear();
        using Stream stream = System.Reflection.Assembly.GetExecutingAssembly()
            .GetManifestResourceStream("NexusFrontlines.europe-land.json")
            ?? throw new InvalidOperationException("Не найден файл географии Европы.");
        using JsonDocument document = JsonDocument.Parse(stream);
        foreach (JsonElement polygon in document.RootElement.GetProperty("polygons").EnumerateArray())
        {
            var ring = new List<Point>();
            foreach (JsonElement coordinate in polygon.GetProperty("ring").EnumerateArray())
            {
                double lon = coordinate[0].GetDouble(), lat = coordinate[1].GetDouble();
                if (lon < MinLongitude - 2 || lon > MaxLongitude + 2 ||
                    lat < MinLatitude - 2 || lat > MaxLatitude + 2) continue;
                ring.Add(GeoToMap(lon, lat));
            }
            if (ring.Count >= 3) landPolygons.Add(ring);
        }
        if (landPolygons.Count < 20) throw new InvalidOperationException("География Европы загружена не полностью.");
    }

    private bool IsLand(Point point)
    {
        foreach (List<Point> polygon in landPolygons)
        {
            bool inside = false;
            for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
            {
                Point a = polygon[i], b = polygon[j];
                if (((a.Y > point.Y) != (b.Y > point.Y)) &&
                    point.X < (b.X - a.X) * (point.Y - a.Y) / (b.Y - a.Y) + a.X)
                    inside = !inside;
            }
            if (inside) return true;
        }
        return false;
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

    private static string MakeIndependentName(Random rng) =>
        IndependentNamePartsA[rng.Next(IndependentNamePartsA.Length)] +
        IndependentNamePartsB[rng.Next(IndependentNamePartsB.Length)];

    private void GenerateRegions()
    {
        regions.Clear();
        mapNeedsRebuild = true;
        if (landPolygons.Count == 0) LoadEuropeLand();

        // A jittered geographic lattice produces hundreds of irregular Voronoi provinces.
        var sites = new List<Point>();
        var rng = new Random(241);
        const int columns = 34, rows = 25;
        for (int row = 0; row < rows; row++)
        for (int column = 0; column < columns; column++)
        {
            var point = new Point(
                .025 + (column + .5 + (rng.NextDouble() - .5) * .68) * .95 / columns,
                .025 + (row + .5 + (rng.NextDouble() - .5) * .68) * .95 / rows);
            if (IsLand(point)) sites.Add(point);
        }

        // Every neural power receives exactly one initial capital province.
        var capitalSites = CapitalLocations.Select(c => GeoToMap(c.Longitude, c.Latitude)).ToArray();
        var capitalRegionIds = new HashSet<int>();
        for (int faction = 0; faction < capitalSites.Length; faction++)
        {
            int best = Enumerable.Range(0, sites.Count)
                .Where(i => !capitalRegionIds.Contains(i))
                .OrderBy(i => DistanceSquared(sites[i], capitalSites[faction]))
                .First();
            capitalRegionIds.Add(best);
        }

        var reservedOwners = new Dictionary<int, int>();
        int[] reserved = capitalRegionIds.ToArray();
        for (int faction = 0; faction < capitalSites.Length; faction++)
        {
            int best = reserved.Where(i => !reservedOwners.ContainsKey(i))
                .OrderBy(i => DistanceSquared(sites[i], capitalSites[faction])).First();
            reservedOwners[best] = faction;
        }

        for (int i = 0; i < sites.Count; i++)
        {
            int id = regions.Count;
            int owner = reservedOwners.TryGetValue(i, out int faction) ? faction : -1;
            string name = owner >= 0 ? nations[owner].Name + " · столица" : MakeIndependentName(rng);
            regions.Add(new RegionState
            {
                Id = id, Owner = owner, IndependentStateId = id, Name = name,
                X = sites[i].X, Y = sites[i].Y, IsCapital = owner >= 0,
                Development = owner >= 0 ? 2 : rng.Next(0, 2),
                Fortification = owner >= 0 ? 1 : 0,
                Population = owner >= 0 ? 45000 : rng.Next(1200, 9000),
                Wealth = owner >= 0 ? 8000 : rng.Next(120, 900),
                Ai = owner >= 0 ? 3 : 0,
                Troops = owner >= 0 ? 80 : rng.Next(2, 9)
            });
        }
        if (regions.Count < 250) throw new InvalidOperationException("Недостаточно регионов для карты Европы.");
        BuildRegionCells();
        BuildRegionNeighborCache();
        mapNeedsRebuild = true;
        landGeometry = null;
    }

    private void BuildRegionCells()
    {
        regionCells.Clear();
        for (int i = 0; i < regions.Count; i++)
        {
            var cell = new List<Point> { new(0,0), new(1,0), new(1,1), new(0,1) };
            Point site = new(regions[i].X, regions[i].Y);
            for (int j = 0; j < regions.Count && cell.Count > 0; j++)
            {
                if (i == j) continue;
                cell = ClipCell(cell, site, new Point(regions[j].X, regions[j].Y));
            }
            regionCells.Add(cell.ToArray());
        }
    }

    private void BuildRegionNeighborCache()
    {
        regionNeighbors.Clear();
        for (int i = 0; i < regions.Count; i++) regionNeighbors[i] = new List<int>();
        for (int i = 0; i < regions.Count; i++)
        for (int j = i + 1; j < regions.Count; j++)
        {
            if (DistanceSquared(new Point(regions[i].X, regions[i].Y), new Point(regions[j].X, regions[j].Y)) >= .0035) continue;
            regionNeighbors[i].Add(j);
            regionNeighbors[j].Add(i);
        }
    }

    private bool AreRegionsNeighbors(RegionState a, RegionState b) =>
        regionNeighbors.TryGetValue(a.Id, out List<int>? neighbors) && neighbors.Contains(b.Id);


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
        SavePreferences();
        mapNeedsRebuild = true;
        DrawMap();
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

    private void LoadPreferences()
    {
        try
        {
            if (File.Exists(PreferencesPath))
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(PreferencesPath));
                if (doc.RootElement.TryGetProperty("lightTheme", out JsonElement value) &&
                    (value.ValueKind == JsonValueKind.True || value.ValueKind == JsonValueKind.False))
                    lightTheme = value.GetBoolean();
            }
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine("Preferences load failed: " + ex.Message); }
    }

    private void SavePreferences()
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(PreferencesPath)!);
            string temp = PreferencesPath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(new { lightTheme }));
            File.Move(temp, PreferencesPath, true);
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine("Preferences save failed: " + ex.Message); }
    }

    private void SetThemeBrush(string key, string color)
    {
        Resources[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)!);
    }

    public MainWindow()
    {
        InitializeComponent();
        LoadPreferences();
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
        SizeChanged += (_, _) => { mapNeedsRebuild = true; DrawMap(); };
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
        LoadEuropeLand();
        GenerateRegions();
    }

    private void DrawMap()
    {
        if (MapCanvas.ActualWidth < 10 || MapCanvas.ActualHeight < 10 ||
            nations.Count != 8 || regions.Count < 200 || landPolygons.Count == 0) return;

        double width = MapCanvas.ActualWidth, height = MapCanvas.ActualHeight;
        MapCanvas.RenderTransform = new MatrixTransform(new Matrix(mapZoom, 0, 0, mapZoom, mapPan.X, mapPan.Y));
        bool sizeChanged = Math.Abs(width - lastMapWidth) > .5 || Math.Abs(height - lastMapHeight) > .5;
        if (!mapNeedsRebuild && !sizeChanged) return;

        mapNeedsRebuild = false;
        lastMapWidth = width;
        lastMapHeight = height;
        MapCanvas.Children.Clear();
        regionHitGeometries.Clear();
        regionHitIds.Clear();
        if (regionCells.Count != regions.Count) BuildRegionCells();

        double mw = Math.Max(1, width - 24), mh = Math.Max(1, height - 24);
        Point Screen(Point p) => new(12 + p.X * mw, 12 + p.Y * mh);
        MapCanvas.Children.Add(new Rectangle { Width = width, Height = height,
            Fill = new SolidColorBrush(Color.FromRgb(181,207,218)), IsHitTestVisible = false });

        var land = new GeometryGroup { FillRule = FillRule.Nonzero };
        foreach (List<Point> polygon in landPolygons)
        {
            if (polygon.Count < 3) continue;
            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open())
            {
                ctx.BeginFigure(Screen(polygon[0]), true, true);
                ctx.PolyLineTo(polygon.Skip(1).Select(Screen).ToList(), true, false);
            }
            geometry.Freeze();
            land.Children.Add(geometry);
        }
        land.Freeze();
        landGeometry = land;
        MapCanvas.Children.Add(new System.Windows.Shapes.Path
        {
            Data = land, Fill = new SolidColorBrush(Color.FromRgb(224,222,204)),
            Stroke = new SolidColorBrush(Color.FromRgb(95,112,111)), StrokeThickness = 1.2,
            IsHitTestVisible = false
        });

        var ownerGeometries = Enumerable.Range(-1, nations.Count + 1).ToDictionary(owner => owner, _ => new GeometryGroup());
        for (int i = 0; i < regions.Count; i++)
        {
            RegionState region = regions[i];
            Point[] cell = regionCells[i];
            if (cell.Length < 3) continue;
            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open())
            {
                ctx.BeginFigure(Screen(cell[0]), true, true);
                ctx.PolyLineTo(cell.Skip(1).Select(Screen).ToList(), true, false);
            }
            geometry.Freeze();
            var clipped = new CombinedGeometry(GeometryCombineMode.Intersect, geometry, land);
            clipped.Freeze();
            regionHitGeometries.Add(clipped);
            regionHitIds.Add(i);
            ownerGeometries[region.Owner].Children.Add(clipped);
            Point center = Screen(new Point(region.X, region.Y));
            DrawRegionInfrastructure(region, center);
            if (region.IsCapital && region.Owner >= 0)
            {
                var capital = new Ellipse { Width = 10, Height = 10, Fill = Brushes.White,
                    Stroke = Brushes.Black, StrokeThickness = 1.5, IsHitTestVisible = false,
                    ToolTip = "Столица " + nations[region.Owner].Name };
                Canvas.SetLeft(capital, center.X - 5); Canvas.SetTop(capital, center.Y - 5);
                MapCanvas.Children.Add(capital);
                AddLabel(nations[region.Owner].Tag, center.X, center.Y - 16, 10, true,
                    GetReadableTextColor(nations[region.Owner].Color));
            }
        }
        foreach (var group in ownerGeometries)
        {
            if (group.Value.Children.Count == 0) continue;
            group.Value.Freeze();
            Color fill = group.Key >= 0 ? nations[group.Key].Color : Color.FromRgb(178,184,176);
            MapCanvas.Children.Add(new System.Windows.Shapes.Path { Data = group.Value,
                Fill = new SolidColorBrush(fill), Stroke = new SolidColorBrush(Color.FromRgb(43,61,69)),
                StrokeThickness = .55, IsHitTestVisible = false });
        }
        int selectedHit = regionHitIds.IndexOf(selectedRegion);
        if (selectedHit >= 0)
            MapCanvas.Children.Add(new System.Windows.Shapes.Path { Data = regionHitGeometries[selectedHit],
                Fill = Brushes.Transparent, Stroke = Brushes.White, StrokeThickness = 2.2, IsHitTestVisible = false });
        AddLabel("ЕВРОПА · " + regions.Count + " РЕГИОНОВ", width / 2, 8, 11, true, Colors.White);
    }

    private void MapCanvas_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs args)
    {
        Point point = args.GetPosition(MapCanvas);
        int hit = -1;
        for (int i = 0; i < regionHitGeometries.Count; i++)
            if (regionHitGeometries[i].FillContains(point)) { hit = regionHitIds[i]; break; }
        if (hit < 0 || hit >= regions.Count) return;
        selectedRegion = hit;
        selected = regions[hit].Owner >= 0 ? regions[hit].Owner : -1;
        mapNeedsRebuild = true;
        DrawMap(); UpdateUi(); args.Handled = true;
    }

    private string GetIndependentStateName(RegionState region) =>
        regions.FirstOrDefault(r => r.Id == region.IndependentStateId)?.Name ?? region.Name;

    private void DrawRegionInfrastructure(RegionState region, Point center)
    {
        double scale = Math.Clamp(0.55 + region.Development * 0.06, 0.55, 1.0);
        if (region.Schools > 0)
            DrawBuilding(center.X - 10 * scale, center.Y - 7 * scale, 9 * scale, 8 * scale,
                Color.FromRgb(239,233,207), true);
        if (region.Academies > 0)
            DrawBuilding(center.X + 2 * scale, center.Y - 8 * scale, 10 * scale, 8 * scale,
                Color.FromRgb(106,157,196), false);
        if (region.Factories > 0) DrawFactory(center.X - 5 * scale, center.Y + 4 * scale);
        if (region.Roads > 0)
            MapCanvas.Children.Add(new Line { X1 = center.X - 13 * scale, Y1 = center.Y + 11 * scale,
                X2 = center.X + 13 * scale, Y2 = center.Y + 11 * scale,
                Stroke = new SolidColorBrush(Color.FromRgb(105,92,75)), StrokeThickness = 1.3,
                IsHitTestVisible = false });
        if (region.Owner < 0 && region.Development == 0)
        {
            var dot = new Ellipse { Width = 3, Height = 3, Fill = Brushes.WhiteSmoke,
                IsHitTestVisible = false };
            Canvas.SetLeft(dot, center.X - 1.5); Canvas.SetTop(dot, center.Y - 1.5);
            MapCanvas.Children.Add(dot);
        }
    }

    private void MapCanvas_MouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs args)
    {
        Point cursor = args.GetPosition(MapCanvas);
        double oldZoom = mapZoom;
        mapZoom = Math.Clamp(mapZoom * (args.Delta > 0 ? 1.15 : 1 / 1.15), 0.65, 3.5);
        double ratio = mapZoom / oldZoom;
        mapPan = new Vector(cursor.X - (cursor.X - mapPan.X) * ratio,
                            cursor.Y - (cursor.Y - mapPan.Y) * ratio);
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
        MapCanvas.RenderTransform = new MatrixTransform(new Matrix(mapZoom, 0, 0, mapZoom, mapPan.X, mapPan.Y));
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

    private string FormatRegionInfo(RegionState region)
    {
        string owner = region.Owner >= 0 ? nations[region.Owner].Name : GetIndependentStateName(region) + " · независимое государство";
        return $"{region.Name}\n{owner}\nНаселение: {region.Population:N0} · казна: {Cash(region.Wealth)}\nРазвитие: {region.Development} · школы: {region.Schools} · дороги: {region.Roads} · академии: {region.Academies} · заводы: {region.Factories}";
    }

    private void UpdateUi()
    {
        bool hasSelection = selected >= 0 && selected < nations.Count;
        DevelopmentPanel.IsEnabled = hasSelection && IsPlayerControlled(selected);
        RegionUpgradeButton.IsEnabled = selectedRegion >= 0 && selectedRegion < regions.Count &&
            regions[selectedRegion].Owner == player;
        RegionInfoText.Text = selectedRegion >= 0 && selectedRegion < regions.Count
            ? FormatRegionInfo(regions[selectedRegion])
            : $"Карта Европы · {regions.Count} регионов. Каждая нейросеть начинает с одной столицы; остальные земли — независимые микрогосударства.";
        if (hasSelection) RefreshUpgradePanel(nations[selected]);
        if (hasSelection) RefreshBorderControls();
        bool canAttackRegion = selectedRegion >= 0 && selectedRegion < regions.Count &&
            regions[selectedRegion].Owner != player &&
            regions.Any(r => r.Owner == player && AreRegionsNeighbors(r, regions[selectedRegion]));
        AttackButton.IsEnabled = player >= 0 && canAttackRegion;
        if (!hasSelection)
        {
            if (selectedRegion >= 0 && selectedRegion < regions.Count)
            {
                RegionState region = regions[selectedRegion];
                CountryTitle.Text = region.Owner >= 0 ? nations[region.Owner].Name : GetIndependentStateName(region);
                SelectedInfo.Text = region.Owner >= 0
                    ? "Регион государства. Для управления выбери собственную территорию."
                    : "Независимое микрогосударство. Оно самостоятельно копит средства, развивает инфраструктуру и может расширяться на соседние нейтральные регионы.";
                BuildingsText.Text = FormatRegionInfo(region);
            }
            else
            {
                CountryTitle.Text = "Государство не выбрано";
                SelectedInfo.Text = "Выбери регион на карте.";
                BuildingsText.Text = "";
            }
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
        mapNeedsRebuild = true;
        region.Wealth = (int)Math.Min(int.MaxValue, (long)region.Wealth + 120);
        region.Development = GameRules.IncrementClamped(region.Development);
        region.Fortification = GameRules.IncrementClamped(region.Fortification);
        region.Roads = GameRules.IncrementClamped(region.Roads);
        country.Roads = GameRules.IncrementClamped(country.Roads);
        country.Life = Math.Min(100, country.Life + 1);
        Log($"{region.Name}: регион развит до уровня {region.Development} за {Cash(cost)}.");
        UpdateUi(); DrawMap(); SaveAutosave();
    }

    private void Build_Click(object sender, RoutedEventArgs args)
    {
        if (player < 0 || player >= nations.Count || selected < 0 || selected >= nations.Count ||
            !IsPlayerControlled(selected) || sender is not Button button || button.Tag is not string key)
            return;

        if (selectedRegion < 0 || selectedRegion >= regions.Count || regions[selectedRegion].Owner != player)
        {
            Log("Сначала выбери свой регион на карте — постройки размещаются в нём.");
            return;
        }
        Nation country = nations[player];
        RegionState region = regions[selectedRegion];
        int level = key switch
        {
            "school" => region.Schools, "road" => region.Roads, "academy" => region.Academies,
            "factory" => region.Factories, "ai" => region.Ai, "tank" => region.Troops, _ => 0
        };
        long cost = GameRules.GetUpgradeCost(key, level);
        if (cost == 0) return;
        if (key == "tank" && region.Factories == 0)
        {
            Log("Для размещения техники сначала построй завод в этом регионе.");
            return;
        }
        if (country.Wealth < cost)
        {
            Log($"В казне страны «{country.Name}» недостаточно средств.");
            return;
        }
        country.Wealth -= cost;
        mapNeedsRebuild = true;
        switch (key)
        {
            case "school": region.Schools++; country.Schools++; country.Education = Math.Min(100, country.Education + 2); break;
            case "road": region.Roads++; country.Roads++; break;
            case "academy": region.Academies++; country.Academies++; country.Coders = GameRules.AddClamped(country.Coders, 1_500, GameRules.MaxCoders); country.Education = Math.Min(100, country.Education + 3); break;
            case "factory": region.Factories++; country.Factories++; break;
            case "ai": region.Ai++; country.Ai++; break;
            case "tank": region.Troops += 10; country.Tanks++; country.Troops += 10; break;
        }
        region.Development = GameRules.IncrementClamped(region.Development);
        Log($"{UpgradeName(key)} построено в регионе «{region.Name}» за {Cash(cost)}.");
        UpdateUi();
        DrawMap();
    }

    private void Attack_Click(object sender, RoutedEventArgs args)
    {
        if (selectedRegion < 0 || selectedRegion >= regions.Count || player < 0 || player >= nations.Count)
        { Log("Выбери соседний регион на карте."); return; }
        RegionState target = regions[selectedRegion];
        if (target.Owner == player) return;
        bool adjacent = regions.Any(owned => owned.Owner == player && AreRegionsNeighbors(owned, target));
        if (!adjacent) { Log("Захватывать можно только соседний регион."); return; }
        Nation attacker = nations[player];
        int defense = target.Owner >= 0
            ? nations[target.Owner].Troops / 2 + nations[target.Owner].Ai * 8
            : target.Troops * 8 + target.Development * 9 + target.Fortification * 16;
        int attackPower = attacker.Troops + attacker.Tanks * 20 + attacker.Ai * 12 +
            attacker.Factories * 8 + random.Next(100);
        int defensePower = defense + random.Next(60);
        attacker.Troops = Math.Max(0, attacker.Troops - Math.Max(1, defensePower / 55));
        if (attackPower > defensePower)
        {
            string previous = target.Owner >= 0 ? nations[target.Owner].Name : GetIndependentStateName(target);
            mapNeedsRebuild = true;
            target.Owner = player;
            target.IndependentStateId = target.Id;
            target.Name = nations[player].Name + " · регион " + (target.Id + 1);
            target.Development = Math.Max(0, target.Development - 1);
            target.Troops = 0;
            attacker.Wealth = GameRules.AddClamped(attacker.Wealth, 180, GameRules.MaxMoney);
            selected = player;
            Log($"{target.Name} перешёл под контроль {attacker.Name}. Прежний владелец: {previous}.");
        }
        else Log($"Регион {GetIndependentStateName(target)} удержал независимость.");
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
        if (month % 4 == 0) SaveAutosave();
    }

    private void RunRegionalAiTurn()
    {
        // The eight neural powers expand from their single capitals into adjacent land.
        for (int faction = 0; faction < nations.Count; faction++)
        {
            if (faction == player || nations[faction].OverlordIndex >= 0) continue;
            var frontier = regions.Where(r => r.Owner == faction &&
                regions.Any(other => other.Owner != faction && AreRegionsNeighbors(r, other))).ToList();
            var candidates = regions.Where(r => r.Owner != faction &&
                frontier.Any(owned => AreRegionsNeighbors(owned, r)))
                .OrderBy(r => r.Owner >= 0 ? 100 + r.Development : r.Development + r.Fortification * 2)
                .Take(6).ToList();
            if (candidates.Count == 0) continue;
            RegionState target = candidates[random.Next(candidates.Count)];
            int power = nations[faction].Ai * 3 + nations[faction].Troops / 8 +
                nations[faction].Factories * 5 + random.Next(100);
            int resistance = target.Owner >= 0
                ? nations[target.Owner].Ai * 2 + nations[target.Owner].Troops / 12 + target.Fortification * 20 + 40
                : target.Troops * 7 + target.Fortification * 12 + target.Development * 6 + 12;
            if (power > resistance)
            {
                string oldOwner = target.Owner >= 0 ? nations[target.Owner].Name : GetIndependentStateName(target);
                mapNeedsRebuild = true;
                target.Owner = faction;
                target.IndependentStateId = target.Id;
                target.Name = nations[faction].Name + " · регион " + (target.Id + 1);
                target.Development = Math.Max(0, target.Development - 1);
                Log($"{nations[faction].Name} расширилась: захвачен регион у {oldOwner}.");
            }
        }

        // Independent microstates slowly improve and occasionally absorb a neighbouring neutral province.
        foreach (RegionState state in regions.Where(r => r.Owner < 0).ToList())
        {
            state.Wealth = Math.Min(int.MaxValue, state.Wealth + 3 + state.Development);
            state.Population = Math.Min(100_000, state.Population + Math.Max(1, state.Population / 900));
            if (state.Wealth >= 650 && random.NextDouble() < .18)
            {
                state.Wealth -= 450;
                state.Development = GameRules.IncrementClamped(state.Development);
                if (random.Next(3) == 0) state.Schools++;
                else if (random.Next(2) == 0) state.Roads++;
                else state.Factories++;
                mapNeedsRebuild = true;
            }
            if (state.Development < 3 || state.Troops < 8 || random.NextDouble() > .035) continue;
            RegionState? target = regions.Where(r => r.Owner < 0 && r.IndependentStateId != state.IndependentStateId &&
                AreRegionsNeighbors(state, r)).OrderBy(r => r.Development + r.Fortification).FirstOrDefault();
            if (target is null) continue;
            mapNeedsRebuild = true;
            target.IndependentStateId = state.IndependentStateId;
            target.Name = state.Name;
            target.Development = Math.Max(target.Development, 1);
            state.Troops = Math.Max(1, state.Troops - 1);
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
        public int MapVersion { get; set; } = 2;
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
            Regions = regions.Select(r => new RegionState { Id = r.Id, Owner = r.Owner,
                IndependentStateId = r.IndependentStateId, Name = r.Name, X = r.X, Y = r.Y,
                IsCapital = r.IsCapital, Development = r.Development, Fortification = r.Fortification,
                Schools = r.Schools, Roads = r.Roads, Academies = r.Academies, Factories = r.Factories,
                Ai = r.Ai, Population = r.Population, Wealth = r.Wealth, Troops = r.Troops }).ToList(),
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
            if (backup.MapVersion == 2 && backup.Regions is { Count: >= 200 })
            {
                regions.Clear();
                regions.AddRange(backup.Regions.Where(r => r.Id >= 0 && r.Owner >= -1 && r.Owner < nations.Count)
                    .OrderBy(r => r.Id).Take(1200));
                BuildRegionCells();
                BuildRegionNeighborCache();
                mapNeedsRebuild = true;
            }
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
            if (backup.MapVersion == 2 && backup.Regions is { Count: >= 200 })
            {
                regions.Clear();
                regions.AddRange(backup.Regions.Where(r => r.Id >= 0 && r.Owner >= -1 && r.Owner < nations.Count &&
                    double.IsFinite(r.X) && double.IsFinite(r.Y) && r.X is >= 0 and <= 1 && r.Y is >= 0 and <= 1)
                    .OrderBy(r => r.Id).Take(1200));
                BuildRegionCells();
                mapNeedsRebuild = true;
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
        if (player < 0 || player >= nations.Count) return;
        try
        {
            Directory.CreateDirectory(BackupFolder);
            string path = System.IO.Path.Combine(BackupFolder, $"NEXUS-{nations[player].Name}-{DateTime.Now:yyyyMMdd-HHmmss}.json");
            File.WriteAllText(path, JsonSerializer.Serialize(CreateBackupSnapshot(), BackupJsonOptions));
            Log("Создан бэкап: " + System.IO.Path.GetFileName(path));
            OpenBackupManager(path);
        }
        catch (Exception ex) { MessageBox.Show(this, "Не удалось создать бэкап:\\n" + ex.Message, "Ошибка сохранения", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private List<BackupListItem> GetBackupItems()
    {
        Directory.CreateDirectory(BackupFolder);
        return Directory.EnumerateFiles(BackupFolder, "*.json").Select(path => new FileInfo(path))
            .OrderByDescending(file => file.LastWriteTimeUtc)
            .Select(file => new BackupListItem(file.Name, $"{file.LastWriteTime:dd.MM.yyyy HH:mm} · {Math.Max(1, file.Length / 1024)} КБ", file.FullName)).ToList();
    }

    private void OpenBackupManager(string? preselectPath = null)
    {
        Directory.CreateDirectory(BackupFolder);
        var dialog = new Window { Title = "Резервные копии NEXUS", Width = 620, Height = 470, MinWidth = 520, MinHeight = 380,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Owner = this, ResizeMode = ResizeMode.CanResize,
            Background = new SolidColorBrush(Color.FromRgb(19,31,43)), Foreground = Brushes.White };
        var root = new DockPanel { Margin = new Thickness(18) };
        var heading = new StackPanel { Margin = new Thickness(0,0,0,12) };
        heading.Children.Add(new TextBlock { Text = "Мои миры и резервные копии", FontSize = 21, FontWeight = FontWeights.Bold });
        heading.Children.Add(new TextBlock { Text = "Выбери сохранение, чтобы продолжить с него. Ненужные копии можно удалить.",
            Foreground = Brushes.LightGray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,5,0,0) });
        DockPanel.SetDock(heading, Dock.Top); root.Children.Add(heading);
        var list = new ListBox { Background = new SolidColorBrush(Color.FromRgb(29,45,59)), Foreground = Brushes.White,
            BorderThickness = new Thickness(0), Padding = new Thickness(8), Margin = new Thickness(0,0,0,12), FontSize = 13 };
        void RefreshList()
        {
            list.ItemsSource = GetBackupItems();
            if (preselectPath is not null)
                list.SelectedItem = list.Items.Cast<BackupListItem>().FirstOrDefault(x => string.Equals(x.Path, preselectPath, StringComparison.OrdinalIgnoreCase));
            if (list.SelectedIndex < 0 && list.Items.Count > 0) list.SelectedIndex = 0;
        }
        RefreshList(); root.Children.Add(list);
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        DockPanel.SetDock(buttons, Dock.Bottom); root.Children.Add(buttons);
        Button MakeButton(string label, Color color)
        {
            var button = new Button { Content = label, Padding = new Thickness(13,9,13,9), Margin = new Thickness(4),
                Background = new SolidColorBrush(color), Foreground = Brushes.White, MinWidth = 95 };
            buttons.Children.Add(button); return button;
        }
        var save = MakeButton("Создать бэкап", Color.FromRgb(39,118,95));
        var load = MakeButton("Загрузить", Color.FromRgb(54,86,109));
        var delete = MakeButton("Удалить", Color.FromRgb(113,61,69));
        var fresh = MakeButton("Новый мир", Color.FromRgb(91,83,139));
        var close = MakeButton("Закрыть", Color.FromRgb(60,70,80));
        load.IsEnabled = delete.IsEnabled = list.SelectedItem is not null;
        list.SelectionChanged += (_, _) => load.IsEnabled = delete.IsEnabled = list.SelectedItem is not null;
        save.Click += (_, _) =>
        {
            if (player < 0 || player >= nations.Count) return;
            string path = System.IO.Path.Combine(BackupFolder, $"NEXUS-{nations[player].Name}-{DateTime.Now:yyyyMMdd-HHmmss-fff}.json");
            File.WriteAllText(path, JsonSerializer.Serialize(CreateBackupSnapshot(), BackupJsonOptions));
            preselectPath = path; RefreshList(); Log("Создан бэкап: " + System.IO.Path.GetFileName(path));
        };
        load.Click += (_, _) =>
        {
            if (list.SelectedItem is not BackupListItem item) return;
            try { RestoreBackupFromFile(item.Path); dialog.DialogResult = true; dialog.Close(); }
            catch (Exception ex) { MessageBox.Show(dialog, "Не удалось загрузить бэкап:\\n" + ex.Message, "Ошибка загрузки", MessageBoxButton.OK, MessageBoxImage.Error); }
        };
        delete.Click += (_, _) =>
        {
            if (list.SelectedItem is not BackupListItem item) return;
            if (MessageBox.Show(dialog, $"Удалить копию «{item.Name}»? Это действие нельзя отменить.", "Удаление бэкапа",
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            File.Delete(item.Path); preselectPath = null; RefreshList();
        };
        fresh.Click += (_, _) =>
        {
            if (MessageBox.Show(dialog, "Создать новый мир? Текущая кампания будет заменена, но ручные бэкапы останутся.",
                "Новая игра", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            dialog.Tag = "new-world"; dialog.DialogResult = true; dialog.Close();
        };
        close.Click += (_, _) => dialog.Close();
        dialog.Content = root; dialog.ShowDialog();
        if (Equals(dialog.Tag, "new-world")) NewGame_Click(this, new RoutedEventArgs());
    }

    private void LoadBackup_Click(object sender, RoutedEventArgs args) => OpenBackupManager();

    private void RestoreBackupFromFile(string path)
    {
        BackupData? backup = JsonSerializer.Deserialize<BackupData>(File.ReadAllText(path));
        if (backup is null || backup.FormatVersion != 1 || backup.Nations.Count != 8 || backup.Player < 0 ||
            backup.Player >= backup.Nations.Count || backup.Nations.Select(n => n.Name).Distinct(StringComparer.Ordinal).Count() != 8 ||
            backup.Nations.Any(n => string.IsNullOrWhiteSpace(n.Name) || n.Population < 0 || n.Coders < 0 || n.Wealth < 0))
            throw new InvalidDataException("Файл не является корректной резервной копией NEXUS.");

        timer.Stop(); paused = true; CreateInitialNations();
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
            nation.OverlordIndex = saved.OverlordIndex >= 0 && saved.OverlordIndex < nations.Count && saved.OverlordIndex != nations.IndexOf(nation) ? saved.OverlordIndex : -1;
            nation.BorderTanks = (saved.BorderTanks ?? Array.Empty<int>()).Take(8).Select(v => Math.Clamp(v, 0, 1_000_000))
                .Concat(Enumerable.Repeat(0, 8)).Take(8).ToArray();
        }
        if (backup.MapVersion == 2 && backup.Regions is { Count: >= 200 })
        {
            regions.Clear();
            regions.AddRange(backup.Regions.Where(r => r.Id >= 0 && r.Owner >= -1 && r.Owner < nations.Count &&
                double.IsFinite(r.X) && double.IsFinite(r.Y) && r.X is >= 0 and <= 1 && r.Y is >= 0 and <= 1)
                .OrderBy(r => r.Id).Take(1200));
            BuildRegionCells();
            BuildRegionNeighborCache();
        }
        player = backup.Player; selected = backup.Selected >= 0 && backup.Selected < nations.Count ? backup.Selected : player;
        selectedRegion = -1; month = Math.Clamp(backup.Month, 1, 12); year = Math.Clamp(backup.Year, 1, int.MaxValue);
        EventList.Items.Clear(); foreach (string entry in backup.Events.Take(25)) EventList.Items.Add(entry);
        mapNeedsRebuild = true; PauseButton.Content = "Продолжить";
        UpdateUi(); DrawMap(); SaveAutosave(); Log("Кампания восстановлена из резервной копии.");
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