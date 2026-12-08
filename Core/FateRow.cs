namespace FateRunner.Core;

/// <summary>One FATE in the zone for the UI list: why it's next / skipped, and how far away.</summary>
public sealed record FateRow(FateInfo Fate, string Why, bool Skipped, bool IsCurrent, bool IsNext, float Distance, bool Synced);
