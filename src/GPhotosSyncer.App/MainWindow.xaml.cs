using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.Windows.Storage.Pickers;
using Windows.Graphics;

namespace GPhotosSyncer.App;

public sealed partial class MainWindow : Window
{
    const int DefaultLogicalWidth = 1040;
    const int DefaultLogicalHeight = 820;
    const int MinLogicalWidth = 520;
    const int MinLogicalHeight = 520;

    public MainWindow()
    {
        InitializeComponent();
        Title = "GPhotos Takeout Sync";

        // The folder picker lives here because desktop pickers need the window's WindowId.
        View.Vm.PickFolder = PickFolderAsync;

        ApplyWindowBounds();

        if (MicaController.IsSupported())
            SystemBackdrop = new MicaBackdrop();
        else if (DesktopAcrylicController.IsSupported())
            SystemBackdrop = new DesktopAcrylicBackdrop();
        else
            View.ApplyFallbackBackground();

        TrySetWindowIcon(AppWindow);

        AppWindow.Changed += (_, args) =>
        {
            if (args.DidSizeChange || args.DidPresenterChange)
                TrackWindowBounds();
        };

        Closed += (_, _) =>
        {
            TrackWindowBounds();
            View.Vm.Shutdown();
        };
    }

    private void ApplyWindowBounds()
    {
        var scale = GetScaleFactor();
        var workArea = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;

        int minW = (int)Math.Round(MinLogicalWidth * scale);
        int minH = (int)Math.Round(MinLogicalHeight * scale);
        int logicalW = View.Vm.WindowWidth > 0 ? View.Vm.WindowWidth : DefaultLogicalWidth;
        int logicalH = View.Vm.WindowHeight > 0 ? View.Vm.WindowHeight : DefaultLogicalHeight;

        int maxW = Math.Max(minW, workArea.Width - 40);
        int maxH = Math.Max(minH, workArea.Height - 40);
        int finalW = Math.Clamp((int)Math.Round(logicalW * scale), minW, maxW);
        int finalH = Math.Clamp((int)Math.Round(logicalH * scale), minH, maxH);

        AppWindow.Resize(new SizeInt32(finalW, finalH));

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = Math.Min(minW, workArea.Width);
            presenter.PreferredMinimumHeight = Math.Min(minH, workArea.Height);
            if (View.Vm.WindowMaximized)
                presenter.Maximize();
        }
    }

    private void TrackWindowBounds()
    {
        if (AppWindow.Presenter is not OverlappedPresenter presenter) return;
        if (presenter.State == OverlappedPresenterState.Minimized) return;

        View.Vm.WindowMaximized = presenter.State == OverlappedPresenterState.Maximized;
        if (presenter.State == OverlappedPresenterState.Restored
            && AppWindow.Size.Width > 0
            && AppWindow.Size.Height > 0)
        {
            var scale = GetScaleFactor();
            View.Vm.WindowWidth = (int)Math.Round(AppWindow.Size.Width / scale);
            View.Vm.WindowHeight = (int)Math.Round(AppWindow.Size.Height / scale);
        }
    }

    private double GetScaleFactor()
    {
        var hwnd = Win32Interop.GetWindowFromWindowId(AppWindow.Id);
        var dpi = GetDpiForWindow(hwnd);
        return dpi > 0 ? dpi / 96.0 : 1.0;
    }

    // Kept alive for the process lifetime: AppWindow.SetIcon does not duplicate the HICON,
    // so destroying it after assignment would blank the icon we just set.
    private static IntPtr _windowIconHandle;

    /// <summary>Sets the title-bar/taskbar icon from the .exe's own embedded icon (ApplicationIcon),
    /// so it works even as a single-file build with no loose .ico on disk.</summary>
    private static void TrySetWindowIcon(AppWindow appWindow)
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) return;
            if (ExtractIconEx(exe, 0, out var large, out var small, 1) == 0) return;
            var hIcon = large != IntPtr.Zero ? large : small;
            if (hIcon == IntPtr.Zero) return;
            appWindow.SetIcon(Win32Interop.GetIconIdFromIcon(hIcon));
            _windowIconHandle = hIcon;
            var unused = hIcon == large ? small : large;
            if (unused != IntPtr.Zero) DestroyIcon(unused);
        }
        catch { /* the icon is cosmetic — never fail startup over it */ }
    }

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(IntPtr hwnd);

    [LibraryImport("shell32.dll", EntryPoint = "ExtractIconExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint ExtractIconEx(string file, int index, out IntPtr largeIcon, out IntPtr smallIcon, uint count);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyIcon(IntPtr hIcon);

    private async Task<string?> PickFolderAsync()
    {
        var picker = new FolderPicker(AppWindow.Id)
        {
            SuggestedStartLocation = PickerLocationId.ComputerFolder
        };
        var result = await picker.PickSingleFolderAsync();
        return result?.Path;
    }
}
