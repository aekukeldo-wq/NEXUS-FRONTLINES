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
AssertEqual(int.MaxValue, GameRules.IncrementClamped(int.MaxValue), "increment saturation");
AssertEqual(2, GameRules.IncrementClamped(1), "normal increment");
AssertEqual(300L, GameRules.GetUpgradeCost("school", 0), "school initial cost");
AssertEqual(345L, GameRules.GetUpgradeCost("school", 1), "school next-level cost");
AssertEqual(0L, GameRules.GetUpgradeCost("unknown", 0), "unknown upgrade key");
AssertEqual(GameRules.MaxMoney, GameRules.GetUpgradeCost("ai", 100_000), "upgrade cost upper bound");
Console.WriteLine("All game-rule tests passed.");

AssertEqual(0L, GameRules.AddClamped(10, long.MinValue, 1_000), "lower clamp without overflow");
AssertEqual(1_000L, GameRules.AddClamped(10, long.MaxValue, 1_000), "upper clamp without overflow");
AssertEqual(0, GameRules.AddClampedInt(10, int.MinValue), "integer lower clamp without overflow");

AssertEqual(0L, GameRules.AddClamped(long.MinValue, -1, 1_000), "negative long value remains clamped");
AssertEqual(0, GameRules.AddClampedInt(int.MinValue, -1), "negative int value remains clamped");
AssertEqual(0L, GameRules.AddClamped(0, long.MinValue, 1_000), "zero plus minimum long");
AssertEqual(0, GameRules.AddClampedInt(0, int.MinValue), "zero plus minimum int");

AssertEqual(5L, GameRules.AddClamped(-10, 5, 1_000), "negative value is normalized before addition");
AssertEqual(999L, GameRules.AddClamped(998, 1, 1_000), "one below maximum");
AssertEqual(1_000L, GameRules.AddClamped(999, 1, 1_000), "exact upper clamp");
AssertEqual(1, GameRules.AddClampedInt(-1, 1), "negative integer value is normalized before addition");
