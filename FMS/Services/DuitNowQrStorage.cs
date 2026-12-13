using System.Security.Cryptography;

namespace FMS.Services;

/// <summary>Stores the administrator's public-to-customers DuitNow QR outside wwwroot.</summary>
public sealed class DuitNowQrStorage(IWebHostEnvironment environment)
{
    private static readonly string[] AllowedExtensions = [".png", ".jpg", ".jpeg", ".webp"];

    private string DirectoryPath => Path.Combine(environment.ContentRootPath, "App_Data", "DuitNowQr");

    private string? CurrentPath => Directory.Exists(DirectoryPath)
        ? Directory.GetFiles(DirectoryPath, "merchant-qr.*").FirstOrDefault()
        : null;

    public bool Exists => CurrentPath is not null;

    public string ContentType => Path.GetExtension(CurrentPath ?? "").ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => "image/jpeg",
        ".webp" => "image/webp",
        _ => "image/png"
    };

    public Stream OpenRead()
    {
        var path = CurrentPath ?? throw new FileNotFoundException("The FMS DuitNow QR has not been uploaded.");
        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
    }

    public async Task SaveAsync(IFormFile upload, CancellationToken token)
    {
        if (upload.Length <= 0 || upload.Length > 4 * 1024 * 1024)
            throw new InvalidDataException("Upload a QR image no larger than 4 MB.");

        var extension = Path.GetExtension(Path.GetFileName(upload.FileName)).ToLowerInvariant();
        if (!AllowedExtensions.Contains(extension))
            throw new InvalidDataException("The DuitNow QR must be a PNG, JPG or WebP image.");

        await using var input = upload.OpenReadStream();
        var header = new byte[12];
        var read = await input.ReadAsync(header.AsMemory(0, header.Length), token);
        if (!IsMatchingImage(header.AsSpan(0, read), extension))
            throw new InvalidDataException("The uploaded file does not appear to be a valid image.");

        Directory.CreateDirectory(DirectoryPath);
        var destination = Path.Combine(DirectoryPath, "merchant-qr" + extension);
        var temporary = Path.Combine(DirectoryPath, "upload-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(12)) + extension);
        try
        {
            input.Position = 0;
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await input.CopyToAsync(output, token);

            foreach (var oldFile in Directory.GetFiles(DirectoryPath, "merchant-qr.*"))
                if (!string.Equals(oldFile, destination, StringComparison.OrdinalIgnoreCase)) File.Delete(oldFile);

            File.Move(temporary, destination, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    public void Delete()
    {
        if (!Directory.Exists(DirectoryPath)) return;
        foreach (var path in Directory.GetFiles(DirectoryPath, "merchant-qr.*")) File.Delete(path);
    }

    private static bool IsMatchingImage(ReadOnlySpan<byte> bytes, string extension) => extension switch
    {
        ".png" => bytes.Length >= 8 && bytes[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }),
        ".jpg" or ".jpeg" => bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF,
        ".webp" => bytes.Length >= 12 && bytes[..4].SequenceEqual("RIFF"u8) && bytes.Slice(8, 4).SequenceEqual("WEBP"u8),
        _ => false
    };
}
