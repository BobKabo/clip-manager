using System.Windows.Markup;

namespace ClipManager.Language;

/// <summary>Übersetzter Text im XAML: <c>Text="{l:T 'Einstellungen'}"</c>. Ein ' oder \ im Text braucht ein \ davor.</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TExtension(string german) : MarkupExtension
{
    [ConstructorArgument("german")]
    public string German { get; set; } = german;

    public override object ProvideValue(IServiceProvider serviceProvider) => L.T(German);
}
