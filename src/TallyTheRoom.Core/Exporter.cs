using System.Globalization;
using System.Text;
using ClosedXML.Excel;
using CsvHelper;

namespace TallyTheRoom.Core;

public static class Exporter
{
    /// <summary>Cells may be string, int, decimal, bool, DateTime (UK local) or null.</summary>
    public static byte[] Csv(IReadOnlyList<string> headers, IEnumerable<object?[]> rows)
    {
        using var buffer = new MemoryStream();
        using (var writer = new StreamWriter(buffer, new UTF8Encoding(true)))
        using (var csv = new CsvWriter(writer, CultureInfo.InvariantCulture))
        {
            foreach (var header in headers) csv.WriteField(Safe(header));
            csv.NextRecord();
            foreach (var row in rows)
            {
                foreach (var cell in row)
                    csv.WriteField(cell switch
                    {
                        DateTime d => d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                        bool b => b ? "Yes" : "No",
                        string s => Safe(s),
                        null => "",
                        _ => Convert.ToString(cell, CultureInfo.InvariantCulture),
                    });
                csv.NextRecord();
            }
        }
        return buffer.ToArray();
    }

    /// <summary>Stops attendee-supplied text being run as a formula when the CSV is opened.</summary>
    private static string Safe(string s) =>
        s.Length > 0 && "=+-@\t\r".Contains(s[0]) && !IsPhone(s) ? "'" + s : s;

    private static bool IsPhone(string s) => s[0] == '+' && s.Skip(1).All(c => char.IsDigit(c) || c is ' ' or '(' or ')');

    public static byte[] Xlsx(IReadOnlyList<string> headers, IEnumerable<object?[]> rows)
    {
        using var book = new XLWorkbook();
        var sheet = book.AddWorksheet("Export");
        for (var c = 0; c < headers.Count; c++) sheet.Cell(1, c + 1).SetValue(headers[c]);
        sheet.Row(1).Style.Font.Bold = true;
        var r = 2;
        foreach (var row in rows)
        {
            for (var c = 0; c < row.Length; c++)
            {
                var cell = sheet.Cell(r, c + 1);
                switch (row[c])
                {
                    case DateTime d:
                        cell.Value = d;
                        cell.Style.DateFormat.Format = "dd/mm/yyyy";
                        break;
                    case int i: cell.Value = i; break;
                    case decimal m: cell.Value = m; break;
                    case bool b: cell.Value = b ? "Yes" : "No"; break;
                    case string s: cell.SetValue(s); break; // stored as text, never as a formula
                }
            }
            r++;
        }
        for (var c = 1; c <= headers.Count; c++) sheet.Column(c).Width = 18;
        using var buffer = new MemoryStream();
        book.SaveAs(buffer);
        return buffer.ToArray();
    }
}
