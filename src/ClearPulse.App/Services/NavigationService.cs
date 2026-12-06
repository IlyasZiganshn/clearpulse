using ClearPulse.Core.Models;

namespace ClearPulse.App.Services;

public interface INavigationService
{
    NavigationSection CurrentSection { get; }
    event EventHandler<NavigationSection>? Navigated;
    void NavigateTo(NavigationSection section);
}

public sealed class NavigationService : INavigationService
{
    public NavigationSection CurrentSection { get; private set; } = NavigationSection.Dashboard;
    public event EventHandler<NavigationSection>? Navigated;

    public void NavigateTo(NavigationSection section)
    {
        if (CurrentSection == section) return;
        CurrentSection = section;
        Navigated?.Invoke(this, section);
    }
}
