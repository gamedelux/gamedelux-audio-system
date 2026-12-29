using System.Runtime.InteropServices.WindowsRuntime;
using GdlStudio.Core.Session;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage;

namespace GdlStudio.App.Services;

/// <summary>
/// Testhilfe: legt Hauptfenster, Stream-Preview-Ansicht, Routing- und Fat-Channel-Fenster als PNG ab
/// und beendet die App. Nur aktiv, wenn GAS_SNAPSHOT_DIR gesetzt ist. Verändert die Sitzung nicht dauerhaft.
/// </summary>
internal static class UiSnapshot
{
    public static async Task RunAsync(MainWindow w, string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            var mixer = w.Mixer;
            await Task.Delay(4000);
            await SaveAsync(w.RootElement, dir, "1-hauptfenster.png");

            var before = mixer.MonitorSource;
            mixer.MonitorSource = MonitorSource.StreamPreview;
            await Task.Delay(800);
            await SaveAsync(w.RootElement, dir, "2-stream-preview.png");
            mixer.MonitorSource = before;

            mixer.BeginLayoutEdit();
            await Task.Delay(500);
            await SaveAsync(w.RootElement, dir, "3-layout-modus.png");
            mixer.CancelLayoutEdit();

            w.OpenRoutingForTest();
            await Task.Delay(2500);
            if (w.RoutingRoot is { } r) await SaveAsync(r, dir, "4-routing.png");

            if (mixer.AllStrips.FirstOrDefault(s => s.HasAudio && s.Kind == StripKind.Input) is { } first) first.OpenFatChannel();
            await Task.Delay(2500);
            if (w.FatRoot is { } f) await SaveAsync(f, dir, "5-fat-channel.png");

            File.WriteAllText(Path.Combine(dir, "fertig.txt"), "ok " + DateTime.Now.ToString("s"));
        }
        catch (Exception ex)
        {
            File.WriteAllText(Path.Combine(dir, "fertig.txt"), "FEHLER " + ex);
        }
        w.CloseToolWindows();
        w.Close();
    }

    private static async Task SaveAsync(FrameworkElement element, string dir, string name)
    {
        var rtb = new RenderTargetBitmap();
        await rtb.RenderAsync(element);
        var pixels = await rtb.GetPixelsAsync();
        var folder = await StorageFolder.GetFolderFromPathAsync(dir);
        var file = await folder.CreateFileAsync(name, CreationCollisionOption.ReplaceExisting);
        using var stream = await file.OpenAsync(FileAccessMode.ReadWrite);
        var enc = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        var dpi = 96 * (element.XamlRoot?.RasterizationScale ?? 1.0);
        enc.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, (uint)rtb.PixelWidth, (uint)rtb.PixelHeight, dpi, dpi, pixels.ToArray());
        await enc.FlushAsync();
        AppLog.Write("Testaufnahme: " + name);
    }
}
