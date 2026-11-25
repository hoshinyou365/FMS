using System.Security.Cryptography;
using FMS.Models;

namespace FMS.Services;

public sealed class PrivateFileStorage(IWebHostEnvironment environment)
{
    private static readonly IReadOnlyDictionary<string, string> ContentTypes =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [".pdf"] = "application/pdf",
            [".jpg"] = "image/jpeg",
            [".jpeg"] = "image/jpeg",
            [".png"] = "image/png",
            [".webp"] = "image/webp",
            [".docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            [".zip"] = "application/zip",
            [".mp4"] = "video/mp4"
        };

    public async Task<PrivateFile> SaveAsync(IFormFile upload, int ownerUserId, long maxBytes, CancellationToken token)
    {
        if (upload.Length <= 0 || upload.Length > maxBytes)
            throw new InvalidDataException($"Choose a file no larger than {maxBytes / 1024 / 1024} MB.");

        var extension = Path.GetExtension(Path.GetFileName(upload.FileName));
        if (!ContentTypes.TryGetValue(extension, out var contentType))
            throw new InvalidDataException("Supported file types are PDF, JPG, PNG, WebP, DOCX, ZIP, and MP4.");
        var originalFileName = Path.GetFileName(upload.FileName);
        if (string.IsNullOrWhiteSpace(originalFileName) || originalFileName.Length > 255 || originalFileName.Any(char.IsControl))
            throw new InvalidDataException("The file name is invalid or too long.");

        var storageName = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        var directory = Path.Combine(environment.ContentRootPath, "App_Data", "PrivateFiles");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, storageName);
        await using (var destination = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            await upload.CopyToAsync(destination, token);

        return new PrivateFile
        {
            OwnerUserId = ownerUserId,
            StorageName = storageName,
            OriginalFileName = originalFileName,
            ContentType = contentType,
            Length = upload.Length,
            UploadedAtUtc = DateTime.UtcNow
        };
    }

    public Stream OpenRead(PrivateFile file)
    {
        var path = Path.Combine(environment.ContentRootPath, "App_Data", "PrivateFiles", file.StorageName);
        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
    }
}
