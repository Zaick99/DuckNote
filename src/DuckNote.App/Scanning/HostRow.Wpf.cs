namespace DuckNote.App.Scanning;

/// <summary>Quel che serve solo alla tabella WPF.</summary>
public sealed partial class HostRow
{
    /// <summary>La matita «Scritto nella nota»: solo per gli indirizzi scritti nei fogli.</summary>
    public System.Windows.Visibility NoteVis => InSheets ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;

    /// <summary>Il segno della mappa: un apparato disegnato su una mappa della nota.</summary>
    public System.Windows.Visibility MapVis => OnMap ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
}
