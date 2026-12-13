using System.Text;
using FMS.Models;

namespace FMS.Services;

public static class ProjectContractPdf
{
    public static byte[] Generate(ProjectContract contract)
    {
        var lines = BuildLines(contract);
        const int linesPerPage = 48;
        var pages = lines.Chunk(linesPerPage).ToArray();
        if (pages.Length == 0)
            pages = [[]];

        var objects = new List<byte[]>();
        objects.Add(Ascii("<< /Type /Catalog /Pages 2 0 R >>"));
        objects.Add([]);
        objects.Add(Ascii("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"));
        objects.Add(Ascii("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>"));

        var pageIds = new List<int>();
        for (var index = 0; index < pages.Length; index++)
        {
            var pageId = objects.Count + 1;
            var contentId = pageId + 1;
            pageIds.Add(pageId);
            objects.Add(Ascii(
                $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> /Contents {contentId} 0 R >>"));

            var content = BuildPage(pages[index], contract, index + 1, pages.Length);
            var contentBytes = Ascii(content);
            using var streamObject = new MemoryStream();
            streamObject.Write(Ascii($"<< /Length {contentBytes.Length} >>\nstream\n"));
            streamObject.Write(contentBytes);
            streamObject.Write(Ascii("\nendstream"));
            objects.Add(streamObject.ToArray());
        }

        objects[1] = Ascii(
            $"<< /Type /Pages /Kids [{string.Join(" ", pageIds.Select(id => $"{id} 0 R"))}] /Count {pageIds.Count} >>");

        using var output = new MemoryStream();
        output.Write(Ascii("%PDF-1.4\n"));
        var offsets = new List<long> { 0 };
        for (var index = 0; index < objects.Count; index++)
        {
            offsets.Add(output.Position);
            output.Write(Ascii($"{index + 1} 0 obj\n"));
            output.Write(objects[index]);
            output.Write(Ascii("\nendobj\n"));
        }

        var xrefOffset = output.Position;
        output.Write(Ascii($"xref\n0 {objects.Count + 1}\n"));
        output.Write(Ascii("0000000000 65535 f \n"));
        foreach (var offset in offsets.Skip(1))
            output.Write(Ascii($"{offset:0000000000} 00000 n \n"));
        output.Write(Ascii(
            $"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xrefOffset}\n%%EOF"));
        return output.ToArray();
    }

    private static List<PdfLine> BuildLines(ProjectContract contract)
    {
        var lines = new List<PdfLine>
        {
            new("PROJECT CONTRACT", true),
            new($"Contract ID: FMS-{contract.ProjectContractId:000000}"),
            new($"Version: {contract.Version}"),
            new("")
        };

        AddSection(lines, "1. Project details",
            $"Project ID: {contract.JobRequestId}",
            $"Accepted proposal ID: {contract.JobProposalId}",
            $"Project title: {contract.ProjectTitle}",
            $"Project description: {contract.ProjectDescription}",
            $"Scope of work: {contract.ScopeOfWork}",
            $"Expected deliverables: {contract.ExpectedDeliverables}",
            $"Project requirements: {contract.Requirements}",
            $"Freelancer proposal: {contract.FreelancerProposal}");
        AddSection(lines, "2. Parties",
            $"Client: {contract.ClientFullName} ({contract.ClientEmail}), account ID {contract.ClientId}",
            $"Freelancer: {contract.FreelancerFullName} ({contract.FreelancerEmail}), account ID {contract.FreelancerId}");
        AddSection(lines, "3. Payment",
            $"Total agreed project price: RM {contract.AgreedAmount:N2}",
            $"Payment method: {contract.PaymentMethod}",
            $"Payment terms: {contract.PaymentTerms}",
            $"Payment schedule: {contract.PaymentSchedule}");
        AddSection(lines, "4. Dates",
            $"Project start date: {FormatDate(contract.StartDateUtc)}",
            $"Expected completion date: {FormatDate(contract.ExpectedCompletionDateUtc)}",
            $"Agreed delivery deadline: {FormatDate(contract.DeadlineUtc)}");
        AddSection(lines, "5. Client responsibilities", contract.ClientResponsibilities);
        AddSection(lines, "6. Freelancer responsibilities", contract.FreelancerResponsibilities);
        AddSection(lines, "7. Terms and conditions", contract.TermsAndConditions);
        if (!string.IsNullOrWhiteSpace(contract.Addendum))
            AddSection(lines, $"8. Version {contract.Version} addendum", contract.Addendum);

        AddSection(lines, "Acceptance record",
            $"Client acceptance status: {(contract.ClientAcceptedAtUtc.HasValue ? "Accepted" : "Not accepted")}",
            $"Client accepted at: {FormatDate(contract.ClientAcceptedAtUtc)}",
            $"Freelancer acceptance status: {(contract.FreelancerAcceptedAtUtc.HasValue ? "Accepted" : "Not accepted")}",
            $"Freelancer accepted at: {FormatDate(contract.FreelancerAcceptedAtUtc)}");
        AddSection(lines, "Record details", $"Contract created: {FormatDate(contract.CreatedAtUtc)}");
        return lines;
    }

    private static void AddSection(List<PdfLine> lines, string heading, params string[] values)
    {
        lines.Add(new PdfLine(heading, true));
        foreach (var value in values)
        {
            foreach (var sourceLine in value.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                var normalized = ToPdfText(sourceLine);
                if (normalized.Length == 0)
                {
                    lines.Add(new PdfLine(""));
                    continue;
                }

                foreach (var wrapped in Wrap(normalized, 92))
                    lines.Add(new PdfLine(wrapped));
            }
        }
        lines.Add(new PdfLine(""));
    }

    private static string BuildPage(PdfLine[] lines, ProjectContract contract, int pageNumber, int pageCount)
    {
        var content = new StringBuilder();
        content.AppendLine("BT /F2 18 Tf 48 752 Td (FMS | PROJECT CONTRACT) Tj ET");
        var y = 720;
        foreach (var line in lines)
        {
            if (line.IsHeading)
            {
                y -= 3;
                content.AppendLine($"BT /F2 11 Tf 48 {y} Td ({Escape(line.Text)}) Tj ET");
            }
            else if (line.Text.Length > 0)
            {
                content.AppendLine($"BT /F1 9 Tf 48 {y} Td ({Escape(line.Text)}) Tj ET");
            }
            y -= 13;
        }

        content.AppendLine($"BT /F1 8 Tf 48 34 Td (FMS-{contract.ProjectContractId:000000} | Version {contract.Version} | Page {pageNumber} of {pageCount}) Tj ET");
        return content.ToString();
    }

    private static IEnumerable<string> Wrap(string text, int width)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var line = new StringBuilder();
        foreach (var word in words)
        {
            if (word.Length > width)
            {
                if (line.Length > 0)
                {
                    yield return line.ToString();
                    line.Clear();
                }

                for (var index = 0; index < word.Length; index += width)
                    yield return word.Substring(index, Math.Min(width, word.Length - index));
                continue;
            }

            if (line.Length > 0 && line.Length + word.Length + 1 > width)
            {
                yield return line.ToString();
                line.Clear();
            }

            if (line.Length > 0)
                line.Append(' ');
            line.Append(word);
        }

        if (line.Length > 0)
            yield return line.ToString();
    }

    private static string FormatDate(DateTime value) => value.ToUniversalTime().ToString("yyyy-MM-dd HH:mm 'UTC'");
    private static string FormatDate(DateTime? value) => value.HasValue ? FormatDate(value.Value) : "Not recorded";

    private static string ToPdfText(string value)
    {
        var normalized = value
            .Replace('\u2018', '\'')
            .Replace('\u2019', '\'')
            .Replace('\u201c', '"')
            .Replace('\u201d', '"')
            .Replace('\u2013', '-')
            .Replace('\u2014', '-')
            .Replace('\u2022', '-')
            .Replace("\u20ac", "EUR");
        return new string(normalized.Select(character =>
            character is >= ' ' and <= '~' or >= '\u00a0' and <= '\u00ff' ? character : '?').ToArray());
    }

    private static string Escape(string value) =>
        value.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");

    private static byte[] Ascii(string value) => Encoding.Latin1.GetBytes(value);

    private readonly record struct PdfLine(string Text, bool IsHeading = false);
}
