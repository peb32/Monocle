using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;

namespace Monocle;

public static class Images
{
    public static string Folder => Settings.Current.Folder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Monocle");

    public static string SaveDefault(Bitmap image)
    {
        var path = Logic.DefaultPath(Folder, DateTime.Now, File.Exists);
        Save(image, path, false);
        return path;
    }

    public static void Save(Bitmap image, string path, bool overwrite)
    {
        BitmapEncoderOptions format = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".png" => PngBitmapEncoderOptions.Default,
            ".jpg" or ".jpeg" => new JpegBitmapEncoderOptions { Quality = 90 },
            var other => throw new InvalidOperationException($"Cannot save as \"{other}\". Use .png or .jpg."),
        };
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // Written beside the target first, so a failed save never damages an existing file.
        var temp = Path.Combine(Path.GetDirectoryName(path)!, Path.GetRandomFileName());
        try
        {
            image.Save(temp, format);
            File.Move(temp, path, overwrite);
        }
        finally { File.Delete(temp); }
    }

    public static async Task Copy(Bitmap image, TopLevel top)
    {
        if (OperatingSystem.IsMacOS()) { await MacPlatform.CopyImage(image); return; }
        var clipboard = top.Clipboard ?? throw new InvalidOperationException("No clipboard available.");
        var item = new DataTransferItem();
        item.SetBitmap(image);
        var data = new DataTransfer();
        data.Add(item);
        await clipboard.SetDataAsync(data);
        await clipboard.FlushAsync(); // keeps the image after we exit
    }
}
