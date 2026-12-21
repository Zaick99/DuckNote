using DuckNote.Notes.Settings;

namespace DuckNote.Notes.Tests;

[Collection("SecretSeal")]
public sealed class WorkModeTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ducknote-mode-" + Guid.NewGuid().ToString("N"));

    public WorkModeTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void A_new_install_contacts_nothing_until_a_choice_is_made()
    {
        AppSettings fresh = AppSettings.Load(Path.Combine(_dir, "settings.json"));

        Assert.Equal(WorkModes.Manual, fresh.WorkMode);
        Assert.False(fresh.MonitorEnabled);
        Assert.False(fresh.WorkModeChosen);
        Assert.False(WorkModes.AllowsAutomatic(fresh.WorkMode));
    }

    [Fact]
    public void Whoever_updates_keeps_the_monitoring_they_had()
    {
        string path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, """{ "MonitorEnabled": true, "Theme": "dark" }""");

        AppSettings old = AppSettings.Load(path);

        Assert.Equal(WorkModes.Monitor, old.WorkMode);
        Assert.True(old.MonitorEnabled);
        Assert.True(WorkModes.AllowsAutomatic(old.WorkMode));
        Assert.False(old.WorkModeChosen);
    }

    [Fact]
    public void Only_monitoring_lets_DuckNote_act_by_itself()
    {
        Assert.False(WorkModes.AllowsAutomatic(WorkModes.Notes));
        Assert.False(WorkModes.AllowsAutomatic(WorkModes.Manual));
        Assert.True(WorkModes.AllowsAutomatic(WorkModes.Monitor));
        Assert.Equal(WorkModes.Monitor, WorkModes.Clean("qualcosa"));
        Assert.Equal("Solo appunti", WorkModes.Label(WorkModes.Notes));

        string path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, """{ "WorkMode": "sconosciuto" }""");
        Assert.Equal(WorkModes.Monitor, AppSettings.Load(path).WorkMode);
    }
}
