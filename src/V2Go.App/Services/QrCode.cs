using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using ZXing;
using ZXing.Common;

namespace V2Go.App.Services;

public static class QrCode
{
    public static Bitmap Create(string text)
    {
        var writer = new BarcodeWriterPixelData
        {
            Format = BarcodeFormat.QR_CODE,
            Options = new ZXing.QrCode.QrCodeEncodingOptions { Width = 640, Height = 640, Margin = 2, CharacterSet = "UTF-8" },
        };
        var data = writer.Write(text);
        var pin = GCHandle.Alloc(data.Pixels, GCHandleType.Pinned);
        try { return new(PixelFormat.Bgra8888, AlphaFormat.Opaque, pin.AddrOfPinnedObject(), new(data.Width, data.Height), new(96, 96), data.Width * 4); }
        finally { pin.Free(); }
    }

    public static string? Read(Bitmap image)
    {
        // Paint on white, so transparent pictures work too; red and blue may be swapped, which does not matter for brightness.
        var size = image.PixelSize;
        using var flat = new RenderTargetBitmap(size, new(96, 96));
        using (var d = flat.CreateDrawingContext())
        {
            d.FillRectangle(Avalonia.Media.Brushes.White, new(0, 0, size.Width, size.Height));
            d.DrawImage(image, new(image.Size), new(0, 0, size.Width, size.Height));
        }
        var pixels = new byte[size.Width * size.Height * 4];
        var pin = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try { flat.CopyPixels(new PixelRect(size), pin.AddrOfPinnedObject(), pixels.Length, size.Width * 4); }
        finally { pin.Free(); }
        return Read(new RGBLuminanceSource(pixels, size.Width, size.Height, RGBLuminanceSource.BitmapFormat.BGR32));
    }

    /// <summary>Reads a picture of a camera, which starts with one byte of brightness for each point.</summary>
    public static string? Read(byte[] picture, int width, int height) => Read(new PlanarYUVLuminanceSource(picture, width, height, 0, 0, width, height, false));

    static string? Read(LuminanceSource source)
    {
        var reader = new BarcodeReaderGeneric { AutoRotate = true, Options = new DecodingOptions { TryHarder = true, TryInverted = true, PossibleFormats = [BarcodeFormat.QR_CODE] } };
        return reader.Decode(source)?.Text;
    }
}
