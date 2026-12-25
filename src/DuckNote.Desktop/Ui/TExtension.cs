using Avalonia.Markup.Xaml;

namespace DuckNote.Desktop.Ui;

/// <summary>Un testo dell'interfaccia nello XAML, come nella versione Windows: <c>Text="{ui:T 'Sblocca'}"</c>.</summary>
public sealed class TExtension(string text) : MarkupExtension
{
    public string Text { get; set; } = text;

    public override object ProvideValue(IServiceProvider serviceProvider) => L.T(Text);
}
