using System.Globalization;
using System.Text;

namespace FMS.Services;

/// <summary>Creates a small dependency-free PDF summary from public freelancer profile fields.</summary>
public static class CvPdfGenerator
{
    public static byte[] Generate(IEnumerable<string> sourceLines)
    {
        var lines = sourceLines.SelectMany(Wrap).Take(48).ToList();
        if (lines.Count == 0) lines.Add("Freelancer profile");

        var content = new StringBuilder();
        content.AppendLine("BT");
        content.AppendLine("/F1 10 Tf");
        content.AppendLine("50 790 Td");
        foreach (var line in lines)
        {
            var clean = ToPdfText(line);
            content.Append('(').Append(clean).AppendLine(") Tj");
            content.AppendLine("0 -15 Td");
        }
        content.AppendLine("ET");
        var stream = Encoding.ASCII.GetBytes(content.ToString());
        var objects = new List<byte[]>
        {
            Encoding.ASCII.GetBytes("1 0 obj<< /Type /Catalog /Pages 2 0 R >>endobj\n"),
            Encoding.ASCII.GetBytes("2 0 obj<< /Type /Pages /Kids [3 0 R] /Count 1 >>endobj\n"),
            Encoding.ASCII.GetBytes("3 0 obj<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>endobj\n"),
            Encoding.ASCII.GetBytes("4 0 obj<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>endobj\n"),
            Join(Encoding.ASCII.GetBytes($"5 0 obj<< /Length {stream.Length} >>stream\n"), stream, Encoding.ASCII.GetBytes("endstream endobj\n"))
        };

        using var output = new MemoryStream();
        Write(output, "%PDF-1.4\n%âãÏÓ\n"u8.ToArray());
        var offsets = new List<long> { 0 };
        foreach (var item in objects)
        {
            offsets.Add(output.Position);
            Write(output, item);
        }
        var xrefOffset = output.Position;
        Write(output, Encoding.ASCII.GetBytes($"xref\n0 {offsets.Count}\n0000000000 65535 f \n"));
        foreach (var offset in offsets.Skip(1))
            Write(output, Encoding.ASCII.GetBytes($"{offset:0000000000} 00000 n \n"));
        Write(output, Encoding.ASCII.GetBytes($"trailer<< /Size {offsets.Count} /Root 1 0 R >>\nstartxref\n{xrefOffset}\n%%EOF"));
        return output.ToArray();
    }

    private static IEnumerable<string> Wrap(string? value)
    {
        var text = (value ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (text.Length == 0) yield return " ";
        while (text.Length > 0)
        {
            var length = Math.Min(90, text.Length);
            if (length < text.Length)
            {
                var breakAt = text.LastIndexOf(' ', length - 1, length);
                if (breakAt > 30) length = breakAt;
            }
            yield return text[..length];
            text = text[length..].TrimStart();
        }
    }

    private static string ToPdfText(string value)
    {
        var normalized = value.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder();
        foreach (var character in normalized)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(character);
            if (category == UnicodeCategory.NonSpacingMark) continue;
            var safe = character is >= ' ' and <= '~' ? character : '?';
            if (safe is '(' or ')' or '\\') builder.Append('\\');
            builder.Append(safe);
        }
        return builder.ToString();
    }

    private static byte[] Join(params byte[][] chunks)
    {
        using var stream = new MemoryStream();
        foreach (var chunk in chunks) Write(stream, chunk);
        return stream.ToArray();
    }

    private static void Write(Stream stream, byte[] bytes) => stream.Write(bytes, 0, bytes.Length);
}
