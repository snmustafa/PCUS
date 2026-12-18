using System.Windows.Data;
using System.Windows.Markup;
using Pcus.Core;

namespace Pcus.Controls;

/// <summary>
/// XAML translation shortcut: Text="{c:T card_cpu}".
/// Returns the text for the selected language; all texts update instantly when the language changes.
/// </summary>
[MarkupExtensionReturnType(typeof(object))]
public sealed class T : MarkupExtension
{
    public T() { }
    public T(string key) => Key = key;

    [ConstructorArgument("key")]
    public string Key { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider)
        => new Binding($"[{Key}]") { Source = Loc.Instance, Mode = BindingMode.OneWay }.ProvideValue(serviceProvider);
}
