using System.Text.RegularExpressions;
using JobPilot.Api.Domain;

namespace JobPilot.Api.Parsing;

/// Heuristic text -> MasterExperience parser. A new role header always starts a new role,
/// so bullets can never shift across employers. Skills are imported as Unreviewed (user must tag them).
public static partial class ResumeParser
{
    const string Mon = @"(?:Jan(?:uary)?|Feb(?:ruary)?|Mar(?:ch)?|Apr(?:il)?|May|Jun(?:e)?|Jul(?:y)?|Aug(?:ust)?|Sep(?:t(?:ember)?)?|Oct(?:ober)?|Nov(?:ember)?|Dec(?:ember)?)";
    static readonly Regex Date = new($@"(?<d>(?:{Mon}\.?\s+\d{{4}})|(?:\d{{1,2}}/\d{{4}})|(?:\d{{4}}))", RegexOptions.IgnoreCase);
    static readonly Regex Range = new($@"(?<s>(?:{Mon}\.?\s+\d{{4}})|(?:\d{{1,2}}/\d{{4}})|(?:\d{{4}}))\s*(?:-|–|—|to)\s*(?<e>(?:{Mon}\.?\s+\d{{4}})|(?:\d{{1,2}}/\d{{4}})|(?:\d{{4}})|Present|Current|Now)", RegexOptions.IgnoreCase);
    static readonly Regex BulletPrefix = new(@"^\s*(?:[•\-\*▪●◦·]|\d+[.)])\s+");

    enum Section { Header, Experience, Education, Skills, Other }

    public static MasterExperience Parse(IEnumerable<string> rawLines)
    {
        var lines = rawLines.Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        var section = Section.Header;
        string? name = null;
        var roles = new List<Role>();
        var edu = new List<Education>();
        var skills = new List<SkillTag>();
        Role? current = null;
        List<string>? bullets = null;

        void Flush()
        {
            if (current is not null) roles.Add(current with { Bullets = bullets! });
            current = null; bullets = null;
        }

        foreach (var line in lines)
        {
            var sec = Classify(line);
            if (sec is not null) { Flush(); section = sec.Value; continue; }

            switch (section)
            {
                case Section.Header:
                    name ??= line;
                    break;
                case Section.Experience:
                    var m = Range.Match(line);
                    if (m.Success && !BulletPrefix.IsMatch(line))
                    {
                        Flush();
                        var (company, title) = SplitCompanyTitle(line.Remove(m.Index, m.Length));
                        current = new Role(company, title, ParseDate(m.Groups["s"].Value)!.Value, ParseDate(m.Groups["e"].Value), new());
                        bullets = new();
                    }
                    else if (current is not null)
                        bullets!.Add(BulletPrefix.Replace(line, ""));
                    break;
                case Section.Education:
                    var y = Date.Matches(line).Select(x => x.Value).LastOrDefault();
                    var text = y is null ? line : line.Replace(y, "");
                    var parts = Regex.Split(text, @"\s*(?:\||–|—|,)\s*").Where(p => p.Trim().Length > 0).Select(p => p.Trim()).ToList();
                    if (parts.Count > 0)
                        edu.Add(new Education(parts[0], parts.Count > 1 ? string.Join(", ", parts.Skip(1)) : null, y is null ? null : ParseDate(y)?.Year));
                    break;
                case Section.Skills:
                    var items = line.Contains(':') ? line[(line.IndexOf(':') + 1)..] : line;
                    foreach (var s in Regex.Split(items, @"[,;|•]").Select(s => s.Trim()).Where(s => s.Length > 0))
                        if (!skills.Any(k => k.Name.Equals(s, StringComparison.OrdinalIgnoreCase)))
                            skills.Add(new SkillTag(s, SkillStatus.Unreviewed));
                    break;
            }
        }
        Flush();
        return new MasterExperience(name, roles, edu, skills);
    }

    static Section? Classify(string line)
    {
        var l = line.Trim().TrimEnd(':').ToLowerInvariant();
        if (l.Length > 30) return null;
        return l switch
        {
            "experience" or "work experience" or "professional experience" or "employment" or "employment history" or "work history" => Section.Experience,
            "education" or "academic background" => Section.Education,
            "skills" or "technical skills" or "key skills" or "core skills" => Section.Skills,
            "projects" or "certifications" or "summary" or "professional summary" or "profile" or "awards" => Section.Other,
            _ => null
        };
    }

    static (string company, string title) SplitCompanyTitle(string text)
    {
        text = text.Trim().Trim('(', ')', '|', ',', '-', '–', '—', ' ');
        var at = Regex.Match(text, @"^(?<t>.+?)\s+at\s+(?<c>.+)$", RegexOptions.IgnoreCase);
        if (at.Success) return (at.Groups["c"].Value.Trim(), at.Groups["t"].Value.Trim());
        var parts = Regex.Split(text, @"\s*(?:\||–|—|\s-\s|,)\s*").Where(p => p.Trim().Length > 0).Select(p => p.Trim()).ToList();
        return parts.Count switch
        {
            0 => ("", ""),
            1 => (parts[0], ""),
            _ => (parts[0], string.Join(", ", parts.Skip(1)))   // convention: "Company | Title"
        };
    }

    static DateOnly? ParseDate(string s)
    {
        s = s.Trim().TrimEnd('.');
        if (Regex.IsMatch(s, "^(present|current|now)$", RegexOptions.IgnoreCase)) return null;
        var slash = Regex.Match(s, @"^(\d{1,2})/(\d{4})$");
        if (slash.Success) return new DateOnly(int.Parse(slash.Groups[2].Value), int.Parse(slash.Groups[1].Value), 1);
        if (Regex.IsMatch(s, @"^\d{4}$")) return new DateOnly(int.Parse(s), 1, 1);
        var mm = Regex.Match(s, @"^([A-Za-z]{3})[A-Za-z]*\.?\s+(\d{4})$");
        if (mm.Success && DateTime.TryParseExact($"{mm.Groups[1].Value} {mm.Groups[2].Value}", "MMM yyyy",
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var dt))
            return DateOnly.FromDateTime(dt);
        return null;
    }
}
