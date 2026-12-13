using System.IO.Compression;
using System.Security.Cryptography;
using FMS.Models;

namespace FMS.Services;

/// <summary>
/// Stores private uploads outside wwwroot. Every write validates the extension,
/// size, file name and file signature; client-provided MIME types are never trusted.
/// </summary>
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
            [".gif"] = "image/gif",
            [".docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            [".zip"] = "application/zip",
            [".mp4"] = "video/mp4"
        };

    public async Task ValidateAsync(
        IFormFile upload,
        long maxBytes,
        CancellationToken token,
        IReadOnlyCollection<string>? allowedExtensions = null)
    {
        if (upload is null)
            throw new InvalidDataException("Choose a file to upload.");
        if (maxBytes <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxBytes));
        if (upload.Length <= 0 || upload.Length > maxBytes)
            throw new InvalidDataException($"Choose a file larger than 0 bytes and no larger than {maxBytes / 1024 / 1024} MB.");

        var originalFileName = Path.GetFileName((upload.FileName ?? string.Empty).Replace('\\', '/'));
        if (string.IsNullOrWhiteSpace(originalFileName)
            || originalFileName.Length > 255
            || originalFileName.Any(char.IsControl))
            throw new InvalidDataException("The file name is invalid or too long.");

        var extension = Path.GetExtension(originalFileName).ToLowerInvariant();
        if (!ContentTypes.ContainsKey(extension))
            throw new InvalidDataException("Supported file types are PDF, JPG, PNG, WebP, GIF, DOCX, ZIP, and MP4.");
        if (allowedExtensions is not null
            && !allowedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
            throw new InvalidDataException($"This upload only accepts: {string.Join(", ", allowedExtensions)}.");

        if (!await HasMatchingSignatureAsync(upload, extension, token))
            throw new InvalidDataException("The file content does not match its file extension or is damaged. Choose a valid file and try again.");
    }

    public async Task<PrivateFile> SaveAsync(IFormFile upload, int ownerUserId, long maxBytes, CancellationToken token)
    {
        await ValidateAsync(upload, maxBytes, token);

        var extension = Path.GetExtension(Path.GetFileName(upload.FileName)).ToLowerInvariant();
        var contentType = ContentTypes[extension];
        var originalFileName = Path.GetFileName((upload.FileName ?? string.Empty).Replace('\\', '/'));
        var storageName = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        var directory = Path.Combine(environment.ContentRootPath, "App_Data", "PrivateFiles");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, storageName);
        try
        {
            await using var destination = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            await upload.CopyToAsync(destination, token);
        }
        catch
        {
            if (File.Exists(path)) File.Delete(path);
            throw;
        }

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

    private static async Task<bool> HasMatchingSignatureAsync(IFormFile upload, string extension, CancellationToken token)
    {
        await using var input = upload.OpenReadStream();
        var header = new byte[16];
        var read = await input.ReadAsync(header.AsMemory(0, header.Length), token);
        var matches = extension switch
        {
            ".pdf" => read >= 5 && header.AsSpan(0, 5).SequenceEqual("%PDF-"u8),
            ".jpg" or ".jpeg" => read >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF,
            ".png" => read >= 8 && header.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }),
            ".webp" => read >= 12 && header.AsSpan(0, 4).SequenceEqual("RIFF"u8) && header.AsSpan(8, 4).SequenceEqual("WEBP"u8),
            ".gif" => read >= 6 && (header.AsSpan(0, 6).SequenceEqual("GIF87a"u8) || header.AsSpan(0, 6).SequenceEqual("GIF89a"u8)),
            ".docx" or ".zip" => read >= 4 && header[0] == 0x50 && header[1] == 0x4B
                && ((header[2] == 0x03 && header[3] == 0x04)
                    || (header[2] == 0x05 && header[3] == 0x06)
                    || (header[2] == 0x07 && header[3] == 0x08)),
            ".mp4" => read >= 12 && header.AsSpan(4, 4).SequenceEqual("ftyp"u8),
            _ => false
        };
        if (!matches) return false;

        // Validate ZIP structure and ensure a .docx is actually a Word document.
        if (extension is ".docx" or ".zip")
        {
            try
            {
                await using var source = upload.OpenReadStream();
                await using var archiveBuffer = new MemoryStream();
                await source.CopyToAsync(archiveBuffer, token);
                archiveBuffer.Position = 0;
                using var archive = new ZipArchive(archiveBuffer, ZipArchiveMode.Read, leaveOpen: false);
                if (extension == ".docx")
                {
                    return archive.GetEntry("[Content_Types].xml") is not null
                        && archive.GetEntry("word/document.xml") is not null;
                }
                _ = archive.Entries.Count;
                return true;
            }
            catch (InvalidDataException) { return false; }
            catch (IOException) { return false; }
            catch (ArgumentException) { return false; }
            catch (NotSupportedException) { return false; }
        }

        return true;
    }

    public Stream OpenRead(PrivateFile file) => OpenStored(file.StorageName);

    /// <summary>Opens an application-private upload by its opaque, random storage key.</summary>
    public Stream OpenStored(string storageName)
    {
        if (string.IsNullOrWhiteSpace(storageName) || storageName.Length != 64
            || storageName.Any(character => !Uri.IsHexDigit(character)))
            throw new FileNotFoundException("The requested private file was not found.");

        var path = Path.Combine(environment.ContentRootPath, "App_Data", "PrivateFiles", storageName);
        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
    }

    // Remove an upload that has not yet been committed to the database or is being replaced.
    public void DeleteStoredFile(PrivateFile file) => DeleteStored(file.StorageName);

    public void DeleteStored(string storageName)
    {
        if (string.IsNullOrWhiteSpace(storageName) || storageName.Length != 64
            || storageName.Any(character => !Uri.IsHexDigit(character))) return;
        var path = Path.Combine(environment.ContentRootPath, "App_Data", "PrivateFiles", storageName);
        if (File.Exists(path)) File.Delete(path);
    }
}
