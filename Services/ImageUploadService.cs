using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.Processing;

namespace MoodBite.Services
{
    public enum ImageUploadError
    {
        None,
        InvalidType,
        TooLarge,
        InvalidContent
    }

    public sealed record ImageUploadResult(byte[]? JpegBytes, ImageUploadError Error)
    {
        public bool Success => Error == ImageUploadError.None && JpegBytes is not null;
    }

    public class ImageUploadService
    {
        private const long MaxPixels = 12_000_000;

        private static readonly HashSet<string> AllowedImageTypes = new(StringComparer.OrdinalIgnoreCase)
            { "image/jpeg", "image/jpg", "image/png", "image/webp" };

        // The Content-Type header is client-controlled, so also restrict which decoders
        // ImageSharp may use: a TIFF/BMP/GIF disguised as "image/png" is rejected as an
        // unknown format instead of reaching those decoders.
        private static readonly Configuration DecoderConfiguration = new(
            new JpegConfigurationModule(),
            new PngConfigurationModule(),
            new WebpConfigurationModule());

        private static readonly DecoderOptions IdentifyOptions = new()
        {
            Configuration = DecoderConfiguration
        };

        private static readonly DecoderOptions LoadOptions = new()
        {
            Configuration = DecoderConfiguration,
            MaxFrames = 1,
            SkipMetadata = true
        };

        public async Task<ImageUploadResult> ReadAsJpegAsync(
            IFormFile file,
            long maxBytes,
            int? maxWidth = null,
            CancellationToken cancellationToken = default)
        {
            var mime = file.ContentType?.ToLowerInvariant() ?? "";
            if (!AllowedImageTypes.Contains(mime))
            {
                return new ImageUploadResult(null, ImageUploadError.InvalidType);
            }

            if (file.Length > maxBytes)
            {
                return new ImageUploadResult(null, ImageUploadError.TooLarge);
            }

            try
            {
                await using var input = file.OpenReadStream();
                var info = await Image.IdentifyAsync(IdentifyOptions, input, cancellationToken);
                if (info == null || info.Width <= 0 || info.Height <= 0 ||
                    (long)info.Width * info.Height > MaxPixels)
                {
                    return new ImageUploadResult(null, ImageUploadError.InvalidContent);
                }

                input.Position = 0;
                using var image = await Image.LoadAsync(LoadOptions, input, cancellationToken);

                if (maxWidth.HasValue && image.Width > maxWidth.Value)
                {
                    image.Mutate(x => x.Resize(new ResizeOptions
                    {
                        Size = new Size(maxWidth.Value, 0),
                        Mode = ResizeMode.Max
                    }));
                }

                await using var output = new MemoryStream();
                await image.SaveAsJpegAsync(
                    output,
                    new SixLabors.ImageSharp.Formats.Jpeg.JpegEncoder { Quality = 85 },
                    cancellationToken);

                return new ImageUploadResult(output.ToArray(), ImageUploadError.None);
            }
            catch (Exception ex) when (ex is ImageFormatException || ex is InvalidImageContentException)
            {
                return new ImageUploadResult(null, ImageUploadError.InvalidContent);
            }
        }

        public async Task<string> SaveJpegAsync(
            byte[] imageBytes,
            string relativeFolder,
            string fileName,
            CancellationToken cancellationToken = default)
        {
            var folder = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", relativeFolder);
            Directory.CreateDirectory(folder);
            await File.WriteAllBytesAsync(Path.Combine(folder, fileName), imageBytes, cancellationToken);
            return $"/{relativeFolder.Replace('\\', '/')}/{fileName}";
        }

        public void DeletePublicFile(string publicPath)
        {
            var physicalPath = Path.Combine(
                Directory.GetCurrentDirectory(),
                "wwwroot",
                publicPath.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));

            if (File.Exists(physicalPath))
            {
                File.Delete(physicalPath);
            }
        }
    }
}
