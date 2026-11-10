namespace Namaz.App.Views.Pages;

/// <summary>Pages implement this so the shell can refresh them when state changes.</summary>
public interface IPageView
{
    void Refresh();
}
