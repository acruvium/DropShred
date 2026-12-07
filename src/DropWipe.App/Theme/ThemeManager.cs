using DropWipe.App.Interop;
using DropWipe.Core.Settings;

namespace DropWipe.App.Theme;

public static class ThemeManager
{
    public static event EventHandler? ThemeChanged;

    public static ThemeColors Current { get; private set; } = ThemeColors.Light;

    public static bool AnimationsEnabled
    {
        get
        {
            try
            {
                return Application.SystemVisualSettings.ClientAreaAnimationEnabled;
            }
            catch
            {
                return true;
            }
        }
    }

    public static void Apply(ThemePreference preference)
    {
#pragma warning disable WFO5001
        SystemColorMode targetMode = preference switch
        {
            ThemePreference.Light => SystemColorMode.Classic,
            ThemePreference.Dark => SystemColorMode.Dark,
            _ => SystemColorMode.System
        };
        Application.SetColorMode(targetMode);
#pragma warning restore WFO5001

        bool highContrast;
        try
        {
            highContrast = Application.SystemVisualSettings.HighContrastEnabled || SystemInformation.HighContrast;
        }
        catch
        {
            highContrast = SystemInformation.HighContrast;
        }

        if (highContrast)
        {
            Current = ThemeColors.HighContrast;
        }
        else
        {
            bool isDark = preference switch
            {
                ThemePreference.Dark => true,
                ThemePreference.Light => false,
                _ => IsSystemDark()
            };
            Current = isDark ? ThemeColors.Dark : ThemeColors.Light;
        }

        ThemeChanged?.Invoke(null, EventArgs.Empty);
    }

    public static void ApplyWindowFrame(Form form)
    {
        if (!form.IsHandleCreated) return;

        int round = NativeMethods.DWMWCP_ROUND;
        NativeMethods.DwmSetWindowAttribute(form.Handle, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));

        int dark = Current.IsDark ? 1 : 0;
        NativeMethods.DwmSetWindowAttribute(form.Handle, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));

        int borderColor = ColorTranslator.ToWin32(Current.Border);
        NativeMethods.DwmSetWindowAttribute(form.Handle, NativeMethods.DWMWA_BORDER_COLOR, ref borderColor, sizeof(int));
    }

    public static Font CreateFont(float sizePx, FontStyle style = FontStyle.Regular)
    {
        // Spec 6.6: Segoe UI Variable / Malgun Gothic, pixel sizes (100% scale base)
        return new Font("Segoe UI Variable Text", sizePx, style, GraphicsUnit.Pixel);
    }

    // Design weight 600. GDI exposes the variable font's Semibold instance as its own family.
    private static readonly string SemiboldFamily =
        FontFamily.Families.Any(f => f.Name == "Segoe UI Variable Text Semibold")
            ? "Segoe UI Variable Text Semibold"
            : "Segoe UI Semibold";

    public static Font CreateSemiboldFont(float sizePx)
    {
        return new Font(SemiboldFamily, sizePx, FontStyle.Regular, GraphicsUnit.Pixel);
    }

    public static Font CreateIconFont(float sizePx)
    {
        // Spec 6.2: Segoe Fluent Icons (falls back gracefully to Segoe MDL2 Assets on Win10)
        using var test = new FontFamily("Segoe Fluent Icons");
        if (string.Equals(test.Name, "Segoe Fluent Icons", StringComparison.OrdinalIgnoreCase))
            return new Font("Segoe Fluent Icons", sizePx, FontStyle.Regular, GraphicsUnit.Pixel);

        return new Font("Segoe MDL2 Assets", sizePx, FontStyle.Regular, GraphicsUnit.Pixel);
    }

    private static bool IsSystemDark()
    {
        try
        {
#pragma warning disable WFO5001
            return Application.IsDarkModeEnabled;
#pragma warning restore WFO5001
        }
        catch
        {
            return false;
        }
    }
}
