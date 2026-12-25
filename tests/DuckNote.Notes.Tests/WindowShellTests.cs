using System.Xml.Linq;

namespace DuckNote.Notes.Tests;

public sealed class WindowShellTests
{
    private static string? Name(XElement control) =>
        (string?)control.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml"));

    [Theory]
    [InlineData(0, false, "0 pagine")]
    [InlineData(1, false, "1 pagina")]
    [InlineData(125, false, "125 pagine")]
    [InlineData(125, true, "Nessun risultato")]
    [InlineData(125, false, "Risultati simili", true)]
    public void Sidebar_shows_only_the_sheet_count_or_empty_search(int pages, bool noMatch, string label, bool near = false)
    {
        Assert.Equal(label, Status.OutlineStatus.Caption(pages, noMatch, near));
    }

    [Theory]
    [InlineData(594, true, "Narrow", true)]
    [InlineData(783, true, "Narrow", false)]
    [InlineData(784, true, "Medium", true)]
    [InlineData(849, true, "Medium", true)]
    [InlineData(850, false, "Medium", true)]
    [InlineData(1004, false, "Medium", false)]
    [InlineData(1177, false, "Medium", false)]
    [InlineData(1178, false, "Wide", false)]
    public void Layout_uses_page_width_after_sidebar_and_margins(int width, bool stack, string network, bool icons)
    {
        Assert.Equal(stack, Status.WorkspaceLayout.StackSettings(width));
        Assert.Equal(network, Status.WorkspaceLayout.Network(width).ToString());
        Assert.Equal(icons, Status.WorkspaceLayout.NetworkIcons(width));
    }

    private static XDocument Load(string name)
    {
        using var stream = typeof(WindowShellTests).Assembly.GetManifestResourceStream(name)!;
        return XDocument.Load(stream);
    }

    [Theory]
    [InlineData("Windows.xaml")]
    [InlineData("Desktop.axaml")]
    public void Destinations_do_not_disappear_with_the_sidebar(string name)
    {
        var shell = Load(name);
        var tabs = Assert.Single(shell.Descendants(), x => Name(x) == "MainTabs");
        Assert.Contains(tabs.Ancestors(), x => Name(x) == "NavMenu");
        // un menu solo e due posti: uno nella barra laterale, l'altro fuori, per quando e' chiusa
        var docked = Assert.Single(shell.Descendants(), x => Name(x) == "SideNavHost");
        var closed = Assert.Single(shell.Descendants(), x => Name(x) == "TitleNavHost");
        Assert.Contains(docked.Ancestors(), x => Name(x) == "Sidebar");
        Assert.DoesNotContain(closed.Ancestors(), x => Name(x) == "Sidebar");
        Assert.Equal(new[] { "notes", "network", "map", "calendar" },
            tabs.Elements().Select(x => (string?)x.Attribute("Tag")));
        Assert.Equal(new[] { "{ui:T 'Pagine'}", "{ui:T 'Rete'}", "{ui:T 'Mappa'}", "{ui:T 'Calendario'}" },
            tabs.Elements().Select(x => (string?)x.Attribute("AutomationProperties.Name")));
        Assert.All(tabs.Elements(), x => Assert.Equal("workspace", (string?)x.Attribute("GroupName")));
    }

    [Theory]
    [InlineData("Windows.xaml")]
    [InlineData("Desktop.axaml")]
    public void Brand_and_scan_progress_have_one_place(string name)
    {
        var shell = Load(name);
        var sidebar = Assert.Single(shell.Descendants(), x => Name(x) == "Sidebar");
        var brand = Assert.Single(shell.Descendants(), x => Name(x) == "Brand");
        Assert.DoesNotContain(brand.Ancestors(), x => x == sidebar);
        Assert.Contains(brand.Descendants(), x => Name(x) == "BrandLogo");
        Assert.Equal("DuckNote", (string?)Assert.Single(brand.Descendants(), x => Name(x) == "BrandName").Attribute("Text"));
        // l'avanzamento delle analisi si vede sulla voce Rete, e in nessun altro posto
        Assert.DoesNotContain(shell.Descendants(), x => x.Name.LocalName == "ProgressBar");
        var scan = Assert.Single(shell.Descendants(), x => Name(x) == "NavScan");
        Assert.Contains(scan.Ancestors(), x => Name(x) == "NavNetwork");
    }

    [Theory]
    [InlineData("Windows.xaml")]
    [InlineData("Desktop.axaml")]
    public void Sidebar_contains_books_not_identity_or_global_commands(string name)
    {
        var shell = Load(name);
        var sidebar = Assert.Single(shell.Descendants(), x => Name(x) == "Sidebar");
        Assert.Contains(sidebar.Descendants(), x => Name(x) == "NavigatorHost");
        Assert.DoesNotContain(shell.Descendants(), x => Name(x) is "BtnAccount" or "AccountPhoto" or "AccountName");
        foreach (var command in new[] { "BtnLock", "BtnSettings", "BtnPalette", "BtnSidebar", "BtnTheme" })
        {
            var button = Assert.Single(shell.Descendants(), x => Name(x) == command);
            Assert.DoesNotContain(sidebar.Descendants(), x => x == button);
            Assert.False(string.IsNullOrWhiteSpace((string?)button.Attribute("AutomationProperties.Name")));
            Assert.Equal("True", (string?)button.Attribute("Focusable"));
        }
    }
}
