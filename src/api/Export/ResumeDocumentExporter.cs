using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using JobPilot.Api.Domain;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using UglyToad.PdfPig;

namespace JobPilot.Api.Export;

public static class ResumeDocumentExporter
{
    static ResumeDocumentExporter()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public static byte[] RenderDocx(TailoredResume r)
    {
        using var ms = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document, true))
        {
            var main = doc.AddMainDocumentPart();
            main.Document = new DocumentFormat.OpenXml.Wordprocessing.Document(new Body());
            var body = main.Document.Body!;

            void AddHeading(string text, string sizeHalfPts = "28", bool bold = true)
            {
                var p = body.AppendChild(new Paragraph());
                var run = p.AppendChild(new Run());
                var rp = run.AppendChild(new RunProperties(new RunFonts { Ascii = "Calibri", HighAnsi = "Calibri" }, new FontSize { Val = sizeHalfPts }));
                if (bold) rp.AppendChild(new Bold());
                run.AppendChild(new Text(SanitizeText(text)));
            }

            void AddBody(string text, string sizeHalfPts = "21", bool bold = false)
            {
                var p = body.AppendChild(new Paragraph());
                var run = p.AppendChild(new Run());
                var rp = run.AppendChild(new RunProperties(new RunFonts { Ascii = "Calibri", HighAnsi = "Calibri" }, new FontSize { Val = sizeHalfPts }));
                if (bold) rp.AppendChild(new Bold());
                run.AppendChild(new Text(SanitizeText(text)));
            }

            AddHeading(r.FullName, "32", true);
            AddBody(r.Summary, "21");

            if (r.VerifiedSkills.Count > 0)
            {
                AddHeading("SKILLS", "24", true);
                AddBody(string.Join(", ", r.VerifiedSkills), "20");
            }

            if (r.Roles.Count > 0)
            {
                AddHeading("EXPERIENCE", "24", true);
                foreach (var role in r.Roles)
                {
                    var dates = $"{role.StartDate:MMM yyyy} - {(role.EndDate is { } e ? e.ToString("MMM yyyy") : "Present")}";
                    AddBody($"{role.Company} | {role.Title} | {dates}", "21", true);
                    foreach (var b in role.Bullets) AddBody($"- {b}", "20");
                }
            }

            if (r.Education.Count > 0)
            {
                AddHeading("EDUCATION", "24", true);
                foreach (var ed in r.Education)
                {
                    var line = string.Join(" | ", new[] { ed.Institution, ed.Degree, ed.EndYear?.ToString() }.Where(x => !string.IsNullOrWhiteSpace(x)));
                    AddBody(line, "20");
                }
            }

            main.Document.Save();
        }
        return ms.ToArray();
    }

    public static byte[] RenderPdf(TailoredResume r)
    {
        return QuestPDF.Fluent.Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.Letter);
                page.Margin(36);
                page.DefaultTextStyle(x => x.FontFamily("Lato").FontSize(10).FontColor(Colors.Black));

                page.Content().Column(col =>
                {
                    col.Spacing(6);
                    col.Item().Text(SanitizeText(r.FullName)).FontSize(18).Bold();
                    col.Item().Text(SanitizeText(r.Summary)).FontSize(10);

                    if (r.VerifiedSkills.Count > 0)
                    {
                        col.Item().PaddingTop(6).Text("SKILLS").FontSize(11).Bold();
                        col.Item().Text(SanitizeText(string.Join(", ", r.VerifiedSkills)));
                    }

                    if (r.Roles.Count > 0)
                    {
                        col.Item().PaddingTop(6).Text("EXPERIENCE").FontSize(11).Bold();
                        foreach (var role in r.Roles)
                        {
                            var dates = $"{role.StartDate:MMM yyyy} - {(role.EndDate is { } e ? e.ToString("MMM yyyy") : "Present")}";
                            col.Item().PaddingTop(3).Text(SanitizeText($"{role.Company} | {role.Title} | {dates}")).Bold();
                            foreach (var b in role.Bullets)
                                col.Item().PaddingLeft(10).Text(SanitizeText($"- {b}"));
                        }
                    }

                    if (r.Education.Count > 0)
                    {
                        col.Item().PaddingTop(6).Text("EDUCATION").FontSize(11).Bold();
                        foreach (var ed in r.Education)
                        {
                            var line = string.Join(" | ", new[] { ed.Institution, ed.Degree, ed.EndYear?.ToString() }.Where(x => !string.IsNullOrWhiteSpace(x)));
                            col.Item().Text(SanitizeText(line));
                        }
                    }
                });
            });
        }).GeneratePdf();
    }

    public static AtsLintReport LintPdf(byte[] pdfBytes, string expectedName)
    {
        using var ms = new MemoryStream(pdfBytes);
        using var pdf = PdfDocument.Open(ms);
        var warnings = new List<string>();
        var pageCount = pdf.NumberOfPages;
        if (pageCount < 1 || pageCount > 2) warnings.Add($"Page count is {pageCount} (must be 1 or 2).");

        var allText = new List<string>();
        var hasType3 = false;
        foreach (var page in pdf.GetPages())
        {
            allText.AddRange(page.Text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0));
            foreach (var letter in page.Letters)
            {
                if (letter.FontName?.Contains("Type3", StringComparison.OrdinalIgnoreCase) == true)
                    hasType3 = true;
            }
        }

        var top3 = string.Join(" ", allText.Take(3));
        var nameInTop3 = !string.IsNullOrWhiteSpace(expectedName) &&
                         top3.Contains(expectedName.Trim(), StringComparison.OrdinalIgnoreCase);
        if (!nameInTop3) warnings.Add("Candidate name not found in top 3 extracted lines.");

        var fullText = string.Join("\n", allText);
        var zeroDashGlitches = !fullText.Contains('\u2014') && !fullText.Contains('\u2013') && !fullText.Contains('\uFFFD');
        if (!zeroDashGlitches) warnings.Add("Em/en-dash or replacement character detected.");
        if (hasType3) warnings.Add("Type 3 font detected.");

        return new AtsLintReport(
            warnings.Count == 0,
            nameInTop3,
            !hasType3,
            zeroDashGlitches,
            pageCount,
            warnings);
    }

    /// Replace em-dash / en-dash with ASCII hyphen to prevent ATS encoding glitches.
    static string SanitizeText(string s) => s.Replace('\u2014', '-').Replace('\u2013', '-');
}
