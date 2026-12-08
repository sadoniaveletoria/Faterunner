using System.Text.RegularExpressions;
using Xunit;

namespace FateRunner.Characterization.Tests;

public sealed class SourceContractTests
{
    private static readonly string RepoRoot = FindRepoRoot();

    [Fact]
    public void Candidate_sort_keeps_current_fate_bonus_progress_and_distance_priorities()
    {
        var source = ReadAllSources();
        var sort = Regex.Match(source,
            @"OrderByDescending\(f\s*=>\s*f\.Id\s*==\s*inRing\)(?<rest>(?:\s*\.ThenByDescending\([^\r\n]+\)|\s*\.ThenBy\([^\r\n]+\)){3})",
            RegexOptions.Singleline);

        Assert.True(sort.Success, "The FATE ordering chain must retain all four priorities.");
        var chain = Regex.Replace(sort.Value, @"\s+", " ");
        Assert.Contains("ThenByDescending(f => cfg.PreferBonus && f.Bonus)", chain);
        Assert.Contains("ThenByDescending(f => f.Running)", chain);
        Assert.Contains("ThenBy(f => Vector3.Distance(me.Position, f.Position) - f.Progress * 3f)", chain);
    }

    [Fact]
    public void Candidate_selection_purges_blacklist_then_falls_back_to_fresh_fates_before_sorting()
    {
        var source = ReadAllSources();
        var candidates = ExtractMethod(source, "Candidates");
        Assert.NotEmpty(candidates);

        var purge = candidates.IndexOf("blacklist.Remove", StringComparison.Ordinal);
        var selection = candidates.IndexOf("Fates.All()", StringComparison.Ordinal);
        var freshFilter = candidates.IndexOf("Progress < cfg.SkipAboveProgress", StringComparison.Ordinal);
        var fallback = candidates.IndexOf("if (fresh.Count > 0) all = fresh", StringComparison.Ordinal);
        var ordering = candidates.IndexOf("OrderByDescending", StringComparison.Ordinal);

        Assert.True(purge >= 0 && purge < selection, "Expired blacklist entries must be purged before candidates are read.");
        Assert.True(selection < freshFilter && freshFilter < fallback && fallback < ordering,
            "Fresh FATE fallback must remain between filtering and the established sort.");
    }

    [Fact]
    public void Saved_configuration_and_plugin_entrypoint_contracts_keep_their_names()
    {
        var configuration = File.ReadAllText(Path.Combine(RepoRoot, "Configuration.cs"));
        foreach (var name in new[] { "Goal", "GemstoneTarget", "LevelTarget", "DoKill", "DoBoss", "DoHandIn", "DoEscort", "DoDefend", "StartNpcFates", "MinSecondsLeft", "SkipAboveProgress", "PreferBonus", "Zones", "HopZones", "UseMount", "Fly", "UseWrath", "ShowOverlay" })
            Assert.Matches($@"public\s+\w+(?:<[^>]+>)?\s+{name}\s*\{{\s*get;\s*set;\s*\}}", configuration);

        var plugin = File.ReadAllText(Path.Combine(RepoRoot, "Plugin.cs"));
        Assert.Contains("private const string Command = \"/faterunner\"", plugin);
        Assert.Contains("private const string ShortCommand = \"/fr\"", plugin);
        foreach (var name in new[] { "FateRunner.IsRunning", "FateRunner.Status", "FateRunner.Gemstones", "FateRunner.StartForGemstones", "FateRunner.Start", "FateRunner.Stop" })
            Assert.Contains($"\"{name}\"", plugin);
    }

    private static string FindRepoRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "FateRunner.csproj"))) return directory.FullName;
        throw new DirectoryNotFoundException("Could not locate FateRunner.csproj from the test output directory.");
    }

    private static string ReadAllSources() => string.Join("\n", Directory.GetFiles(RepoRoot, "*.cs", SearchOption.AllDirectories)
        .Where(path => !path.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                       && !path.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
        .Select(File.ReadAllText));

    private static string ExtractMethod(string source, string methodName)
    {
        var match = Regex.Match(source, $@"\b{methodName}\s*\([^;{{}}]*\)\s*\{{");
        if (!match.Success) return string.Empty;
        var start = source.IndexOf('{', match.Index + match.Length - 1);
        var depth = 0;
        for (var index = start; index < source.Length; index++)
        {
            if (source[index] == '{') depth++;
            if (source[index] == '}' && --depth == 0) return source[start..(index + 1)];
        }
        return string.Empty;
    }
}
