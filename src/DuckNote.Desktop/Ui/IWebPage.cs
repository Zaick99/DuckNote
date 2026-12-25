namespace DuckNote.Desktop.Ui;

/// <summary>Una pagina della finestra fatta con il motore web: si puo' preparare prima che la si apra.</summary>
internal interface IWebPage
{
    /// <summary>La pagina ha disegnato quello che mostra (la prima volta, e a ogni ritorno).</summary>
    event Action? Painted;

    /// <summary>Un disegno completo mentre nessuno la guarda; finisce con <see cref="Warmed"/>.</summary>
    void Warm();

    event Action? Warmed;
}
