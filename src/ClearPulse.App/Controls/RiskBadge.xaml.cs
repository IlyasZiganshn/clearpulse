using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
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
        var loc = LocBridge.Service;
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

        PillText.Text = loc?[labelKey] ?? Risk.ToString();
        if (TryFindResource(fgKey) is Brush fg) PillText.Foreground = fg;
        if (TryFindResource(bgKey) is Brush bg) PillBorder.Background = bg;
    }
}
