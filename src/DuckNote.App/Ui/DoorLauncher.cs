using System.Diagnostics;
using System.IO;
using DuckNote.Notes.Hosts;

namespace DuckNote.App.Ui;

/// <summary>
/// Apre un'apertura di un host su Windows: la pagina web nel browser, le condivisioni in Esplora
/// risorse, il desktop remoto con mstsc. La usano la pagina Rete e la scheda dell'apparato sulla
/// mappa; say dice com'e' andata.
/// </summary>
public static class DoorLauncher
{
    public static void Open(HostDoor door, Action<string> say)
    {
        try
        {
            ProcessStartInfo start = door.Kind switch
            {
                "share" => new ProcessStartInfo("explorer.exe", door.Target) { UseShellExecute = true },
                "rdp" => new ProcessStartInfo("mstsc.exe", $"/v:{door.Target}") { UseShellExecute = true },
                _ => new ProcessStartInfo(door.Target) { UseShellExecute = true }
            };
            Process.Start(start);
            say(L.F($"Aperto {door.Label}."));
        }
        catch (Exception problem) when (problem is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            say(L.F($"Non si è aperto {door.Label}: {problem.Message}"));
        }
    }
}
