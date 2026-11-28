namespace DuckNote.Core.Vault;

public enum VaultSectionId : byte
{
    Note = 1,
    PreviousNote = 2,
    LastScan = 3,

    Private = 4,

    /// <summary>Le impostazioni riservate (ultimo intervallo, community SNMP, DNS): fuori da settings.json quando c'e' la cassaforte.</summary>
    Settings = 5
}
