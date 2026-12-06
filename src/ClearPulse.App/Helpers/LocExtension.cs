using System.Windows.Data;
using System.Windows.Markup;
using ClearPulse.Core.Interfaces;

namespace ClearPulse.App.Helpers;

public static class LocBridge
{
    public static ILocalizationService? Service { get; set; }
}

[MarkupExtensionReturnType(typeof(BindingExpression))]
public sealed class LocExtension : MarkupExtension
{
    public string Key { get; set; }

    public LocExtension(string key) => Key = key;

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        var binding = new Binding($"[{Key}]")
        {
            Source = LocBridge.Service,
            Mode = BindingMode.OneWay
        };
        return binding.ProvideValue(serviceProvider);
    }
}
