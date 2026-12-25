using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;

namespace DuckNote.Notes.Settings;

/// <summary>
/// DuckNote che si chiude e si riapre da sola (la lingua cambiata, un altro spazio): prima si
/// chiude come sempre, salvando, e la copia nuova aspetta che quella vecchia sia uscita, se no
/// troverebbe la nota ancora in mano sua («DuckNote e' gia' aperto»).
/// </summary>
public static class Relaunch
{
    private const string After = "--after";

    /// <summary>Alla chiusura si riapre.</summary>
    public static bool Wanted { get; set; }

    /// <summary>Dopo aver salvato tutto: se si era chiesto, parte la copia nuova.</summary>
    public static void OnExit()
    {
        if (Wanted)
        {
            Wanted = false;
            Start();
        }
    }

    /// <summary>Fa partire la copia nuova, che aspetta l'uscita di questa.</summary>
    public static bool Start()
    {
        if (Environment.ProcessPath is not { } exe)
        {
            return false;
        }

        try
        {
            using Process? process = Process.Start(Command(exe, OperatingSystem.IsMacOS(), Environment.ProcessId, Environment.GetCommandLineArgs()[0]));
            return process is not null;
        }
        catch (Exception problem) when (problem is Win32Exception or InvalidOperationException or IOException)
        {
            return false;
        }
    }

    /// <summary>
    /// Il comando che riapre: dentro un pacchetto .app si riapre il pacchetto, non il programma
    /// nudo; se a girare e' il comando dotnet (dai sorgenti), gli si ridice quale programma.
    /// </summary>
    public static ProcessStartInfo Command(string exe, bool mac, int pid, string program = "")
    {
        int bundle = exe.IndexOf(".app/Contents/MacOS/", StringComparison.Ordinal);
        string[] wait = [After, pid.ToString(CultureInfo.InvariantCulture)];
        if (Path.GetFileNameWithoutExtension(exe) == "dotnet" && program.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            wait = [program, .. wait];
        }

        ProcessStartInfo start = bundle > 0 && mac
            ? new ProcessStartInfo("/usr/bin/open", ["-n", exe[..(bundle + 4)], "--args", .. wait])
            : new ProcessStartInfo(exe, wait);
        start.UseShellExecute = false;
        return start;
    }

    /// <summary>All'avvio, con "--after 1234": si aspetta che la copia di prima sia uscita (al massimo mezzo minuto).</summary>
    public static void WaitForPrevious(IReadOnlyList<string> args)
    {
        for (int at = 0; at + 1 < args.Count; at++)
        {
            if (args[at] != After || !int.TryParse(args[at + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int pid))
            {
                continue;
            }

            try
            {
                using Process previous = Process.GetProcessById(pid);
                previous.WaitForExit(TimeSpan.FromSeconds(30));
            }
            catch (Exception problem) when (problem is ArgumentException or InvalidOperationException or Win32Exception)
            {
                // gia' uscita
            }

            return;
        }
    }
}
