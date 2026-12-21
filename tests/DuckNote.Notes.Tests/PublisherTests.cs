using DuckNote.Notes.Updates;

namespace DuckNote.Notes.Tests;

public sealed class PublisherTests
{
    private const string AdHoc = """
        Executable=/Applications/DuckNote.app/Contents/MacOS/DuckNote
        Identifier=net.ducknote.app
        Format=app bundle with Mach-O thin (arm64)
        Signature=adhoc
        TeamIdentifier=not set
        """;

    private const string Signed = """
        Identifier=net.ducknote.app
        Authority=Developer ID Application: Esempio (AB12CD34EF)
        TeamIdentifier=AB12CD34EF
        """;

    [Fact]
    public void Codesign_output_gives_team_and_identifier()
    {
        Assert.Equal((null, "net.ducknote.app"), Publisher.FromCodesign(AdHoc));
        Assert.Equal(("AB12CD34EF", "net.ducknote.app"), Publisher.FromCodesign(Signed));
    }

    [Fact]
    public void A_signed_app_takes_only_the_same_developer()
    {
        var signed = Publisher.FromCodesign(Signed);
        Assert.Null(Publisher.SameOnMac(signed, signed));
        Assert.Contains("manca la firma Developer ID", Publisher.SameOnMac(signed, Publisher.FromCodesign(AdHoc)), StringComparison.Ordinal);
        Assert.Contains("un altro sviluppatore", Publisher.SameOnMac(signed, ("ZZ99ZZ99ZZ", "net.ducknote.app")), StringComparison.Ordinal);
        Assert.Contains("non è DuckNote", Publisher.SameOnMac(signed, ("AB12CD34EF", "com.example.other")), StringComparison.Ordinal);

        // un'app ad hoc non ha un editore da difendere: basta lo stesso identificativo
        Assert.Null(Publisher.SameOnMac(Publisher.FromCodesign(AdHoc), signed));
        Assert.NotNull(Publisher.SameOnMac(Publisher.FromCodesign(AdHoc), (null, "com.example.other")));
    }

    [Fact]
    public void On_windows_a_signed_exe_takes_only_the_same_certificate()
    {
        Assert.Null(Publisher.SameOnWindows(null, null));
        Assert.Null(Publisher.SameOnWindows(null, "ABCDEF"));
        Assert.Null(Publisher.SameOnWindows("abcdef", "ABCDEF"));
        Assert.NotNull(Publisher.SameOnWindows("ABCDEF", null));
        Assert.NotNull(Publisher.SameOnWindows("ABCDEF", "123456"));
    }
}
