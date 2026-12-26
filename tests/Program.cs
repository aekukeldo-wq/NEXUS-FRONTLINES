using NexusFrontlines;

static void AssertEqual<T>(T expected, T actual, string name)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new InvalidOperationException($"{name}: expected {expected}, got {actual}");
}

AssertEqual(300L, GameRules.AddClamped(100, 200, 1_000), "normal bounded addition");
AssertEqual(1_000L, GameRules.AddClamped(950, 100, 1_000), "upper clamp");
AssertEqual(1_000L, GameRules.AddClamped(1_000, 1, 1_000), "already at maximum");
AssertEqual(0L, GameRules.AddClamped(10, -20, 1_000), "lower clamp");
AssertEqual(int.MaxValue, GameRules.IncrementClamped(int.MaxValue, "saturated increment"), "increment saturation");
AssertEqual(2, GameRules.IncrementClamped(1), "normal increment");
Console.WriteLine("All game-rule tests passed.");
