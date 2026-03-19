using MudBlazor;

namespace LogAuditExplorer.App.UI.Theme;

public static class AppTheme
{
    public static MudTheme Theme { get; } = new()
    {
        PaletteLight = new PaletteLight
        {
            Primary = "#2f6feb",
            Secondary = "#2aa198",
            Background = "#f4f6f8",
            Surface = "#ffffff",
            TextPrimary = "#1f2328",
            TextSecondary = "#57606a"
        },
        PaletteDark = new PaletteDark
        {
            Primary = "#4c8dff",
            Secondary = "#2aa198",
            Background = "#1f2429",
            Surface = "#262b31",
            TextPrimary = "#f5f7fa",
            TextSecondary = "#b6c0ca"
        },
        Typography = new Typography
        {
            Default = new DefaultTypography
            {
                FontFamily = new[] { "IBM Plex Sans", "Segoe UI", "Arial", "sans-serif" }
            }
        },
        LayoutProperties = new LayoutProperties
        {
            AppbarHeight = "52px"
        }
    };
}
