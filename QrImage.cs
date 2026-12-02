using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Tempo;

/// <summary>WPF side of the pay-link QR: the bitmap (black on white with a quiet zone, whatever the theme), a PNG file and the clipboard. The sizing rules live in <see cref="PayQr"/>.</summary>
public static class QrImage
{
    /// <summary>A Gray8 bitmap about <paramref name="targetPx"/> device pixels wide, one whole number of pixels per module.</summary>
    public static BitmapSource Render(bool[,] matrix, int targetPx)
    {
        int scale = PayQr.Scale(matrix.GetLength(0), targetPx), side = PayQr.PixelSize(matrix.GetLength(0), scale);
        var bmp = BitmapSource.Create(side, side, 96, 96, PixelFormats.Gray8, null, PayQr.Pixels(matrix, scale), side);
        bmp.Freeze();
        return bmp;
    }

    public static byte[] Png(bool[,] matrix, int targetPx = 1024)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(Render(matrix, targetPx)));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    /// <summary>Asks where to save, then writes the PNG. Returns false when cancelled or the write failed (a toast says why).</summary>
    public static bool SavePng(bool[,] matrix, string defaultName, string title)
    {
        var dlg = new SaveFileDialog { Title = title, Filter = "PNG (*.png)|*.png", DefaultExt = "png", FileName = defaultName, InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures) };
        if (dlg.ShowDialog() != true) return false;
        try { File.WriteAllBytes(dlg.FileName, Png(matrix)); return true; }
        catch (Exception ex) { State.Toast(Loc.T("The QR code could not be saved: ") + ex.Message, true); return false; }
    }

    public static bool Copy(bool[,] matrix)
    {
        try
        {
            Clipboard.SetImage(new FormatConvertedBitmap(Render(matrix, 1024), PixelFormats.Bgra32, null, 0));
            return true;
        }
        catch (Exception ex) { State.Toast(Loc.T("The QR code could not be copied: ") + ex.Message, true); return false; }
    }
}
