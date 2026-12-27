using System.Runtime.CompilerServices;
using System.Xml.Linq;

namespace DuckNote.Notes.Tests;

/// <summary>Quello che il repository dice della versione: i distintivi del README sono immagini, e vanno aggiornati a ogni versione.</summary>
public sealed class ReadmeTests
{
    [Fact]
    public void The_badge_and_the_changelog_tell_this_version()
    {
        string version = XDocument.Load(In("Directory.Build.props")).Descendants("Version").Single().Value;

        Assert.Contains($">{version}<", File.ReadAllText(In("assets/readme/badge-release.svg")), StringComparison.Ordinal);
        Assert.Contains($"alt=\"Release {version}\"", File.ReadAllText(In("README.md")), StringComparison.Ordinal);
        Assert.Contains($"## [{version}] - ", File.ReadAllText(In("CHANGELOG.md")), StringComparison.Ordinal);
    }

    private static string In(string path, [CallerFilePath] string here = "") =>
        Path.Combine(Path.GetDirectoryName(here)!, "..", "..", path);
}
