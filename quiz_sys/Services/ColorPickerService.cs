using System.Windows;
using System.Windows.Interop;

using Forms = System.Windows.Forms;

namespace quiz_sys.Services;

using QuizSys.Core.Infrastructure;

public sealed class ColorPickerService
{
    public string? PickColor(string? initialHex)
    {
        using var dialog = new Forms.ColorDialog
        {
            FullOpen = true,
            AnyColor = true,
            Color = ParseColor(initialHex)
        };

        var ownerHandle = ResolveOwnerHandle();
        var result = ownerHandle == IntPtr.Zero
            ? dialog.ShowDialog()
            : dialog.ShowDialog(new OwnerWindow(ownerHandle));
        if (result != Forms.DialogResult.OK)
        {
            return null;
        }

        var color = dialog.Color;
        return $"#{color.R:X2}{color.G:X2}{color.B:X2}".ToLowerInvariant();
    }

    private static System.Drawing.Color ParseColor(string? hex)
    {
        if (PortalTheme.TryNormalizeHex(hex, out var normalized))
        {
            return System.Drawing.Color.FromArgb(
                Convert.ToInt32(normalized.Substring(1, 2), 16),
                Convert.ToInt32(normalized.Substring(3, 2), 16),
                Convert.ToInt32(normalized.Substring(5, 2), 16));
        }

        return System.Drawing.Color.FromArgb(37, 99, 235);
    }

    private static IntPtr ResolveOwnerHandle()
    {
        var window = Application.Current?.MainWindow;
        if (window is null)
        {
            return IntPtr.Zero;
        }

        try
        {
            return new WindowInteropHelper(window).Handle;
        }
        catch
        {
            return IntPtr.Zero;
        }
    }

    private sealed class OwnerWindow : Forms.IWin32Window
    {
        public OwnerWindow(IntPtr handle)
        {
            Handle = handle;
        }

        public IntPtr Handle { get; }
    }
}
