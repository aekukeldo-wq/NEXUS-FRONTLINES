using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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

            long upkeep = 0;
            upkeep = AddBounded(upkeep, (long)Math.Max(0, Schools) * 8);
            upkeep = AddBounded(upkeep, (long)Math.Max(0, Roads) * 10);
            upkeep = AddBounded(upkeep, (long)Math.Max(0, Academies) * 20);
            upkeep = AddBounded(upkeep, (long)Math.Max(0, Factories) * 35);
            upkeep = AddBounded(upkeep, (long)Math.Max(0, Ai) * 20);
            upkeep = AddBounded(upkeep, (long)Math.Max(0, Tanks) * 8);
            return Math.Max(0, income - upkeep);
        }
    }

    private static long AddBounded(long left, long right)
    {
        if (right <= 0) return left;
        return left >= GameRules.MaxIncome - right ? GameRules.MaxIncome : left + right;
    }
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
        if (maximum <= 0) return 0;
        value = Math.Clamp(value, 0, maximum);
        if (delta < 0)
        {
            if (value == 0 || delta <= -value) return 0;
            return value + delta;
        }
        if (delta == 0) return value;
        return delta >= maximum - value ? maximum : value + delta;
    }

    public static int IncrementClamped(int value) =>
        value == int.MaxValue ? value : value + 1;

    public static int AddClampedInt(int value, int delta, int maximum = int.MaxValue)
    {
        if (maximum <= 0) return 0;
        value = Math.Clamp(value, 0, maximum);
        if (delta < 0)
        {
            if (value == 0 || delta <= -value) return 0;
            return value + delta;
        }
        if (delta == 0) return value;
        return delta >= maximum - value ? maximum : value + delta;
    }

    public static long GetUpgradeCost(string key, int currentLevel)
    {
        long baseCost = key switch
        {
            "school" => 300,
            "road" => 250,
            "academy" => 500,
            "factory" => 650,
            "ai" => 450,
            "tank" => 400,
            _ => 0
        };
        double growth = key switch
        {
            "school" => 1.15,
            "road" => 1.14,
            "academy" => 1.17,
            "factory" => 1.18,
            "ai" => 1.25,
            "tank" => 1.16,
            _ => 1.0
        };
        if (baseCost == 0) return 0;
        double scaled = baseCost * Math.Pow(growth, Math.Max(0, currentLevel));
        return !double.IsFinite(scaled) || scaled >= MaxMoney
            ? MaxMoney
            : Math.Max(baseCost, (long)Math.Ceiling(scaled));
    }
}

public partial class MainWindow : Window
{
    private const long MaxBackupFileSizeBytes = 10 * 1024 * 1024;
    private const int MaxRegionsCount = 1200;
    private const double MinLongitude = -13, MaxLongitude = 45, MinLatitude = 34, MaxLatitude = 73;

    // Lightweight phase timings are emitted only in Debug builds so profiling does
    // not add measurable work or log noise to ordinary release sessions.
    [System.Diagnostics.Conditional("DEBUG")]
    private static void TracePerformance(string phase, long elapsedTicks, int itemCount = 0)
    {
        double milliseconds = elapsedTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        System.Diagnostics.Debug.WriteLine(
            $"[NEXUS PERF] {phase}: {milliseconds:F2} ms; items={itemCount}");
    }

    private static long StartPerformanceTimer() => System.Diagnostics.Stopwatch.GetTimestamp();

    private static void FinishPerformanceTimer(string phase, long startedAt, int itemCount = 0) =>
        TracePerformance(phase, System.Diagnostics.Stopwatch.GetTimestamp() - startedAt, itemCount);

    private readonly List<Nation> nations = new();
    private readonly List<RegionState> regions = new();
    private readonly Dictionary<int, int> regionIndexById = new();
    private int selectedRegion = -1;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly DispatcherTimer resizeDebounceTimer = new() { Interval = TimeSpan.FromMilliseconds(90) };
    private readonly Random random = new();
    private readonly object autosaveLock = new();
    private long autosaveSequence;
    private int autosaveWorkerScheduled;
    private bool capitalLayerDirty;
    private int player = -1;
    private int selected = -1;
    private int lastBorderRefreshSelected = -2;
    private int lastBorderRefreshTanks = -1;
    private int month = 1;
    private int year = 1;
    private bool paused = true;

    private readonly List<List<Point>> landPolygons = new();
    private readonly List<Rect> landPolygonBounds = new();
    private GeometryGroup? landGeometry;
    private readonly List<Point[]> regionCells = new();
    private readonly List<Geometry> regionGeometries = new();
    private readonly List<System.Windows.Shapes.Path> regionPaths = new();
    private readonly List<FrameworkElement?> regionInfraElements = new();
    private readonly Dictionary<int, List<int>> regionNeighbors = new();
    private readonly List<(Point A, Point B, int FirstIndex, int SecondIndex)> sharedRegionEdges = new();
    private Canvas? countryBordersLayer;
    private readonly record struct RegionEdgeKey(long X1, long Y1, long X2, long Y2);
    private readonly Dictionary<(int X, int Y), List<int>> regionHitBuckets = new();
    private const double RegionHitBucketSize = 0.035;

    private Canvas? regionsClipHost;
    private Canvas? infraLayer;
    private Canvas? capitalsLayer;
    private System.Windows.Shapes.Path? selectedRegionPath;
    private readonly MatrixTransform mapTransform = new();

    private readonly SolidColorBrush oceanBrush = Freeze(new SolidColorBrush(Color.FromRgb(181, 207, 218)));
    private readonly SolidColorBrush landBrush = Freeze(new SolidColorBrush(Color.FromRgb(224, 222, 204)));
    private readonly SolidColorBrush coastStrokeBrush = Freeze(new SolidColorBrush(Color.FromRgb(95, 112, 111)));
    private readonly SolidColorBrush borderStrokeBrush = Freeze(new SolidColorBrush(Color.FromRgb(43, 61, 69)));
    private readonly SolidColorBrush neutralFillBrush = Freeze(new SolidColorBrush(Color.FromRgb(178, 184, 176)));
    private readonly SolidColorBrush schoolFillBrush = Freeze(new SolidColorBrush(Color.FromRgb(239, 233, 207)));
    private readonly SolidColorBrush schoolWindowBrush = Freeze(new SolidColorBrush(Color.FromRgb(133, 190, 225)));
    private readonly SolidColorBrush academyFillBrush = Freeze(new SolidColorBrush(Color.FromRgb(106, 157, 196)));
    private readonly SolidColorBrush factoryFillBrush = Freeze(new SolidColorBrush(Color.FromRgb(184, 116, 75)));
    private readonly SolidColorBrush roofFillBrush = Freeze(new SolidColorBrush(Color.FromRgb(65, 77, 85)));
    private readonly SolidColorBrush roadStrokeBrush = Freeze(new SolidColorBrush(Color.FromRgb(105, 92, 75)));
    private readonly SolidColorBrush defaultLabelBrush = Freeze(new SolidColorBrush(Color.FromRgb(28, 48, 59)));
    private readonly SolidColorBrush whiteLabelBrush = Freeze(new SolidColorBrush(Colors.White));
    private readonly SolidColorBrush darkLabelBrush = Freeze(new SolidColorBrush(Color.FromRgb(25, 38, 48)));
    private readonly SolidColorBrush[] nationBrushes = new SolidColorBrush[8];
    private readonly SolidColorBrush[] nationLabelBrushes = new SolidColorBrush[8];

    private bool mapGeometryNeedsRebuild = true;
    private double lastMapWidth = -1, lastMapHeight = -1;
    private readonly HashSet<int> dirtyRegionOwners = new();
    private readonly HashSet<int> dirtyRegionInfra = new();
    private bool selectionHighlightDirty;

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

    private string PreferencesPath => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NEXUS FRONTLINES", "preferences.json");
    private string BackupFolder => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        "NEXUS FRONTLINES", "Backups");
    private string AutosavePath => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NEXUS FRONTLINES", "autosave.json");

    private sealed record BackupListItem(string Name, string Details, string Path)
    {
        public override string ToString() => Name + "   ·   " + Details;
    }

    private static SolidColorBrush Freeze(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }

    private SolidColorBrush GetOwnerBrush(int owner) =>
        owner >= 0 && owner < nationBrushes.Length && nationBrushes[owner] is not null
            ? nationBrushes[owner]
            : neutralFillBrush;

    private static bool AreNeighbors(int a, int b) =>
        a >= 0 && a < 8 && b >= 0 && b < 8 && a != b &&
        Math.Abs(a % 4 - b % 4) + Math.Abs(a / 4 - b / 4) == 1;

    private static Point GeoToMap(double longitude, double latitude) =>
        new((longitude - MinLongitude) / (MaxLongitude - MinLongitude),
            (MaxLatitude - latitude) / (MaxLatitude - MinLatitude));

    private void RebuildRegionIndexCache()
    {
        regionIndexById.Clear();
        for (int i = 0; i < regions.Count; i++)
            regionIndexById[regions[i].Id] = i;
    }

    private void LoadEuropeLand()
    {
        landPolygons.Clear();
        landPolygonBounds.Clear();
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
            if (ring.Count >= 3)
            {
                // Keep every exterior ring wound in the same direction. Mixed winding
                // can cancel overlapping land polygons under the Nonzero fill rule and
                // leave tiny unfilled patches along the map edges.
                double signedArea = 0;
                for (int i = 0; i < ring.Count; i++)
                {
                    Point a = ring[i], b = ring[(i + 1) % ring.Count];
                    signedArea += a.X * b.Y - b.X * a.Y;
                }
                if (signedArea < 0) ring.Reverse();
                landPolygons.Add(ring);
                double minX = ring.Min(point => point.X);
                double minY = ring.Min(point => point.Y);
                double maxX = ring.Max(point => point.X);
                double maxY = ring.Max(point => point.Y);
                landPolygonBounds.Add(new Rect(minX, minY, maxX - minX, maxY - minY));
            }
        }
        if (landPolygons.Count < 20)
            throw new InvalidOperationException("География Европы загружена не полностью.");
    }

    private bool IsLand(Point point)
    {
        // Reject polygons by their cached axis-aligned bounds before running the
        // comparatively expensive ray-crossing test. Most European land rings
        // do not overlap a given lattice point, so this avoids scanning vertices.
        for (int polygonIndex = 0; polygonIndex < landPolygons.Count; polygonIndex++)
        {
            if (!landPolygonBounds[polygonIndex].Contains(point)) continue;
            List<Point> polygon = landPolygons[polygonIndex];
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

    private static void ClipCellInPlace(List<Point> input, List<Point> output, Point site, Point other)
    {
        output.Clear();
        if (input.Count == 0) return;
        double nx = other.X - site.X, ny = other.Y - site.Y;
        if (Math.Abs(nx) < 1e-12 && Math.Abs(ny) < 1e-12)
        {
            output.AddRange(input);
            return;
        }
        double limit = (other.X * other.X + other.Y * other.Y - site.X * site.X - site.Y * site.Y) * 0.5;
        Point previous = input[^1];
        double pv = previous.X * nx + previous.Y * ny - limit;
        for (int i = 0; i < input.Count; i++)
        {
            Point current = input[i];
            double cv = current.X * nx + current.Y * ny - limit;
            bool ci = cv <= 0, pi = pv <= 0;
            if (ci != pi)
            {
                double denom = pv - cv;
                if (Math.Abs(denom) > 1e-12)
                {
                    double t = pv / denom;
                    output.Add(new Point(
                        previous.X + (current.X - previous.X) * t,
                        previous.Y + (current.Y - previous.Y) * t));
                }
            }
            if (ci) output.Add(current);
            previous = current;
            pv = cv;
        }
    }

    private static string MakeIndependentName(Random rng) =>
        IndependentNamePartsA[rng.Next(IndependentNamePartsA.Length)] +
        IndependentNamePartsB[rng.Next(IndependentNamePartsB.Length)];

    private void GenerateRegions()
    {
        long generationStartedAt = StartPerformanceTimer();
        regions.Clear();
        mapGeometryNeedsRebuild = true;
        if (landPolygons.Count == 0) LoadEuropeLand();

        // A jittered geographic lattice produces hundreds of irregular Voronoi provinces.
        var sites = new List<Point>();
        var rng = new Random(241);
        // Roughly one quarter of the old province count: fewer, larger regions.
        const int columns = 17, rows = 13;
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
                Id = id,
                Owner = owner,
                IndependentStateId = id,
                Name = name,
                X = sites[i].X,
                Y = sites[i].Y,
                IsCapital = owner >= 0,
                Development = owner >= 0 ? 2 : rng.Next(0, 2),
                Fortification = owner >= 0 ? 1 : 0,
                Population = owner >= 0 ? 45000 : rng.Next(1200, 9000),
                Wealth = owner >= 0 ? 8000 : rng.Next(120, 900),
                Ai = owner >= 0 ? 3 : 0,
                Troops = owner >= 0 ? 80 : rng.Next(2, 9)
            });
        }
        if (regions.Count < 90)
            throw new InvalidOperationException("Недостаточно регионов для карты Европы.");
        RebuildRegionIndexCache();
        long cellsStartedAt = StartPerformanceTimer();
        BuildRegionCells();
        FinishPerformanceTimer("BuildRegionCells", cellsStartedAt, regions.Count);
        long neighborsStartedAt = StartPerformanceTimer();
        BuildRegionNeighborCache();
        FinishPerformanceTimer("BuildRegionNeighborCache", neighborsStartedAt, regions.Count);
        BuildRegionHitIndex();
        FinishPerformanceTimer("GenerateRegions total", generationStartedAt, regions.Count);
        mapGeometryNeedsRebuild = true;
        landGeometry = null;
    }

    private static StreamGeometry CreatePolygonGeometry(IReadOnlyList<Point> points)
    {
        var geometry = new StreamGeometry();
        using (StreamGeometryContext context = geometry.Open())
        {
            context.BeginFigure(points[0], true, true);
            if (points.Count > 1)
            {
                var remaining = new Point[points.Count - 1];
                for (int i = 1; i < points.Count; i++) remaining[i - 1] = points[i];
                context.PolyLineTo(remaining, true, false);
            }
        }
        geometry.Freeze();
        return geometry;
    }

    private static List<Point> GetFlattenedFigurePoints(PathFigure figure)
    {
        var points = new List<Point>(figure.Segments.Count + 1) { figure.StartPoint };
        foreach (PathSegment segment in figure.Segments)
        {
            if (segment is LineSegment line)
                points.Add(line.Point);
            else if (segment is PolyLineSegment polyline)
                points.AddRange(polyline.Points);
        }
        if (points.Count > 1 && DistanceSquared(points[0], points[^1]) < 1e-14)
            points.RemoveAt(points.Count - 1);
        return points;
    }

    private static double PolygonAreaMagnitude(IReadOnlyList<Point> points)
    {
        double area = 0;
        for (int i = 0; i < points.Count; i++)
        {
            Point a = points[i], b = points[(i + 1) % points.Count];
            area += a.X * b.Y - b.X * a.Y;
        }
        return Math.Abs(area) * 0.5;
    }

    private void BuildRegionCells()
    {
        regionCells.Clear();
        int count = regions.Count;
        var sites = new Point[count];
        for (int i = 0; i < count; i++)
            sites[i] = new Point(regions[i].X, regions[i].Y);

        // Intersect each province with individual land rings rather than one large
        // GeometryGroup. The combined mask can contain many disjoint coast/island rings;
        // WPF's CSG flattening may otherwise drop small components in the aggregate.
        // We still keep the single connected component containing the province site.
        var landRingGeometries = landPolygons
            .Where(ring => ring.Count >= 3)
            .Select(CreatePolygonGeometry)
            .ToArray();

        var bufferA = new List<Point>(16);
        var bufferB = new List<Point>(16);
        var candidateIndices = new int[count];
        var candidateDistances = new double[count];

        for (int i = 0; i < count; i++)
        {
            bufferA.Clear();
            bufferA.Add(new Point(0, 0));
            bufferA.Add(new Point(1, 0));
            bufferA.Add(new Point(1, 1));
            bufferA.Add(new Point(0, 1));

            Point site = sites[i];
            int candCount = 0;
            for (int j = 0; j < count; j++)
            {
                if (i == j) continue;
                double dSq = DistanceSquared(site, sites[j]);
                if (dSq > 0.04) continue;
                candidateIndices[candCount] = j;
                candidateDistances[candCount] = dSq;
                candCount++;
            }

            if (candCount == 0)
            {
                for (int j = 0; j < count; j++)
                {
                    if (i == j) continue;
                    candidateIndices[candCount] = j;
                    candidateDistances[candCount] = DistanceSquared(site, sites[j]);
                    candCount++;
                }
            }

            Array.Sort(candidateDistances, candidateIndices, 0, candCount);

            for (int k = 0; k < candCount && bufferA.Count > 0; k++)
            {
                double distSq = candidateDistances[k];
                double maxVertDistSq = 0;
                for (int v = 0; v < bufferA.Count; v++)
                {
                    double vd = DistanceSquared(site, bufferA[v]);
                    if (vd > maxVertDistSq) maxVertDistSq = vd;
                }
                if (distSq > 4.0 * maxVertDistSq + 1e-9) break;

                ClipCellInPlace(bufferA, bufferB, site, sites[candidateIndices[k]]);
                (bufferA, bufferB) = (bufferB, bufferA);
            }

            if (bufferA.Count < 3)
            {
                regionCells.Add(Array.Empty<Point>());
                continue;
            }

            StreamGeometry cellGeometry = CreatePolygonGeometry(bufferA);
            List<Point>? selectedComponent = null;
            List<Point>? largestComponent = null;
            double largestArea = 0;
            const double clippingTolerance = 0.000001;

            // Process each land ring independently. This avoids losing a valid province
            // when a large multi-ring GeometryGroup produces an empty/partial CSG result.
            foreach (Geometry landRing in landRingGeometries)
            {
                Geometry clipped = Geometry.Combine(
                    cellGeometry, landRing, GeometryCombineMode.Intersect,
                    null, clippingTolerance, ToleranceType.Absolute);
                PathGeometry flattened = clipped.GetFlattenedPathGeometry(
                    clippingTolerance, ToleranceType.Absolute);

                foreach (PathFigure figure in flattened.Figures)
                {
                    if (!figure.IsClosed) continue;
                    List<Point> points = GetFlattenedFigurePoints(figure);
                    if (points.Count < 3) continue;

                    double area = PolygonAreaMagnitude(points);
                    if (area > largestArea)
                    {
                        largestArea = area;
                        largestComponent = points;
                    }

                    var figureGeometry = new PathGeometry { FillRule = flattened.FillRule };
                    figureGeometry.Figures.Add(figure.Clone());
                    if (figureGeometry.FillContains(site))
                    {
                        selectedComponent = points;
                        break;
                    }
                }

                if (selectedComponent is not null) break;
            }

            // Sites are sampled on land. If numerical boundary precision prevents the
            // containment test, retain the largest actual land intersection rather than
            // leaving an empty, still-clickable province in the simulation.
            regionCells.Add((selectedComponent ?? largestComponent ?? new List<Point>()).ToArray());
        }
    }

    private void BuildRegionHitIndex()
    {
        regionHitBuckets.Clear();
        for (int i = 0; i < regions.Count; i++)
        {
            RegionState region = regions[i];
            int x = (int)Math.Floor(region.X / RegionHitBucketSize);
            int y = (int)Math.Floor(region.Y / RegionHitBucketSize);
            if (!regionHitBuckets.TryGetValue((x, y), out List<int>? bucket))
                regionHitBuckets[(x, y)] = bucket = new List<int>(8);
            bucket.Add(i);
        }
    }

    private static RegionEdgeKey MakeRegionEdgeKey(Point a, Point b)
    {
        const double precision = 1_000_000;
        long ax = (long)Math.Round(a.X * precision);
        long ay = (long)Math.Round(a.Y * precision);
        long bx = (long)Math.Round(b.X * precision);
        long by = (long)Math.Round(b.Y * precision);
        return ax < bx || (ax == bx && ay <= by)
            ? new RegionEdgeKey(ax, ay, bx, by)
            : new RegionEdgeKey(bx, by, ax, ay);
    }

    private bool IsLandBoundary(Point a, Point b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        double length = Math.Sqrt(dx * dx + dy * dy);
        int samples = Math.Clamp((int)Math.Ceiling(length / .003), 3, 48);
        double nx = length > 1e-9 ? -dy / length * .00002 : 0;
        double ny = length > 1e-9 ? dx / length * .00002 : 0;

        for (int i = 1; i < samples; i++)
        {
            double t = i / (double)samples;
            var point = new Point(a.X + dx * t, a.Y + dy * t);
            if (IsLand(point) ||
                IsLand(new Point(point.X + nx, point.Y + ny)) ||
                IsLand(new Point(point.X - nx, point.Y - ny)))
                return true;
        }
        return false;
    }

    private void BuildRegionNeighborCache()
    {
        regionNeighbors.Clear();
        sharedRegionEdges.Clear();
        var edgeOwners = new Dictionary<RegionEdgeKey, (int RegionIndex, Point A, Point B)>();

        for (int i = 0; i < regions.Count; i++)
            regionNeighbors[regions[i].Id] = new List<int>(6);

        // Adjacency is derived from actual shared Voronoi-cell edges, not from
        // distance between region centers. A close region across a bay or sea
        // is therefore not a legal land neighbor.
        for (int i = 0; i < regionCells.Count; i++)
        {
            Point[] cell = regionCells[i];
            if (cell.Length < 3) continue;

            for (int edgeIndex = 0; edgeIndex < cell.Length; edgeIndex++)
            {
                Point a = cell[edgeIndex];
                Point b = cell[(edgeIndex + 1) % cell.Length];
                if (DistanceSquared(a, b) < 1e-12) continue;

                RegionEdgeKey key = MakeRegionEdgeKey(a, b);
                if (!edgeOwners.TryGetValue(key, out var previous))
                {
                    edgeOwners[key] = (i, a, b);
                    continue;
                }

                if (previous.RegionIndex == i || !IsLandBoundary(a, b)) continue;

                int otherIndex = previous.RegionIndex;
                int regionId = regions[i].Id;
                int otherId = regions[otherIndex].Id;
                if (!regionNeighbors[regionId].Contains(otherId))
                    regionNeighbors[regionId].Add(otherId);
                if (!regionNeighbors[otherId].Contains(regionId))
                    regionNeighbors[otherId].Add(regionId);
                sharedRegionEdges.Add((a, b, otherIndex, i));
            }
        }
    }

    private bool IsPlayerControlled(int index) =>
        index == player || (index >= 0 && index < nations.Count && nations[index].OverlordIndex == player);

    private void RefreshBorderControls(bool force = false)
    {
        if (selected < 0 || selected >= nations.Count) return;
        Nation current = nations[selected];
        bool canDeploy = IsPlayerControlled(selected) && current.Tanks > 0;
        if (!force && selected == lastBorderRefreshSelected && current.Tanks == lastBorderRefreshTanks &&
            BorderTargetCombo.IsEnabled == canDeploy)
            return;

        object? previousTarget = selected == lastBorderRefreshSelected ? BorderTargetCombo.SelectedValue : null;
        lastBorderRefreshSelected = selected;
        lastBorderRefreshTanks = current.Tanks;

        BorderTargetCombo.ItemsSource = Enumerable.Range(0, nations.Count)
            .Where(i => AreNeighbors(selected, i))
            .Select(i => new { Index = i, Label = nations[i].Name + " · " + current.BorderTanks[i] })
            .ToList();
        BorderTargetCombo.DisplayMemberPath = "Label";
        BorderTargetCombo.SelectedValuePath = "Index";
        BorderTargetCombo.SelectedValue = previousTarget;
        BorderTargetCombo.IsEnabled = canDeploy;
        if (force || previousTarget is null) BorderTankCountText.Text = "0";
        DeployTanksButton.IsEnabled = canDeploy;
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
        RefreshBorderControls(force: true);
        UpdateUi();
    }

    private void ThemeToggle_Click(object sender, RoutedEventArgs args)
    {
        lightTheme = !lightTheme;
        ApplyTheme();
        SavePreferences();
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

        SetThemeBrush("Theme.HeaderSurface", lightTheme ? "#F7FAFC" : "#172D40");
        SetThemeBrush("Theme.CardBorder", lightTheme ? "#C7D3DA" : "#29465A");
        SetThemeBrush("Theme.PanelBorder", lightTheme ? "#C2D0D8" : "#2B4A5E");
        SetThemeBrush("Theme.ListHover", lightTheme ? "#DCE8ED" : "#203A4D");
        SetThemeBrush("Theme.LogoBackground", lightTheme ? "#D8EEE7" : "#1E594F");
        SetThemeBrush("Theme.LogoText", lightTheme ? "#17634F" : "#75F0D0");
        SetThemeBrush("Theme.HeaderText", lightTheme ? "#172B38" : "#F0F7FB");
        SetThemeBrush("Theme.SubtleBorder", lightTheme ? "#A9BBC5" : "#426174");
        SetThemeBrush("Theme.StatusBackground", lightTheme ? "#E3F1EC" : "#102A32");
        SetThemeBrush("Theme.StatusBorder", lightTheme ? "#A9D4C5" : "#28665A");
        SetThemeBrush("Theme.StatusText", lightTheme ? "#17634F" : "#8BE9D2");
        SetThemeBrush("Theme.MapPanel", lightTheme ? "#DDE7E9" : "#0C1B28");
        SetThemeBrush("Theme.MapHeader", lightTheme ? "#E5EDF1" : "#13283A");
        SetThemeBrush("Theme.OverlayBackground", lightTheme ? "#E6F4F7F9" : "#D90B1A27");
        SetThemeBrush("Theme.OverlayBorder", lightTheme ? "#9FB3BE" : "#52758A");
        SetThemeBrush("Theme.StaticText", lightTheme ? "#334C59" : "#B7CCD7");
        SetThemeBrush("Theme.MapFooter", lightTheme ? "#E2EBEF" : "#102131");
        SetThemeBrush("Theme.MetricBackground", lightTheme ? "#EAF1F4" : "#142B3B");
        SetThemeBrush("Theme.InnerPanel", lightTheme ? "#E6EEF2" : "#102333");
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
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)!);
        brush.Freeze();
        Resources[key] = brush;
    }

    public MainWindow()
    {
        InitializeComponent();
        MapCanvas.RenderTransform = mapTransform;
        LoadPreferences();
        ApplyTheme();

        timer.Tick += (_, _) => Tick();
        resizeDebounceTimer.Tick += (_, _) =>
        {
            resizeDebounceTimer.Stop();
            mapGeometryNeedsRebuild = true;
            DrawMap();
        };

        Loaded += (_, _) =>
        {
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
                DrawMap();
                UpdateUi();
                NewGame_Click(this, new RoutedEventArgs());
            }
        };
        SizeChanged += (_, _) =>
        {
            resizeDebounceTimer.Stop();
            resizeDebounceTimer.Start();
        };
        Closing += (_, _) =>
        {
            timer.Stop();
            resizeDebounceTimer.Stop();
            if (player >= 0 && player < nations.Count) SaveAutosaveSync();
        };
        Closed += (_, _) =>
        {
            timer.Stop();
            resizeDebounceTimer.Stop();
        };

        VersionLabel.Text = "Версия " + (System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.3.68");
        CreateInitialNations();
        foreach (Button button in DevelopmentPanel.Children.OfType<Button>())
            button.ToolTip = UpgradeDescription(button.Tag?.ToString() ?? "", nations[0], null);
    }

    private void CreateInitialNations(bool generateRegions = true)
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

        for (int i = 0; i < definitions.Length; i++)
        {
            string[] parts = definitions[i].Split('|');
            Color color = (Color)ColorConverter.ConvertFromString(parts[2])!;
            nations.Add(new Nation
            {
                Name = parts[0],
                Tag = parts[1],
                Color = color,
                Population = long.Parse(parts[3], CultureInfo.InvariantCulture),
                Education = int.Parse(parts[4], CultureInfo.InvariantCulture),
                Life = int.Parse(parts[5], CultureInfo.InvariantCulture),
                Wealth = long.Parse(parts[6], CultureInfo.InvariantCulture),
                Ai = int.Parse(parts[7], CultureInfo.InvariantCulture),
                Coders = long.Parse(parts[8], CultureInfo.InvariantCulture)
            });
            nationBrushes[i] = Freeze(new SolidColorBrush(color));
            nationLabelBrushes[i] = IsDarkColor(color) ? whiteLabelBrush : darkLabelBrush;
        }
        if (landPolygons.Count == 0) LoadEuropeLand();
        if (generateRegions) GenerateRegions();
    }

    private void ApplyMapTransform()
    {
        mapTransform.Matrix = new Matrix(mapZoom, 0, 0, mapZoom, mapPan.X, mapPan.Y);
    }

    private void MarkRegionOwnerDirty(int regionIndex)
    {
        if (regionIndex >= 0 && regionIndex < regions.Count)
        {
            dirtyRegionOwners.Add(regionIndex);
            if (regions[regionIndex].IsCapital) capitalLayerDirty = true;
        }
    }

    private void MarkRegionInfraDirty(int regionIndex)
    {
        if (regionIndex >= 0 && regionIndex < regions.Count)
            dirtyRegionInfra.Add(regionIndex);
    }

    private void DrawMap()
    {
        long drawStartedAt = StartPerformanceTimer();
        if (MapCanvas.ActualWidth < 10 || MapCanvas.ActualHeight < 10 ||
            nations.Count != 8 || regions.Count < 90 || landPolygons.Count == 0) return;

        double width = MapCanvas.ActualWidth, height = MapCanvas.ActualHeight;
        ApplyMapTransform();
        bool sizeChanged = Math.Abs(width - lastMapWidth) > .5 || Math.Abs(height - lastMapHeight) > .5;

        if (!mapGeometryNeedsRebuild && !sizeChanged)
        {
            ApplyIncrementalMapUpdates();
            FinishPerformanceTimer("DrawMap incremental", drawStartedAt, dirtyRegionOwners.Count + dirtyRegionInfra.Count);
            return;
        }

        mapGeometryNeedsRebuild = false;
        dirtyRegionOwners.Clear();
        dirtyRegionInfra.Clear();
        selectionHighlightDirty = false;
        lastMapWidth = width;
        lastMapHeight = height;

        MapCanvas.Children.Clear();
        regionGeometries.Clear();
        regionPaths.Clear();
        regionInfraElements.Clear();
        if (regionCells.Count != regions.Count) BuildRegionCells();

        double mw = Math.Max(1, width - 24), mh = Math.Max(1, height - 24);
        Point Screen(Point p) => new(12 + p.X * mw, 12 + p.Y * mh);

        MapCanvas.Children.Add(new Rectangle
        {
            Width = width,
            Height = height,
            Fill = oceanBrush,
            IsHitTestVisible = false
        });

        var land = new GeometryGroup { FillRule = FillRule.Nonzero };
        foreach (List<Point> polygon in landPolygons)
        {
            if (polygon.Count < 3) continue;
            var geometry = new StreamGeometry();
            using (StreamGeometryContext ctx = geometry.Open())
            {
                ctx.BeginFigure(Screen(polygon[0]), true, true);
                var pts = new Point[polygon.Count - 1];
                for (int i = 1; i < polygon.Count; i++) pts[i - 1] = Screen(polygon[i]);
                ctx.PolyLineTo(pts, true, false);
            }
            geometry.Freeze();
            land.Children.Add(geometry);
        }
        land.Freeze();
        landGeometry = land;

        // Base land silhouette underneath region cells.
        MapCanvas.Children.Add(new System.Windows.Shapes.Path
        {
            Data = land,
            Fill = landBrush,
            Stroke = coastStrokeBrush,
            StrokeThickness = 1.7,
            Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                Color = Color.FromRgb(2, 10, 18),
                BlurRadius = 22,
                ShadowDepth = 5,
                Opacity = 0.48
            },
            IsHitTestVisible = false
        });

        // Subtle geographic grid gives the ocean depth without adding hit-testable elements.
        var mapGrid = new GeometryGroup();
        for (int i = 1; i < 10; i++)
        {
            double x = 12 + mw * i / 10.0;
            mapGrid.Children.Add(new LineGeometry(new Point(x, 12), new Point(x, height - 12)));
        }
        for (int i = 1; i < 7; i++)
        {
            double y = 12 + mh * i / 7.0;
            mapGrid.Children.Add(new LineGeometry(new Point(12, y), new Point(width - 12, y)));
        }
        mapGrid.Freeze();
        MapCanvas.Children.Add(new System.Windows.Shapes.Path
        {
            Data = mapGrid,
            Stroke = new SolidColorBrush(Color.FromArgb(42, 178, 221, 231)),
            StrokeThickness = 0.7,
            IsHitTestVisible = false
        });

        // Single hardware Clip for all Voronoi region polygons instead of 400+ CombinedGeometry.Intersect CSG ops.
        regionsClipHost = new Canvas
        {
            Width = width,
            Height = height,
            Clip = land,
            IsHitTestVisible = false
        };
        infraLayer = new Canvas
        {
            Width = width,
            Height = height,
            Clip = land,
            IsHitTestVisible = false
        };
        capitalsLayer = new Canvas
        {
            Width = width,
            Height = height,
            IsHitTestVisible = false
        };

        for (int i = 0; i < regions.Count; i++)
        {
            RegionState region = regions[i];
            Point[] cell = regionCells[i];
            Geometry geom;
            if (cell.Length < 3)
            {
                geom = Geometry.Empty;
            }
            else
            {
                var sg = new StreamGeometry();
                using (StreamGeometryContext ctx = sg.Open())
                {
                    ctx.BeginFigure(Screen(cell[0]), true, true);
                    var pts = new Point[cell.Length - 1];
                    for (int k = 1; k < cell.Length; k++) pts[k - 1] = Screen(cell[k]);
                    ctx.PolyLineTo(pts, true, false);
                }
                sg.Freeze();
                geom = sg;
            }
            regionGeometries.Add(geom);

            var path = new System.Windows.Shapes.Path
            {
                Data = geom,
                Fill = GetOwnerBrush(region.Owner),
                Stroke = borderStrokeBrush,
                StrokeThickness = 0.55,
                IsHitTestVisible = false
            };
            regionPaths.Add(path);
            regionsClipHost.Children.Add(path);

            Point center = Screen(new Point(region.X, region.Y));
            FrameworkElement? infraVisual = BuildRegionInfrastructureVisual(region, center);
            regionInfraElements.Add(infraVisual);
            if (infraVisual is not null) infraLayer.Children.Add(infraVisual);

        }

        // Layer order: Ocean -> Land -> Region fills -> Infrastructure (now visible!) -> Selection -> Capitals & Title.
        MapCanvas.Children.Add(regionsClipHost);
        countryBordersLayer = new Canvas
        {
            Width = width,
            Height = height,
            Clip = land,
            IsHitTestVisible = false
        };
        MapCanvas.Children.Add(countryBordersLayer);
        RebuildCountryBorders();
        MapCanvas.Children.Add(infraLayer);

        selectedRegionPath = new System.Windows.Shapes.Path
        {
            Fill = Brushes.Transparent,
            Stroke = new SolidColorBrush(Color.FromRgb(235, 255, 249)),
            StrokeThickness = 1.8,
            Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                Color = Color.FromRgb(74, 236, 196),
                BlurRadius = 10,
                ShadowDepth = 0,
                Opacity = 0.48
            },
            Clip = land,
            IsHitTestVisible = false,
            Data = selectedRegion >= 0 && selectedRegion < regionGeometries.Count
                ? regionGeometries[selectedRegion]
                : Geometry.Empty
        };
        MapCanvas.Children.Add(selectedRegionPath);
        MapCanvas.Children.Add(capitalsLayer);
        RebuildCapitalLayer();
        FinishPerformanceTimer("DrawMap full rebuild", drawStartedAt, regions.Count);
    }

    private void RebuildCountryBorders()
    {
        if (countryBordersLayer is null) return;
        countryBordersLayer.Children.Clear();
        if (sharedRegionEdges.Count == 0 || nations.Count == 0) return;

        double mw = Math.Max(1, lastMapWidth - 24);
        double mh = Math.Max(1, lastMapHeight - 24);
        var outlines = new GeometryGroup[nations.Count];
        for (int i = 0; i < outlines.Length; i++)
            outlines[i] = new GeometryGroup();

        foreach (var edge in sharedRegionEdges)
        {
            int firstOwner = regions[edge.FirstIndex].Owner;
            int secondOwner = regions[edge.SecondIndex].Owner;
            if (firstOwner == secondOwner) continue;

            int owner = firstOwner >= 0 && firstOwner < nations.Count
                ? firstOwner
                : secondOwner >= 0 && secondOwner < nations.Count ? secondOwner : -1;
            if (owner < 0) continue;

            Point a = new(12 + edge.A.X * mw, 12 + edge.A.Y * mh);
            Point b = new(12 + edge.B.X * mw, 12 + edge.B.Y * mh);
            outlines[owner].Children.Add(new LineGeometry(a, b));
        }

        for (int owner = 0; owner < outlines.Length; owner++)
        {
            GeometryGroup geometry = outlines[owner];
            if (geometry.Children.Count == 0) continue;
            geometry.Freeze();

            Color baseColor = nations[owner].Color;
            var accent = new SolidColorBrush(Color.FromArgb(
                218,
                (byte)Math.Min(255, baseColor.R + 48),
                (byte)Math.Min(255, baseColor.G + 48),
                (byte)Math.Min(255, baseColor.B + 48)));
            accent.Freeze();

            countryBordersLayer.Children.Add(new System.Windows.Shapes.Path
            {
                Data = geometry,
                Stroke = new SolidColorBrush(Color.FromArgb(155, 22, 34, 42)),
                StrokeThickness = 2.8,
                StrokeLineJoin = PenLineJoin.Round,
                IsHitTestVisible = false
            });
            countryBordersLayer.Children.Add(new System.Windows.Shapes.Path
            {
                Data = geometry,
                Stroke = accent,
                StrokeThickness = 1.35,
                StrokeLineJoin = PenLineJoin.Round,
                IsHitTestVisible = false
            });
        }
    }

    private void RebuildCapitalLayer()
    {
        if (capitalsLayer is null) return;
        capitalsLayer.Children.Clear();
        double mw = Math.Max(1, lastMapWidth - 24), mh = Math.Max(1, lastMapHeight - 24);
        foreach (RegionState region in regions)
        {
            if (!region.IsCapital || region.Owner < 0 || region.Owner >= nations.Count) continue;
            Point center = new(12 + region.X * mw, 12 + region.Y * mh);
            var capitalHalo = new Ellipse
            {
                Width = 19,
                Height = 19,
                Fill = new SolidColorBrush(Color.FromArgb(34, 91, 240, 202)),
                Stroke = new SolidColorBrush(Color.FromArgb(190, 91, 240, 202)),
                StrokeThickness = 1.2,
                Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = Color.FromRgb(91, 240, 202),
                    BlurRadius = 13,
                    ShadowDepth = 0,
                    Opacity = 0.72
                },
                IsHitTestVisible = false
            };
            Canvas.SetLeft(capitalHalo, center.X - 9.5);
            Canvas.SetTop(capitalHalo, center.Y - 9.5);
            capitalsLayer.Children.Add(capitalHalo);

            var capital = new Ellipse
            {
                Width = 8,
                Height = 8,
                Fill = whiteLabelBrush,
                Stroke = new SolidColorBrush(Color.FromRgb(13, 35, 44)),
                StrokeThickness = 1.5,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(capital, center.X - 4);
            Canvas.SetTop(capital, center.Y - 4);
            capitalsLayer.Children.Add(capital);
            AddLabel(capitalsLayer, nations[region.Owner].Tag, center.X, center.Y - 16, 10, true,
                nationLabelBrushes[region.Owner]);
        }
        AddLabel(capitalsLayer, "ЕВРОПА · " + regions.Count + " РЕГИОНОВ", lastMapWidth / 2, 8, 11, true, whiteLabelBrush);
        capitalLayerDirty = false;
    }

    private void ApplyIncrementalMapUpdates()
    {
        bool ownershipChanged = dirtyRegionOwners.Count > 0;
        if (dirtyRegionOwners.Count > 0)
        {
            foreach (int idx in dirtyRegionOwners)
            {
                if (idx >= 0 && idx < regionPaths.Count && idx < regions.Count)
                    regionPaths[idx].Fill = GetOwnerBrush(regions[idx].Owner);
            }
            dirtyRegionOwners.Clear();
        }
        if (ownershipChanged) RebuildCountryBorders();

        if (dirtyRegionInfra.Count > 0 && infraLayer is not null)
        {
            double mw = Math.Max(1, lastMapWidth - 24), mh = Math.Max(1, lastMapHeight - 24);
            foreach (int idx in dirtyRegionInfra)
            {
                if (idx < 0 || idx >= regions.Count || idx >= regionInfraElements.Count) continue;
                FrameworkElement? existing = regionInfraElements[idx];
                if (existing is not null) infraLayer.Children.Remove(existing);

                RegionState region = regions[idx];
                Point center = new(12 + region.X * mw, 12 + region.Y * mh);
                FrameworkElement? replacement = BuildRegionInfrastructureVisual(region, center);
                regionInfraElements[idx] = replacement;
                if (replacement is not null) infraLayer.Children.Add(replacement);
            }
            dirtyRegionInfra.Clear();
        }

        if (selectionHighlightDirty && selectedRegionPath is not null)
        {
            selectedRegionPath.Data = selectedRegion >= 0 && selectedRegion < regionGeometries.Count
                ? regionGeometries[selectedRegion]
                : Geometry.Empty;
            selectionHighlightDirty = false;
        }

        if (capitalLayerDirty) RebuildCapitalLayer();
    }

    private void MapCanvas_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs args)
    {
        if (regions.Count == 0 || landGeometry is null) return;
        Point point = args.GetPosition(MapCanvas);
        if (!landGeometry.FillContains(point)) return;

        // O(N) nearest-site Voronoi lookup without expensive geometry hit-testing.
        double mw = Math.Max(1, lastMapWidth - 24), mh = Math.Max(1, lastMapHeight - 24);
        double normX = (point.X - 12) / mw;
        double normY = (point.Y - 12) / mh;
        if (normX < 0 || normX > 1 || normY < 0 || normY > 1) return;

        int hit = -1;
        double bestDistSq = double.MaxValue;
        int bucketX = (int)Math.Floor(normX / RegionHitBucketSize);
        int bucketY = (int)Math.Floor(normY / RegionHitBucketSize);
        // Search outward until the best candidate is closer than any unvisited bucket.
        // Fall back to the full scan only for sparse or unusually distant cases.
        for (int radius = 1; radius <= 3 && hit < 0; radius++)
        {
            for (int by = bucketY - radius; by <= bucketY + radius; by++)
            for (int bx = bucketX - radius; bx <= bucketX + radius; bx++)
            {
                if (radius > 1 && bx > bucketX - radius && bx < bucketX + radius &&
                    by > bucketY - radius && by < bucketY + radius)
                    continue;
                if (!regionHitBuckets.TryGetValue((bx, by), out List<int>? candidates)) continue;
                foreach (int i in candidates)
                {
                    double dx = regions[i].X - normX;
                    double dy = regions[i].Y - normY;
                    double dSq = dx * dx + dy * dy;
                    if (dSq < bestDistSq)
                    {
                        bestDistSq = dSq;
                        hit = i;
                    }
                }
            }
        }
        if (hit < 0)
        {
            for (int i = 0; i < regions.Count; i++)
            {
                double dx = regions[i].X - normX;
                double dy = regions[i].Y - normY;
                double dSq = dx * dx + dy * dy;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    hit = i;
                }
            }
        }
        if (hit < 0) return;

        selectedRegion = hit;
        selected = regions[hit].Owner >= 0 ? regions[hit].Owner : -1;
        selectionHighlightDirty = true;
        ApplyIncrementalMapUpdates();
        UpdateUi();
        args.Handled = true;
    }

    private string GetIndependentStateName(RegionState region) =>
        regionIndexById.TryGetValue(region.IndependentStateId, out int idx) && idx < regions.Count
            ? regions[idx].Name
            : region.Name;

    private FrameworkElement? BuildRegionInfrastructureVisual(RegionState region, Point center)
    {
        bool hasSchool = region.Schools > 0;
        bool hasAcademy = region.Academies > 0;
        bool hasFactory = region.Factories > 0;
        bool hasRoad = region.Roads > 0;
        bool hasAnyBuilding = hasSchool || hasAcademy || hasFactory || hasRoad;
        if (!hasAnyBuilding && !(region.Owner < 0 && region.Development == 0))
            return null;

        var container = new Canvas { IsHitTestVisible = false };

        // Keep the approved building drawings intact. The visual defect came
        // from placing every icon at the exact same center, so coexisting
        // buildings painted over one another. Arrange them as a compact row.
        const double iconScale = 0.72;
        const double halfSchoolWidth = 21.0;
        const double halfFactoryWidth = 14.0;
        const double gap = 2.0;

        if (hasSchool && hasFactory)
        {
            AddSchoolTo(container,
                center.X - (halfSchoolWidth + gap / 2) * iconScale,
                center.Y - 10 * iconScale, iconScale);
            AddFactoryTo(container,
                center.X + (gap / 2) * iconScale,
                center.Y - 10 * iconScale, iconScale);
        }
        else if (hasSchool)
        {
            AddSchoolTo(container, center.X - halfSchoolWidth * iconScale,
                center.Y - 10 * iconScale, iconScale);
        }
        else if (hasFactory)
        {
            AddFactoryTo(container, center.X - halfFactoryWidth * iconScale,
                center.Y - 10 * iconScale, iconScale);
        }

        if (hasAcademy)
        {
            double academyScale = iconScale;
            double academyX = center.X - 5 * academyScale;
            double academyY = center.Y - 7 * academyScale;
            if (hasSchool || hasFactory) academyY += 10 * academyScale;
            AddBuildingTo(container, academyX, academyY,
                10 * academyScale, 8 * academyScale, academyFillBrush);
        }

        if (hasRoad)
            container.Children.Add(new Line
            {
                X1 = center.X - 13 * iconScale,
                Y1 = center.Y + 12 * iconScale,
                X2 = center.X + 13 * iconScale,
                Y2 = center.Y + 12 * iconScale,
                Stroke = roadStrokeBrush,
                StrokeThickness = 1.3,
                IsHitTestVisible = false
            });

        return container;
    }

    private static readonly Lazy<BitmapSource?> SchoolSprite = new(LoadSchoolSprite, LazyThreadSafetyMode.ExecutionAndPublication);

    private static BitmapSource? LoadSchoolSprite()
    {
        try
        {
            // The approved school artwork is the only school visual used by the game.
            var resource = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/school-approved.png", UriKind.Absolute));
            if (resource?.Stream is null) return null;

            using (resource.Stream)
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.StreamSource = resource.Stream;
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.CreateOptions = BitmapCreateOptions.PreservePixelFormat;
                bitmap.EndInit();
                bitmap.Freeze();
                return bitmap;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"School sprite load failed: {ex}");
            return null;
        }
    }

    private void AddSchoolTo(Canvas container, double x, double y, double scale)
    {
        // Use only the approved image; deliberately no vector or fallback school.
        var spriteSource = SchoolSprite.Value;
        if (spriteSource is null || spriteSource.PixelWidth <= 0 || spriteSource.PixelHeight <= 0)
            return;

        var sprite = new Image
        {
            Source = spriteSource,
            Width = 42.0 * scale,
            Height = 20.0 * scale,
            Stretch = System.Windows.Media.Stretch.Uniform,
            SnapsToDevicePixels = true,
            IsHitTestVisible = false
        };
        RenderOptions.SetBitmapScalingMode(sprite, BitmapScalingMode.HighQuality);
        Canvas.SetLeft(sprite, x);
        Canvas.SetTop(sprite, y);
        container.Children.Add(sprite);
    }

    private static readonly Lazy<BitmapSource?> FactorySprite = new(LoadFactorySprite, LazyThreadSafetyMode.ExecutionAndPublication);

    private static BitmapSource? LoadFactorySprite()
    {
        try
        {
            // Load the one approved transparent factory artwork unchanged.
            var resource = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/factory-approved.png", UriKind.Absolute));
            if (resource?.Stream is null)
                return null;

            using (resource.Stream)
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.StreamSource = resource.Stream;
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.CreateOptions = BitmapCreateOptions.PreservePixelFormat;
                bitmap.EndInit();
                bitmap.Freeze();
                return bitmap;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Factory sprite load failed: {ex}");
            return null;
        }
    }

    private void AddFactoryTo(Canvas container, double x, double y, double scale)
    {
        // Every factory uses only the approved transparent image. No fallback art.
        var spriteSource = FactorySprite.Value;
        if (spriteSource is null || spriteSource.PixelWidth <= 0 || spriteSource.PixelHeight <= 0)
            return;

        var sprite = new Image
        {
            Source = spriteSource,
            Width = 22.0 * scale,
            Height = 27.0 * scale,
            Stretch = System.Windows.Media.Stretch.Uniform,
            SnapsToDevicePixels = true,
            IsHitTestVisible = false
        };
        RenderOptions.SetBitmapScalingMode(sprite, BitmapScalingMode.HighQuality);
        Canvas.SetLeft(sprite, x);
        Canvas.SetTop(sprite, y - 16.0 * scale);
        container.Children.Add(sprite);
    }

    private void AddBuildingTo(Canvas container, double x, double y, double width, double height, Brush fill)
    {
        var roof = new Polygon
        {
            Points = new PointCollection
            {
                new Point(x - 1.5, y + 1.5),
                new Point(x + width / 2, y - 3),
                new Point(x + width + 1.5, y + 1.5)
            },
            Fill = roofFillBrush,
            IsHitTestVisible = false
        };
        container.Children.Add(roof);

        var building = new Rectangle
        {
            Width = width,
            Height = height,
            Fill = fill,
            Stroke = roofFillBrush,
            StrokeThickness = 0.8,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(building, x);
        Canvas.SetTop(building, y + 1.5);
        container.Children.Add(building);
    }

    private void MapCanvas_MouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs args)
    {
        Point cursor = args.GetPosition(MapCanvas);
        double oldZoom = mapZoom;
        mapZoom = Math.Clamp(mapZoom * (args.Delta > 0 ? 1.15 : 1 / 1.15), 0.65, 3.5);
        double ratio = mapZoom / oldZoom;
        mapPan = new Vector(
            cursor.X - (cursor.X - mapPan.X) * ratio,
            cursor.Y - (cursor.Y - mapPan.Y) * ratio);
        ApplyMapTransform();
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
        ApplyMapTransform();
    }

    private static bool IsDarkColor(Color background)
    {
        double luminance = (0.2126 * background.R + 0.7152 * background.G + 0.0722 * background.B) / 255.0;
        return luminance < 0.48;
    }

    private void AddLabel(Canvas target, string value, double centerX, double y, double size, bool bold, SolidColorBrush? textBrush = null)
    {
        var label = new TextBlock
        {
            Text = value,
            Foreground = textBrush ?? defaultLabelBrush,
            FontSize = size,
            FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
            IsHitTestVisible = false
        };
        label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(label, centerX - label.DesiredSize.Width / 2);
        Canvas.SetTop(label, y);
        target.Children.Add(label);
    }

    private static string Num(long value) =>
        value.ToString("N0", CultureInfo.GetCultureInfo("ru-RU"));
    private static string Short(long value) => Num(value);
    private static string Cash(long value) => "$ " + Num(value);

    private string FormatRegionInfo(RegionState region)
    {
        string owner = region.Owner >= 0
            ? nations[region.Owner].Name
            : GetIndependentStateName(region) + " · независимое государство";
        return $"{region.Name}\n{owner}\nНаселение: {region.Population:N0} · казна: {Cash(region.Wealth)}\nРазвитие: {region.Development} · школы: {region.Schools} · дороги: {region.Roads} · академии: {region.Academies} · заводы: {region.Factories}";
    }

    private bool HasAdjacentPlayerRegion(RegionState target)
    {
        if (player < 0 || !regionNeighbors.TryGetValue(target.Id, out List<int>? neighbors))
            return false;
        foreach (int neighborId in neighbors)
        {
            if (regionIndexById.TryGetValue(neighborId, out int idx) &&
                idx < regions.Count &&
                regions[idx].Owner == player)
                return true;
        }
        return false;
    }

    private void UpdateUi()
    {
        bool hasSelection = selected >= 0 && selected < nations.Count;
        RegionState? activeRegion = selectedRegion >= 0 && selectedRegion < regions.Count ? regions[selectedRegion] : null;
        DevelopmentPanel.IsEnabled = hasSelection && IsPlayerControlled(selected);
        RegionUpgradeButton.IsEnabled = activeRegion is not null && activeRegion.Owner == player;
        RegionInfoText.Text = activeRegion is not null
            ? FormatRegionInfo(activeRegion)
            : $"Карта Европы · {regions.Count} регионов. Каждая нейросеть начинает с одной столицы; остальные земли — независимые микрогосударства.";

        if (hasSelection)
        {
            RefreshUpgradePanel(nations[selected], activeRegion is not null && activeRegion.Owner == player ? activeRegion : null);
            RefreshBorderControls();
        }

        bool canAttackRegion = activeRegion is not null &&
            activeRegion.Owner != player &&
            HasAdjacentPlayerRegion(activeRegion);
        AttackButton.IsEnabled = player >= 0 && canAttackRegion;

        if (!hasSelection)
        {
            if (activeRegion is not null)
            {
                CountryTitle.Text = activeRegion.Owner >= 0
                    ? nations[activeRegion.Owner].Name
                    : GetIndependentStateName(activeRegion);
                SelectedInfo.Text = activeRegion.Owner >= 0
                    ? "Регион государства. Для управления выбери собственную территорию."
                    : "Независимое микрогосударство. Оно самостоятельно копит средства, развивает инфраструктуру и может расширяться на соседние нейтральные регионы.";
                BuildingsText.Text = FormatRegionInfo(activeRegion);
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
        region.Wealth = GameRules.AddClampedInt(region.Wealth, 120);
        region.Development = GameRules.IncrementClamped(region.Development);
        region.Fortification = GameRules.IncrementClamped(region.Fortification);
        region.Roads = GameRules.IncrementClamped(region.Roads);
        country.Roads = GameRules.IncrementClamped(country.Roads);
        country.Life = Math.Min(100, country.Life + 1);
        MarkRegionInfraDirty(selectedRegion);
        Log($"{region.Name}: регион развит до уровня {region.Development} за {Cash(cost)}.");
        UpdateUi();
        ApplyIncrementalMapUpdates();
        SaveAutosave();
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
        int level = GetBuildLevel(country, region, key);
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
        switch (key)
        {
            case "school":
                region.Schools = GameRules.IncrementClamped(region.Schools);
                country.Schools = GameRules.IncrementClamped(country.Schools);
                country.Education = Math.Min(100, country.Education + 2);
                break;
            case "road":
                region.Roads = GameRules.IncrementClamped(region.Roads);
                country.Roads = GameRules.IncrementClamped(country.Roads);
                break;
            case "academy":
                region.Academies = GameRules.IncrementClamped(region.Academies);
                country.Academies = GameRules.IncrementClamped(country.Academies);
                country.Coders = GameRules.AddClamped(country.Coders, 1_500, GameRules.MaxCoders);
                country.Education = Math.Min(100, country.Education + 3);
                break;
            case "factory":
                region.Factories = GameRules.IncrementClamped(region.Factories);
                country.Factories = GameRules.IncrementClamped(country.Factories);
                break;
            case "ai":
                region.Ai = GameRules.IncrementClamped(region.Ai);
                country.Ai = GameRules.IncrementClamped(country.Ai);
                break;
            case "tank":
                region.Troops = GameRules.AddClampedInt(region.Troops, 10, 1_000_000);
                country.Tanks = GameRules.IncrementClamped(country.Tanks);
                country.Troops = GameRules.AddClampedInt(country.Troops, 10, 1_000_000);
                break;
        }
        region.Development = GameRules.IncrementClamped(region.Development);
        MarkRegionInfraDirty(selectedRegion);
        Log($"{UpgradeName(key)} построено в регионе «{region.Name}» за {Cash(cost)}.");
        UpdateUi();
        ApplyIncrementalMapUpdates();
    }

    private void Attack_Click(object sender, RoutedEventArgs args)
    {
        if (selectedRegion < 0 || selectedRegion >= regions.Count || player < 0 || player >= nations.Count)
        {
            Log("Выбери соседний регион на карте.");
            return;
        }
        RegionState target = regions[selectedRegion];
        if (target.Owner == player) return;
        if (!HasAdjacentPlayerRegion(target))
        {
            Log("Захватывать можно только соседний регион.");
            return;
        }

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
            target.Owner = player;
            target.IndependentStateId = target.Id;
            target.Name = nations[player].Name + " · регион " + (target.Id + 1);
            target.Development = Math.Max(0, target.Development - 1);
            target.Troops = 0;
            attacker.Wealth = GameRules.AddClamped(attacker.Wealth, 180, GameRules.MaxMoney);
            selected = player;
            MarkRegionOwnerDirty(selectedRegion);
            MarkRegionInfraDirty(selectedRegion);
            Log($"{target.Name} перешёл под контроль {attacker.Name}. Прежний владелец: {previous}.");
        }
        else
        {
            Log($"Регион {GetIndependentStateName(target)} удержал независимость.");
        }

        UpdateUi();
        ApplyIncrementalMapUpdates();
        SaveAutosave();
    }

    private void Tick()
    {
        long tickStartedAt = StartPerformanceTimer();
        if (paused || player < 0 || player >= nations.Count) return;
        if (++month > 12)
        {
            month = 1;
            if (year < int.MaxValue) year++;
        }

        for (int nationIndex = 0; nationIndex < nations.Count; nationIndex++)
        {
            Nation country = nations[nationIndex];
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
            if (country.Troops < 500 && country.Wealth > 500)
                country.Troops = GameRules.IncrementClamped(country.Troops);
            if (country.Population < GameRules.MaxPopulation)
            {
                double grown = country.Population * 1.0015;
                country.Population = (long)Math.Min(GameRules.MaxPopulation, Math.Ceiling(grown));
            }
            double specialistGrowth = country.Population * (country.Education / 100.0) * .00008 * Math.Sqrt(Math.Max(0, country.Ai));
            long addedSpecialists = specialistGrowth >= GameRules.MaxCoders
                ? GameRules.MaxCoders
                : Math.Max(0, (long)specialistGrowth);
            country.Coders = GameRules.AddClamped(country.Coders, addedSpecialists, GameRules.MaxCoders);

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

            if (nationIndex != player && country.Wealth > 3_000 && random.NextDouble() < 0.30)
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

        if (month % 4 == 0)
        {
            long aiStartedAt = StartPerformanceTimer();
            RunRegionalAiTurn();
            FinishPerformanceTimer("RunRegionalAiTurn", aiStartedAt, regions.Count);
        }
        UpdateUi();
        ApplyIncrementalMapUpdates();
        if (month % 4 == 0) SaveAutosave();
        FinishPerformanceTimer("Tick total", tickStartedAt, regions.Count);
    }

    private void RunRegionalAiTurn()
    {
        // Collect border candidates per faction in a single O(R * degree) pass using the neighbor cache.
        var candidateSets = new HashSet<int>[nations.Count];
        for (int f = 0; f < nations.Count; f++)
            candidateSets[f] = new HashSet<int>();

        for (int i = 0; i < regions.Count; i++)
        {
            RegionState owned = regions[i];
            int owner = owned.Owner;
            if (owner < 0 || owner == player || owner >= nations.Count || nations[owner].OverlordIndex >= 0)
                continue;
            if (!regionNeighbors.TryGetValue(owned.Id, out List<int>? neighbors)) continue;
            HashSet<int> set = candidateSets[owner];
            foreach (int neighborId in neighbors)
            {
                if (regionIndexById.TryGetValue(neighborId, out int nIdx) &&
                    nIdx < regions.Count && regions[nIdx].Owner != owner)
                    set.Add(nIdx);
            }
        }

        for (int faction = 0; faction < nations.Count; faction++)
        {
            if (faction == player || nations[faction].OverlordIndex >= 0 || candidateSets[faction].Count == 0)
                continue;

            var top = candidateSets[faction]
                .OrderBy(idx =>
                {
                    RegionState r = regions[idx];
                    return r.Owner >= 0 ? 100 + r.Development : r.Development + r.Fortification * 2;
                })
                .Take(6)
                .ToList();

            int targetIdx = top[random.Next(top.Count)];
            RegionState target = regions[targetIdx];
            int power = nations[faction].Ai * 3 + nations[faction].Troops / 8 +
                nations[faction].Factories * 5 + random.Next(100);
            int resistance = target.Owner >= 0
                ? nations[target.Owner].Ai * 2 + nations[target.Owner].Troops / 12 + target.Fortification * 20 + 40
                : target.Troops * 7 + target.Fortification * 12 + target.Development * 6 + 12;
            if (power > resistance)
            {
                string oldOwner = target.Owner >= 0 ? nations[target.Owner].Name : GetIndependentStateName(target);
                target.Owner = faction;
                target.IndependentStateId = target.Id;
                target.Name = nations[faction].Name + " · регион " + (target.Id + 1);
                target.Development = Math.Max(0, target.Development - 1);
                MarkRegionOwnerDirty(targetIdx);
                MarkRegionInfraDirty(targetIdx);
                Log($"{nations[faction].Name} расширилась: захвачен регион у {oldOwner}.");
            }
        }

        // Independent microstates slowly improve and occasionally absorb a neighboring neutral province.
        for (int i = 0; i < regions.Count; i++)
        {
            RegionState state = regions[i];
            if (state.Owner >= 0) continue;

            state.Wealth = GameRules.AddClampedInt(state.Wealth, 3 + state.Development);
            state.Population = Math.Min(100_000, state.Population + Math.Max(1, state.Population / 900));
            if (state.Wealth >= 650 && random.NextDouble() < .18)
            {
                state.Wealth -= 450;
                state.Development = GameRules.IncrementClamped(state.Development);
                int roll = random.Next(3);
                if (roll == 0) state.Schools = GameRules.IncrementClamped(state.Schools);
                else if (roll == 1) state.Roads = GameRules.IncrementClamped(state.Roads);
                else state.Factories = GameRules.IncrementClamped(state.Factories);
                MarkRegionInfraDirty(i);
            }
            if (state.Development < 3 || state.Troops < 8 || random.NextDouble() > .035) continue;
            if (!regionNeighbors.TryGetValue(state.Id, out List<int>? neighbors)) continue;

            int bestTargetIdx = -1;
            int bestScore = int.MaxValue;
            foreach (int neighborId in neighbors)
            {
                if (!regionIndexById.TryGetValue(neighborId, out int nIdx) || nIdx >= regions.Count) continue;
                RegionState candidate = regions[nIdx];
                if (candidate.Owner >= 0 || candidate.IndependentStateId == state.IndependentStateId) continue;
                int score = candidate.Development + candidate.Fortification;
                if (score < bestScore) { bestScore = score; bestTargetIdx = nIdx; }
            }
            if (bestTargetIdx < 0) continue;

            RegionState absorbed = regions[bestTargetIdx];
            absorbed.IndependentStateId = state.IndependentStateId;
            absorbed.Name = state.Name;
            absorbed.Development = Math.Max(absorbed.Development, 1);
            state.Troops = Math.Max(1, state.Troops - 1);
            MarkRegionInfraDirty(bestTargetIdx);
        }
    }
private static int GetBuildLevel(Nation country, RegionState? region, string key) => key switch
    {
        "school" => region?.Schools ?? country.Schools,
        "road" => region?.Roads ?? country.Roads,
        "academy" => region?.Academies ?? country.Academies,
        "factory" => region?.Factories ?? country.Factories,
        "ai" => region?.Ai ?? country.Ai,
        "tank" => country.Tanks,
        _ => 0
    };

    private static string UpgradeName(string key) => key switch
    {
        "school" => "Школа",
        "road" => "Дороги",
        "academy" => "Академия",
        "factory" => "Завод",
        "ai" => "ИИ",
        "tank" => "Техника",
        _ => key
    };

    private static string UpgradeEffect(Nation country, string key) => key switch
    {
        "school" => $"Образование +{Math.Min(2, 100 - country.Education)} п.п.; доход +15 $/мес.; содержание −8 $/мес.",
        "road" => "Доход +35 $/мес.; содержание −10 $/мес.",
        "academy" => "Специалисты +1 500; образование +3 п.п.; доход +55 $/мес.; содержание −20 $/мес.",
        "factory" => "Доход +90 $/мес.; содержание −35 $/мес.; открывает производство техники.",
        "ai" => "ИИ +1 уровень; доход +35 $/мес.; содержание −20 $/мес.; рост специалистов ускоряется с убывающей отдачей.",
        "tank" => "Техника +1; содержание −8 $/мес.; повышает силу армии.",
        _ => "Нет описания."
    };

    private static string UpgradeDescription(string key, Nation country, RegionState? region)
    {
        if (string.IsNullOrWhiteSpace(key)) return "";
        int level = GetBuildLevel(country, region, key);
        long cost = GameRules.GetUpgradeCost(key, level);
        return $"{UpgradeName(key)} · уровень {level} → {level + 1}\nЦена: {Cash(cost)} долларов\nЭффект: {UpgradeEffect(country, key)}";
    }

    private void RefreshUpgradePanel(Nation country, RegionState? region)
    {
        string[] keys = { "school", "road", "academy", "factory", "ai", "tank" };
        foreach (Button button in DevelopmentPanel.Children.OfType<Button>())
        {
            string key = button.Tag?.ToString() ?? "";
            int level = GetBuildLevel(country, region, key);
            long cost = GameRules.GetUpgradeCost(key, level);
            button.Content = $"{UpgradeName(key)} · {Cash(cost)}";
            button.ToolTip = UpgradeDescription(key, country, region);
        }
        BuildDetailsText.Text = string.Join("\n", keys.Select(key =>
        {
            int level = GetBuildLevel(country, region, key);
            return $"{UpgradeName(key)} ур. {level} → {level + 1}: {Cash(GameRules.GetUpgradeCost(key, level))} · {UpgradeEffect(country, key)}";
        }));
    }

    private sealed class BackupData
    {
        public int FormatVersion { get; set; } = 1;
        public int MapVersion { get; set; } = 3;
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
    private static readonly JsonSerializerOptions AutosaveJsonOptions = new() { WriteIndented = false };

    private BackupData CreateBackupSnapshot()
    {
        return new BackupData
        {
            Player = player,
            Selected = selected,
            Month = month,
            Year = year,
            Paused = paused,
            Nations = nations.Select(n => new NationBackup
            {
                Name = n.Name,
                Population = n.Population,
                Coders = n.Coders,
                Education = n.Education,
                Life = n.Life,
                Wealth = n.Wealth,
                Ai = n.Ai,
                Schools = n.Schools,
                Roads = n.Roads,
                Academies = n.Academies,
                Factories = n.Factories,
                Tanks = n.Tanks,
                Troops = n.Troops,
                AtWar = n.AtWar,
                OccupationPercent = n.OccupationPercent,
                OccupierIndex = n.OccupierIndex,
                WarCooldownMonths = n.WarCooldownMonths,
                RebellionCooldownMonths = n.RebellionCooldownMonths,
                OverlordIndex = n.OverlordIndex,
                BorderTanks = n.BorderTanks.ToArray()
            }).ToList(),
            Regions = regions.Select(r => new RegionState
            {
                Id = r.Id,
                Owner = r.Owner,
                IndependentStateId = r.IndependentStateId,
                Name = r.Name,
                X = r.X,
                Y = r.Y,
                IsCapital = r.IsCapital,
                Development = r.Development,
                Fortification = r.Fortification,
                Schools = r.Schools,
                Roads = r.Roads,
                Academies = r.Academies,
                Factories = r.Factories,
                Ai = r.Ai,
                Population = r.Population,
                Wealth = r.Wealth,
                Troops = r.Troops
            }).ToList(),
            Events = EventList.Items.Cast<object>().Select(item => item.ToString() ?? "").Take(25).ToList()
        };
    }

    private void SaveAutosave()
    {
        if (restoringAutosave || player < 0 || player >= nations.Count) return;
        long snapshotStartedAt = StartPerformanceTimer();
        BackupData snapshot = CreateBackupSnapshot();
        FinishPerformanceTimer("CreateBackupSnapshot", snapshotStartedAt, regions.Count);
        string path = AutosavePath;
        long sequence = Interlocked.Increment(ref autosaveSequence);
        // Coalesce bursts: a single worker serializes the newest available snapshot.
        // The snapshot is immutable to the worker after capture on the UI thread.
        if (Interlocked.CompareExchange(ref autosaveWorkerScheduled, 1, 0) != 0)
            return;
        _ = Task.Run(() =>
        {
            try
            {
                long pendingSequence = sequence;
                BackupData pendingSnapshot = snapshot;
                while (true)
                {
                    WriteAutosaveFile(path, pendingSnapshot, pendingSequence);
                    long latestSequence = Volatile.Read(ref autosaveSequence);
                    if (latestSequence == pendingSequence) break;

                    break;
                }
            }
            finally
            {
                Interlocked.Exchange(ref autosaveWorkerScheduled, 0);
                if (Volatile.Read(ref autosaveSequence) != sequence)
                {
                    // Capture the newest consistent state on the dispatcher only after
                    // releasing the single-worker gate to avoid losing the final save.
                    Dispatcher.BeginInvoke(new Action(SaveAutosave), DispatcherPriority.Background);
                }
            }
        });
    }

    private void SaveAutosaveSync()
    {
        if (restoringAutosave || player < 0 || player >= nations.Count) return;
        long sequence = Interlocked.Increment(ref autosaveSequence);
        WriteAutosaveFile(AutosavePath, CreateBackupSnapshot(), sequence);
    }

    private void WriteAutosaveFile(string path, BackupData snapshot, long sequence)
    {
        lock (autosaveLock)
        {
            string? temporary = null;
            try
            {
                // A delayed background task must never replace a newer snapshot.
                if (sequence != Volatile.Read(ref autosaveSequence)) return;
                string? directory = System.IO.Path.GetDirectoryName(path);
                if (string.IsNullOrEmpty(directory)) return;
                Directory.CreateDirectory(directory);
                temporary = path + "." + sequence.ToString(CultureInfo.InvariantCulture) + ".tmp";
                long serializeStartedAt = StartPerformanceTimer();
                string json = JsonSerializer.Serialize(snapshot, AutosaveJsonOptions);
                FinishPerformanceTimer("Autosave serialize", serializeStartedAt, snapshot.Regions.Count);
                File.WriteAllText(temporary, json);
                if (sequence != Volatile.Read(ref autosaveSequence)) return;
                File.Move(temporary, path, true);
                temporary = null;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("NEXUS autosave failed: " + ex);
            }
            finally
            {
                if (temporary is not null)
                {
                    try { if (File.Exists(temporary)) File.Delete(temporary); }
                    catch (Exception ex) { System.Diagnostics.Debug.WriteLine("NEXUS autosave temp cleanup failed: " + ex.Message); }
                }
            }
        }
    }

    private static BackupData ReadAndValidateBackup(string path)
    {
        var fileInfo = new FileInfo(path);
        if (!fileInfo.Exists || fileInfo.Length > MaxBackupFileSizeBytes)
            throw new InvalidDataException("Файл сохранения отсутствует или превышает допустимый размер (10 МБ).");

        BackupData? backup;
        try
        {
            backup = JsonSerializer.Deserialize<BackupData>(File.ReadAllText(path));
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Файл сохранения содержит повреждённые или несовместимые данные.", ex);
        }

        // JSON can explicitly contain null even for non-nullable C# properties.
        // Validate the complete object graph before any restore code enumerates it.
        if (backup is null || backup.FormatVersion != 1 ||
            backup.Nations is null || backup.Nations.Count != 8 ||
            backup.Events is null || backup.Events.Count > 25 ||
            backup.Player < 0 || backup.Player >= backup.Nations.Count ||
            backup.Selected < -1 || backup.Selected >= backup.Nations.Count ||
            backup.Month is < 1 or > 12 || backup.Year < 1 ||
            backup.Nations.Any(n => n is null ||
                string.IsNullOrWhiteSpace(n.Name) || n.Name.Length > 80 ||
                n.Population < 0 || n.Coders < 0 || n.Wealth < 0 ||
                n.BorderTanks is { Length: > 8 }) ||
            backup.Nations.Select(n => n.Name).Distinct(StringComparer.Ordinal).Count() != 8 ||
            backup.Events.Any(entry => entry is null || entry.Length > 2_000))
            throw new InvalidDataException("Файл не является корректной резервной копией NEXUS.");

        if (backup.MapVersion is 2 or 3 && backup.Regions is { Count: > MaxRegionsCount })
            throw new InvalidDataException("Сохранение содержит слишком много регионов.");

        return backup;
    }

    private void ApplyBackupData(BackupData backup)
    {
        // Version 2 used tiny, coast-spanning cells. Regenerate its map with the
        // new larger, connected provinces while retaining the saved nation economy.
        bool hasValidSavedRegions = backup.MapVersion == 3 && backup.Regions is { Count: >= 90 };
        CreateInitialNations(generateRegions: !hasValidSavedRegions);

        foreach (NationBackup saved in backup.Nations)
        {
            Nation? nation = nations.FirstOrDefault(n => n.Name == saved.Name);
            if (nation is null) throw new InvalidDataException("В сохранении обнаружена неизвестная страна.");
            int selfIndex = nations.IndexOf(nation);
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
            nation.OccupationPercent = double.IsFinite(saved.OccupationPercent)
                ? Math.Clamp(saved.OccupationPercent, 0, 1)
                : 0;
            nation.OccupierIndex = saved.OccupierIndex >= 0 && saved.OccupierIndex < nations.Count
                ? saved.OccupierIndex
                : -1;
            nation.WarCooldownMonths = Math.Clamp(saved.WarCooldownMonths, 0, 120);
            nation.RebellionCooldownMonths = Math.Clamp(saved.RebellionCooldownMonths, 0, 120);
            nation.OverlordIndex = saved.OverlordIndex >= 0 && saved.OverlordIndex < nations.Count && saved.OverlordIndex != selfIndex
                ? saved.OverlordIndex
                : -1;
            nation.BorderTanks = (saved.BorderTanks ?? Array.Empty<int>()).Take(8)
                .Select(v => Math.Clamp(v, 0, 1_000_000))
                .Concat(Enumerable.Repeat(0, 8)).Take(8).ToArray();
        }

        if (hasValidSavedRegions)
        {
            var seenIds = new HashSet<int>();
            var validatedRegions = new List<RegionState>(Math.Min(MaxRegionsCount, backup.Regions.Count));
            foreach (RegionState? r in backup.Regions.OrderBy(r => r?.Id ?? int.MaxValue))
            {
                if (validatedRegions.Count >= MaxRegionsCount) break;
                if (r is null || r.Id < 0 || !seenIds.Add(r.Id)) continue;
                if (r.Owner < -1 || r.Owner >= nations.Count) continue;
                if (!double.IsFinite(r.X) || !double.IsFinite(r.Y) || r.X is < 0 or > 1 || r.Y is < 0 or > 1) continue;
                validatedRegions.Add(new RegionState
                {
                    Id = r.Id,
                    Owner = r.Owner,
                    IndependentStateId = r.IndependentStateId >= 0 ? r.IndependentStateId : r.Id,
                    Name = string.IsNullOrWhiteSpace(r.Name) ? $"Регион {r.Id + 1}" : r.Name,
                    X = r.X,
                    Y = r.Y,
                    IsCapital = r.IsCapital,
                    Development = Math.Clamp(r.Development, 0, 100_000),
                    Fortification = Math.Clamp(r.Fortification, 0, 100_000),
                    Schools = Math.Clamp(r.Schools, 0, 100_000),
                    Roads = Math.Clamp(r.Roads, 0, 100_000),
                    Academies = Math.Clamp(r.Academies, 0, 100_000),
                    Factories = Math.Clamp(r.Factories, 0, 100_000),
                    Ai = Math.Clamp(r.Ai, 0, 100_000),
                    Population = Math.Clamp(r.Population, 0, 10_000_000),
                    Wealth = Math.Clamp(r.Wealth, 0, int.MaxValue),
                    Troops = Math.Clamp(r.Troops, 0, 1_000_000)
                });
            }

            if (validatedRegions.Count >= 90)
            {
                regions.Clear();
                regions.AddRange(validatedRegions);
                RebuildRegionIndexCache();
                BuildRegionCells();
                BuildRegionNeighborCache();
                BuildRegionHitIndex();
            }
            else
            {
                GenerateRegions();
            }
        }

        player = backup.Player;
        selected = backup.Selected >= 0 && backup.Selected < nations.Count ? backup.Selected : player;
        selectedRegion = -1;
        lastBorderRefreshSelected = -2;
        month = Math.Clamp(backup.Month, 1, 12);
        year = Math.Clamp(backup.Year, 1, int.MaxValue);
        EventList.Items.Clear();
        foreach (string entry in backup.Events.Take(25))
            if (!string.IsNullOrWhiteSpace(entry)) EventList.Items.Add(entry.Length > 2_000 ? entry[..2_000] : entry);
        mapGeometryNeedsRebuild = true;
    }

    private bool TryLoadAutosave()
    {
        if (!File.Exists(AutosavePath)) return false;
        try
        {
            restoringAutosave = true;
            BackupData backup = ReadAndValidateBackup(AutosavePath);
            ApplyBackupData(backup);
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
        catch (Exception ex)
        {
            MessageBox.Show(this, "Не удалось создать бэкап:\n" + ex.Message, "Ошибка сохранения", MessageBoxButton.OK, MessageBoxImage.Error);
        }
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
        var dialog = new Window
        {
            Title = "Резервные копии NEXUS",
            Width = 620,
            Height = 470,
            MinWidth = 520,
            MinHeight = 380,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            ResizeMode = ResizeMode.CanResize,
            Background = new SolidColorBrush(Color.FromRgb(19, 31, 43)),
            Foreground = Brushes.White
        };
        var root = new DockPanel { Margin = new Thickness(18) };
        var heading = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        heading.Children.Add(new TextBlock { Text = "Мои миры и резервные копии", FontSize = 21, FontWeight = FontWeights.Bold });
        heading.Children.Add(new TextBlock
        {
            Text = "Выбери сохранение, чтобы продолжить с него. Ненужные копии можно удалить.",
            Foreground = Brushes.LightGray,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 5, 0, 0)
        });
        DockPanel.SetDock(heading, Dock.Top);
        root.Children.Add(heading);
        var list = new ListBox
        {
            Background = new SolidColorBrush(Color.FromRgb(29, 45, 59)),
            Foreground = Brushes.White,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(8),
            Margin = new Thickness(0, 0, 0, 12),
            FontSize = 13
        };
        void RefreshList()
        {
            list.ItemsSource = GetBackupItems();
            if (preselectPath is not null)
                list.SelectedItem = list.Items.Cast<BackupListItem>().FirstOrDefault(x => string.Equals(x.Path, preselectPath, StringComparison.OrdinalIgnoreCase));
            if (list.SelectedIndex < 0 && list.Items.Count > 0) list.SelectedIndex = 0;
        }
        RefreshList();
        root.Children.Add(list);
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        Button MakeButton(string label, Color color)
        {
            var button = new Button
            {
                Content = label,
                Padding = new Thickness(13, 9, 13, 9),
                Margin = new Thickness(4),
                Background = new SolidColorBrush(color),
                Foreground = Brushes.White,
                MinWidth = 95
            };
            buttons.Children.Add(button);
            return button;
        }
        var save = MakeButton("Создать бэкап", Color.FromRgb(39, 118, 95));
        var load = MakeButton("Загрузить", Color.FromRgb(54, 86, 109));
        var delete = MakeButton("Удалить", Color.FromRgb(113, 61, 69));
        var fresh = MakeButton("Новый мир", Color.FromRgb(91, 83, 139));
        var close = MakeButton("Закрыть", Color.FromRgb(60, 70, 80));
        load.IsEnabled = delete.IsEnabled = list.SelectedItem is not null;
        list.SelectionChanged += (_, _) => load.IsEnabled = delete.IsEnabled = list.SelectedItem is not null;
        save.Click += (_, _) =>
        {
            if (player < 0 || player >= nations.Count) return;
            try
            {
                string path = System.IO.Path.Combine(BackupFolder, $"NEXUS-{nations[player].Name}-{DateTime.Now:yyyyMMdd-HHmmss-fff}.json");
                File.WriteAllText(path, JsonSerializer.Serialize(CreateBackupSnapshot(), BackupJsonOptions));
                preselectPath = path;
                RefreshList();
                Log("Создан бэкап: " + System.IO.Path.GetFileName(path));
            }
            catch (Exception ex)
            {
                MessageBox.Show(dialog, "Не удалось создать бэкап:\n" + ex.Message, "Ошибка сохранения", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        };
        load.Click += (_, _) =>
        {
            if (list.SelectedItem is not BackupListItem item) return;
            try { RestoreBackupFromFile(item.Path); dialog.DialogResult = true; dialog.Close(); }
            catch (Exception ex) { MessageBox.Show(dialog, "Не удалось загрузить бэкап:\n" + ex.Message, "Ошибка загрузки", MessageBoxButton.OK, MessageBoxImage.Error); }
        };
        delete.Click += (_, _) =>
        {
            if (list.SelectedItem is not BackupListItem item) return;
            if (MessageBox.Show(dialog, $"Удалить копию «{item.Name}»? Это действие нельзя отменить.", "Удаление бэкапа",
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            try
            {
                File.Delete(item.Path);
                preselectPath = null;
                RefreshList();
            }
            catch (Exception ex)
            {
                MessageBox.Show(dialog, "Не удалось удалить бэкап:\n" + ex.Message, "Ошибка удаления", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        };
        fresh.Click += (_, _) =>
        {
            if (MessageBox.Show(dialog, "Создать новый мир? Текущая кампания будет заменена, но ручные бэкапы останутся.",
                "Новая игра", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            dialog.Tag = "new-world";
            dialog.DialogResult = true;
            dialog.Close();
        };
        close.Click += (_, _) => dialog.Close();
        dialog.Content = root;
        dialog.ShowDialog();
        if (Equals(dialog.Tag, "new-world")) NewGame_Click(this, new RoutedEventArgs());
    }

    private void LoadBackup_Click(object sender, RoutedEventArgs args) => OpenBackupManager();

    private void RestoreBackupFromFile(string path)
    {
        BackupData backup = ReadAndValidateBackup(path);
        timer.Stop();
        paused = true;
        ApplyBackupData(backup);
        PauseButton.Content = "Продолжить";
        UpdateUi();
        DrawMap();
        SaveAutosave();
        Log("Кампания восстановлена из резервной копии.");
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
            Title = "Выбор государства",
            Width = 470,
            Height = 340,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            ResizeMode = ResizeMode.NoResize,
            Background = new SolidColorBrush(Color.FromRgb(23, 38, 52)),
            Foreground = Brushes.White
        };
        var panel = new StackPanel { Margin = new Thickness(18) };
        panel.Children.Add(new TextBlock
        {
            Text = "Выбери стартовую нейросеть",
            FontSize = 22,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 12)
        });
        var chooser = new ComboBox
        {
            ItemsSource = nations.Select(n => n.Name).ToList(),
            SelectedIndex = 0,
            Padding = new Thickness(8),
            FontSize = 15
        };
        panel.Children.Add(chooser);
        panel.Children.Add(new TextBlock
        {
            Text = "Выбери стартовую нейросеть. Другие страны можно изучать и атаковать, но управлять можно только выбранной страной.",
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
            if (chosenPlayer < 0 || chosenPlayer >= nations.Count) return;
            CreateInitialNations();
            player = chosenPlayer;
            selected = chosenPlayer;
            selectedRegion = -1;
            lastBorderRefreshSelected = -2;
            month = 1;
            year = 1;
            paused = false;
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