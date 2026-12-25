using System.Windows.Markup;

namespace DuckNote.App.Ui;

/// <summary>
/// Un testo dell'interfaccia nello XAML: <c>Text="{ui:T 'Salvataggio'}"</c>. Lo stesso di L.T nel
/// codice: l'italiano e' la chiave, l'inglese viene dal catalogo.
/// </summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TExtension(string text) : MarkupExtension
{
    [ConstructorArgument("text")]
    public string Text { get; set; } = text;

    public override object ProvideValue(IServiceProvider serviceProvider) => L.T(Text);
}
