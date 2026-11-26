using SkiaSharp;

namespace CarAnalyzer.Api.Assessments;

public sealed class PhotoStorage(IConfiguration configuration, IWebHostEnvironment environment)
{
    public const long MaxFileBytes = 10 * 1024 * 1024;
    private readonly string root = Path.GetFullPath(
        configuration["Storage:PhotosPath"] ?? Path.Combine(environment.ContentRootPath, "App_Data", "photos"));

    public async Task<Photo> SaveAsync(IFormFile file, CancellationToken cancellationToken)
    {
        if (file.Length is <= 0 or > MaxFileBytes)
        {
            throw new InvalidPhotoException("Размер фото должен быть от 1 байта до 10 МБ.");
        }

        await using var input = file.OpenReadStream();
        using var data = SKData.Create(input);
        using var codec = SKCodec.Create(data)
            ?? throw new InvalidPhotoException("Не удалось прочитать изображение.");
        var info = codec.Info;
        if ((long)info.Width * info.Height > 25_000_000)
        {
            throw new InvalidPhotoException("Разрешение фото должно быть не более 25 мегапикселей.");
        }

        var format = codec.EncodedFormat;
        if (format is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png))
        {
            throw new InvalidPhotoException("Поддерживаются фотографии JPEG и PNG.");
        }

        using var decoded = new SKBitmap(info.Width, info.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        if (codec.GetPixels(decoded.Info, decoded.GetPixels()) != SKCodecResult.Success)
        {
            throw new InvalidPhotoException("Фото повреждено или загружено не полностью.");
        }

        var photo = new Photo
        {
            StorageKey = $"{Guid.NewGuid():N}.{(format == SKEncodedImageFormat.Jpeg ? "jpg" : "png")}",
            ContentType = format == SKEncodedImageFormat.Jpeg ? "image/jpeg" : "image/png",
            Width = info.Width,
            Height = info.Height
        };
        Directory.CreateDirectory(root);
        var path = GetPath(photo);
        try
        {
            input.Position = 0;
            await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            await input.CopyToAsync(output, cancellationToken);
        }
        catch
        {
            File.Delete(path);
            throw;
        }

        return photo;
    }

    public string GetPath(Photo photo) => Path.Combine(root, photo.StorageKey);
}

public sealed class InvalidPhotoException(string message) : Exception(message);
