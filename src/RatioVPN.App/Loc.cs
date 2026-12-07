using System;
using System.Windows.Markup;
using RatioVPN.Core.L10n;

namespace RatioVPN.App;

/// <summary>
/// Text aus den Sprachtabellen für XAML: Text="{l:T nav.cockpit}".
/// Die Sprache steht beim Laden der Oberfläche fest; ein Wechsel wirkt nach dem Neustart.
/// </summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TExtension : MarkupExtension
{
    public TExtension() { }
    public TExtension(string key) { Key = key; }

    [ConstructorArgument("key")]
    public string Key { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider) => L.T(Key);
}
