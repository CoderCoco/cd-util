using System.Windows;

namespace CdUtil.App.Views;

/// <summary>
/// The styles and colours of the section player's views, loaded once for each thread that shows
/// them: a list may hold hundreds of sections.
/// </summary>
public static class SectionLook
{
    [ThreadStatic]
    private static (bool Dark, ResourceDictionary Resources)? _loaded;

    public static ResourceDictionary Current
    {
        get
        {
            if (_loaded is not { } loaded || loaded.Dark != AppTheme.Dark)
            {
                loaded = (AppTheme.Dark, Load());
                _loaded = loaded;
            }

            return loaded.Resources;
        }
    }

    private static ResourceDictionary Load()
    {
        // Registers pack URIs when no application has been made.
        _ = Application.ResourceAssembly;
        var look = new ResourceDictionary();
        foreach (var part in new[] { "Styles", $"Sections/SectionColors{(AppTheme.Dark ? "Dark" : "Light")}", "Sections/SectionStyles" })
        {
            look.MergedDictionaries.Add((ResourceDictionary)Application.LoadComponent(
                new Uri($"/CdUtil.App;component/Views/{part}.xaml", UriKind.Relative)));
        }

        return look;
    }
}
