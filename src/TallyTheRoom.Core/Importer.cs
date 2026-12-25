using System.Globalization;
using System.Net.Mail;
using System.Text;
using ClosedXML.Excel;
using CsvHelper;
using CsvHelper.Configuration;
using Microsoft.EntityFrameworkCore;
using TallyTheRoom.Data;
using TallyTheRoom.Data.Entities;

namespace TallyTheRoom.Core;

public record Sheet(List<string> Headers, List<string[]> Rows);
public record ImportSummary(int Created, int Merged, int Skipped, List<string> SkippedExamples);

public class Importer(AppDbContext db, Scoring scoring, ActivityLog log, Actor actor)
{
    public const int MaxRows = 20_000;

    private static readonly Dictionary<string, string[]> Synonyms = new()
    {
        ["email"] = ["email", "emailaddress", "mail", "delegateemail", "attendeeemail", "workemail"],
        ["firstName"] = ["firstname", "forename", "givenname", "first"],
        ["lastName"] = ["lastname", "surname", "familyname", "last"],
        ["fullName"] = ["name", "fullname", "delegatename", "attendeename", "delegate", "attendee", "contactname"],
        ["phone"] = ["phone", "phonenumber", "telephone", "tel", "mobile", "contactnumber"],
        ["company"] = ["company", "companyname", "organisation", "organization", "employer", "business"],
        ["jobTitle"] = ["jobtitle", "role", "position", "title", "job"],
        ["dietaryNeeds"] = ["dietaryneeds", "dietary", "dietaryrequirements", "diet", "allergies"],
        ["tags"] = ["tags", "tag", "course", "coursename", "workshop", "event", "eventname", "category"],
        ["inHouse"] = ["interestedininhousetraining", "interestedininhouse", "inhouse", "inhouseinterest"],
    };

    public static readonly string[] Fields = [.. Synonyms.Keys];

    private static string Normalise(string header) =>
        new([.. header.ToLowerInvariant().Where(char.IsLetterOrDigit)]);

    /// <summary>Suggested column index for each field found.</summary>
    public static Dictionary<string, int> SuggestMapping(IReadOnlyList<string> headers)
    {
        var normalised = headers.Select(Normalise).ToList();
        var mapping = new Dictionary<string, int>();
        foreach (var (field, names) in Synonyms)
        {
            var index = names.Select(n => normalised.IndexOf(n)).FirstOrDefault(i => i >= 0 && !mapping.ContainsValue(i), -1);
            if (index >= 0) mapping[field] = index;
        }
        return mapping;
    }

    public static Sheet Read(Stream stream, string filename)
    {
        var rows = Path.GetExtension(filename).ToLowerInvariant() switch
        {
            ".xlsx" => ReadExcel(stream),
            ".csv" => ReadCsv(stream),
            _ => throw new AppError("Upload a .csv or .xlsx file.", errorField: "file"),
        };
        rows.RemoveAll(r => r.All(string.IsNullOrWhiteSpace));
        if (rows.Count == 0) throw new AppError("The file is empty.", errorField: "file");
        var headers = rows[0].Select((h, i) => h.Trim() is { Length: > 0 } t ? t : $"Column {i + 1}").ToList();
        rows.RemoveAt(0);
        return new Sheet(headers, rows);
    }

    private static List<string[]> ReadExcel(Stream stream)
    {
        try
        {
            using var book = new XLWorkbook(stream);
            var range = book.Worksheets.First().RangeUsed();
            if (range is null) return [];
            CheckSize(range.RowCount());
            var columns = range.ColumnCount();
            return range.Rows()
                .Select(row => Enumerable.Range(1, columns).Select(c => row.Cell(c).GetFormattedString()).ToArray())
                .ToList();
        }
        catch (Exception e) when (e is not AppError)
        {
            throw new AppError("That Excel file could not be read. Save it as .xlsx and try again.", errorField: "file");
        }
    }

    private static List<string[]> ReadCsv(Stream stream)
    {
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        var bytes = buffer.ToArray();
        string text;
        try { text = new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF'); }
        catch (DecoderFallbackException) { text = Encoding.Latin1.GetString(bytes); } // Excel's older CSV export

        var firstLine = text.Split('\n', 2)[0];
        var delimiter = new[] { ",", ";", "\t" }.MaxBy(d => firstLine.Split(d).Length)!;
        var options = new CsvConfiguration(CultureInfo.InvariantCulture)
        {
            Delimiter = delimiter, HasHeaderRecord = false, BadDataFound = null, MissingFieldFound = null,
        };
        using var parser = new CsvParser(new StringReader(text), options);
        var rows = new List<string[]>();
        while (parser.Read())
        {
            rows.Add(parser.Record!);
            CheckSize(rows.Count);
        }
        var width = rows.Count == 0 ? 0 : rows[0].Length;
        return rows.Select(r => r.Length >= width ? r : [.. r, .. Enumerable.Repeat("", width - r.Length)]).ToList();
    }

    private static void CheckSize(int rows)
    {
        if (rows > MaxRows + 1) throw new AppError($"Import up to {MaxRows:N0} rows at a time.", errorField: "file");
    }

    public async Task<ImportSummary> CommitAsync(
        Sheet sheet, Dictionary<string, int> mapping, string filename, CancellationToken ct = default)
    {
        if (!mapping.ContainsKey("email")) throw new AppError("Choose the column that holds email addresses.", errorField: "email");
        if (mapping.Values.Any(i => i < 0 || i >= sheet.Headers.Count)) throw new AppError("The column mapping is not valid.");

        var contacts = await db.Contacts.ToDictionaryAsync(c => c.Email, ct);
        var added = new HashSet<Guid>();
        var merged = new HashSet<Guid>();
        var skipped = new List<string>();

        for (var i = 0; i < sheet.Rows.Count; i++)
        {
            var row = sheet.Rows[i];
            string Value(string field, int max = 200) =>
                mapping.TryGetValue(field, out var c) && c < row.Length
                    ? row[c].Trim() is var v && v.Length > max ? v[..max] : row[c].Trim()
                    : "";

            var email = Value("email", 300).ToLowerInvariant();
            if (email.Length > 254 || !MailAddress.TryCreate(email, out var parsed) || parsed.Address != email)
            {
                skipped.Add($"Row {i + 2}: {(email.Length == 0 ? "no email address" : $"'{email}' is not an email address")}");
                continue;
            }

            var (first, last) = (Value("firstName"), Value("lastName"));
            if (first.Length == 0 && last.Length == 0 && Value("fullName") is { Length: > 0 } full)
            {
                var parts = full.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                (first, last) = (parts[0], parts.Length > 1 ? parts[1].Trim() : "");
            }
            var tags = Value("tags", 1000).Split([';', ',', '|'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

            if (!contacts.TryGetValue(email, out var contact))
            {
                contact = new Contact { Email = email, UnsubscribeToken = Tokens.New() };
                contacts[email] = contact;
                db.Contacts.Add(contact);
                added.Add(contact.Id);
            }
            else if (!added.Contains(contact.Id))
            {
                merged.Add(contact.Id);
            }

            static string Keep(string current, string incoming) => current.Length > 0 ? current : incoming;
            contact.FirstName = Keep(contact.FirstName, first);
            contact.LastName = Keep(contact.LastName, last);
            contact.Phone = Keep(contact.Phone, Value("phone"));
            contact.Company = Keep(contact.Company, Value("company"));
            contact.JobTitle = Keep(contact.JobTitle, Value("jobTitle"));
            contact.DietaryNeeds = Keep(contact.DietaryNeeds, Value("dietaryNeeds", 500));
            contact.Tags = contact.Tags.Union(tags, StringComparer.OrdinalIgnoreCase).ToArray();
            if (Value("inHouse").ToLowerInvariant() is "yes" or "y" or "true" or "1") contact.InterestedInHouse = true;
            contact.UpdatedAt = DateTimeOffset.UtcNow;
        }

        foreach (var id in added) log.Add("import", $"Imported from {filename}", id);
        foreach (var id in merged) log.Add("import", $"Updated by import of {filename}", id);
        // Rows repeating an email from earlier in the file count as merged.
        var mergedRows = sheet.Rows.Count - skipped.Count - added.Count;
        log.Add("import", $"Imported {filename}: {added.Count} created, {mergedRows} merged, {skipped.Count} skipped");
        db.Imports.Add(new Import
        {
            UserId = actor.UserId ?? Guid.Empty, Filename = filename, MappingJson = Json.Write(mapping),
            CreatedCount = added.Count, MergedCount = mergedRows, SkippedCount = skipped.Count,
        });
        await db.SaveChangesAsync(ct);
        var touched = added.Concat(merged).ToList();
        db.ChangeTracker.Clear();
        foreach (var batch in touched.Chunk(1000)) await scoring.RecalculateAsync(batch, ct);
        return new ImportSummary(added.Count, mergedRows, skipped.Count, skipped.Take(20).ToList());
    }
}
