using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using ClearPulse.App.Helpers;
using ClearPulse.Core.Models;

namespace ClearPulse.App.Controls;

public partial class RiskBadge : UserControl
{
    public static readonly DependencyProperty RiskProperty =
        DependencyProperty.Register(nameof(Risk), typeof(RiskLevel), typeof(RiskBadge),
            new PropertyMetadata(RiskLevel.Safe, OnRiskChanged));

    public RiskLevel Risk
    {
        get => (RiskLevel)GetValue(RiskProperty);
        set => SetValue(RiskProperty, value);
    }

    public RiskBadge()
    {
        InitializeComponent();
        Loaded += (_, _) => UpdateVisual();
    }

    private static void OnRiskChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is RiskBadge badge)
            badge.UpdateVisual();
    }

    private void UpdateVisual()
    {
        string labelKey;
        string fgKey;
        string bgKey;

        switch (Risk)
        {
            case RiskLevel.Review:
                labelKey = "Risk.Review";
                fgKey = "WarningBrush";
                bgKey = "WarningSoftBrush";
                break;
            case RiskLevel.Advanced:
                labelKey = "Risk.Advanced";
                fgKey = "DangerBrush";
                bgKey = "DangerSoftBrush";
                break;
            case RiskLevel.Protected:
                labelKey = "Risk.Protected";
                fgKey = "InfoBrush";
                bgKey = "InfoSoftBrush";
                break;
            default:
                labelKey = "Risk.Safe";
                fgKey = "SuccessBrush";
                bgKey = "SuccessSoftBrush";
                break;
        }

        if (LocBridge.Service is { } loc)
        {
            PillText.SetBinding(TextBlock.TextProperty, new Binding($"[{labelKey}]")
            {
                Source = loc,
                Mode = BindingMode.OneWay
            });
        }
        else
        {
            PillText.Text = Risk.ToString();
        }

        PillText.SetResourceReference(TextBlock.ForegroundProperty, fgKey);
        PillBorder.SetResourceReference(Border.BackgroundProperty, bgKey);
    }
}
