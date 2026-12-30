using System.Windows.Markup;

namespace IntExt.App;

/// <summary>Un testo dell'app nello XAML, nella lingua scelta: <c>Text="{local:Text common.close}"</c>.</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TextExtension(string key) : MarkupExtension
{
    [ConstructorArgument("key")]
    public string Key { get; } = key;

    public override object ProvideValue(IServiceProvider serviceProvider) => L.T(Key);
}
