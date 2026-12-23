using DocumentFormat.OpenXml.Packaging;
using UglyToad.PdfPig;

namespace JobPilot.Api.Parsing;

public static class ResumeTextExtractor
{
    public static List<string> ExtractLines(Stream content, string fileName)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        return ext switch
        {
            ".docx" => FromDocx(content),
            ".pdf" => FromPdf(content),
            ".txt" => new StreamReader(content).ReadToEnd().Split('\n').Select(l => l.TrimEnd('\r')).ToList(),
            _ => throw new NotSupportedException("Only DOCX, PDF and TXT are supported.")
        };
    }

    static List<string> FromDocx(Stream s)
    {
        using var doc = WordprocessingDocument.Open(s, false);
        var body = doc.MainDocumentPart?.Document?.Body ?? throw new InvalidDataException("Empty DOCX.");
        return body.Descendants<DocumentFormat.OpenXml.Wordprocessing.Paragraph>()
            .Select(p => p.InnerText).ToList();
    }

    static List<string> FromPdf(Stream s)
    {
        using var pdf = PdfDocument.Open(s);
        var lines = new List<string>();
        foreach (var page in pdf.GetPages())
            lines.AddRange(page.Text.Split('\n'));
        return lines;
    }
}
