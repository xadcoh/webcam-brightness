using System.Drawing;

namespace WebcamBrightness.App.Services;

internal static class AppIcon
{
    public static Icon Load()
    {
        try
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(path))
            {
                var icon = Icon.ExtractAssociatedIcon(path);
                if (icon is not null)
                {
                    return icon;
                }
            }
        }
        catch (Exception)
        {
            // Fall through to the stock icon.
        }

        return (Icon)SystemIcons.Application.Clone();
    }
}
