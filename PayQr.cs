namespace Tempo;

/// <summary>The pay-link QR code, shared by the PDF and the screen so both print the same thing.</summary>
public static class PayQr
{
    public const int QuietZone = 4;   // modules of white around the code (the QR spec asks for 4)

    /// <summary>The address the QR encodes: the pay link, tagged with the invoice number the same way the PDF does.</summary>
    public static string Url(Invoice inv) => StripeSync.WithReference(inv.PayLink ?? "", inv.Number);

    /// <summary>The QR matrix for an invoice, or null when it has no pay link or the link is too long for the encoder.</summary>
    public static bool[,]? Matrix(Invoice inv) => string.IsNullOrWhiteSpace(inv.PayLink) ? null : QrCode.Encode(Url(inv));

    /// <summary>Whole pixels per module so the code fills about <paramref name="targetPx"/> pixels (never below 1), quiet zone included.</summary>
    public static int Scale(int modules, int targetPx, int quiet = QuietZone) => Math.Max(1, targetPx / (modules + 2 * quiet));

    /// <summary>Side of the bitmap in pixels: (modules + 2 x quiet) x scale.</summary>
    public static int PixelSize(int modules, int scale, int quiet = QuietZone) => (modules + 2 * quiet) * scale;

    /// <summary>Gray8 pixels, 0 for a dark module and 255 for the white background and quiet zone. Row-major, PixelSize x PixelSize.</summary>
    public static byte[] Pixels(bool[,] matrix, int scale, int quiet = QuietZone)
    {
        int n = matrix.GetLength(0), side = PixelSize(n, scale, quiet);
        var px = new byte[side * side];
        Array.Fill(px, (byte)255);
        for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
            {
                int r = y / scale - quiet, c = x / scale - quiet;
                if (r >= 0 && c >= 0 && r < n && c < n && matrix[r, c]) px[y * side + x] = 0;
            }
        return px;
    }
}
