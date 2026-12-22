using System.IO;
using System.Text;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace DynamicIsland.Services;

/// <summary>
/// 调用 Windows 10/11 原生离线 WinRT OcrEngine，对本地图片文件进行文字识别（零第三方依赖）。
/// </summary>
public static class OcrService
{
    public static async Task<string?> RecognizeImageFileAsync(string imagePath)
    {
        if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath))
            return null;

        try
        {
            var engine = OcrEngine.TryCreateFromUserProfileLanguages()
                         ?? OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("zh-Hans-CN"))
                         ?? OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("en-US"));
            if (engine == null) return null;

            await using var fs = File.OpenRead(imagePath);
            using var ras = fs.AsRandomAccessStream();
            var decoder = await BitmapDecoder.CreateAsync(ras);
            using var softBmp = await decoder.GetSoftwareBitmapAsync(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Premultiplied);

            var result = await engine.RecognizeAsync(softBmp);
            if (result == null || result.Lines.Count == 0) return string.Empty;

            var sb = new StringBuilder();
            foreach (var line in result.Lines)
            {
                sb.AppendLine(line.Text);
            }
            return sb.ToString().Trim();
        }
        catch
        {
            return null;
        }
    }
}
