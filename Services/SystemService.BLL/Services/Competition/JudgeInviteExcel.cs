using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using ClosedXML.Excel;

namespace SystemService.BLL.Services.Competition
{
    /// <summary>
    /// The judge list as an Excel file: two columns, full name and email. The template has a header row
    /// ("Họ tên", "Email"); a file without a recognisable header is read as column A = name, column B = email.
    /// </summary>
    public static class JudgeInviteExcel
    {
        public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
        public const string TemplateFileName = "mau-moi-giam-khao.xlsx";
        /// <summary>A list of 50 names is a few KB: anything bigger is not a judge list.</summary>
        public const long MaxBytes = 1024 * 1024;
        /// <summary>Unpacked size cap: an .xlsx is a zip, and a small zip can unpack to gigabytes.</summary>
        public const long MaxUnpackedBytes = 20L * 1024 * 1024;

        public sealed record Row(int RowNumber, string? FullName, string? Email);

        public sealed record ParseResult(List<Row> Rows, string? Error);

        public static byte[] BuildTemplate()
        {
            using var workbook = new XLWorkbook();
            var sheet = workbook.Worksheets.Add("Giam khao");
            sheet.Cell(1, 1).Value = "Họ tên";
            sheet.Cell(1, 2).Value = "Email";
            sheet.Cell(2, 1).Value = "Nguyễn Văn A";
            sheet.Cell(2, 2).Value = "nguyenvana@example.com";
            sheet.Cell(3, 1).Value = "Trần Thị B";
            sheet.Cell(3, 2).Value = "tranthib@example.com";

            var header = sheet.Range(1, 1, 1, 2);
            header.Style.Font.Bold = true;
            header.Style.Fill.BackgroundColor = XLColor.FromHtml("#F2F2F7");
            sheet.Column(1).Width = 32;
            sheet.Column(2).Width = 38;
            sheet.Column(2).Style.NumberFormat.Format = "@"; // emails stay text
            sheet.SheetView.FreezeRows(1);

            using var stream = new MemoryStream();
            workbook.SaveAs(stream);
            return stream.ToArray();
        }

        /// <summary>Reads the first sheet. Empty rows are skipped; more than maxRows filled rows is an error.</summary>
        public static ParseResult Parse(Stream file, int maxRows)
        {
            const string notExcel = "File không phải Excel .xlsx hợp lệ. Hãy dùng file mẫu.";
            try
            {
                long unpacked = 0;
                using (var zip = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: true))
                    foreach (var entry in zip.Entries) unpacked += entry.Length;
                if (unpacked > MaxUnpackedBytes)
                    return new ParseResult(new List<Row>(), "File Excel quá lớn. Hãy dùng file mẫu, mỗi file tối đa 50 giám khảo.");
                file.Position = 0;
            }
            catch (Exception)
            {
                return new ParseResult(new List<Row>(), notExcel);
            }

            XLWorkbook workbook;
            try
            {
                workbook = new XLWorkbook(file);
            }
            catch (Exception)
            {
                return new ParseResult(new List<Row>(), notExcel);
            }

            using (workbook)
            {
                var sheet = workbook.Worksheets.FirstOrDefault();
                var used = sheet?.RangeUsed();
                if (sheet == null || used == null)
                    return new ParseResult(new List<Row>(), "File Excel không có dữ liệu.");

                int firstRow = used.FirstRow().RowNumber(), lastRow = used.LastRow().RowNumber();
                int firstCol = used.FirstColumn().ColumnNumber(), lastCol = used.LastColumn().ColumnNumber();

                // Header: the first row with an "email" column; its "name" column is the one titled tên / name / họ
                int nameCol = 1, emailCol = 2, dataStart = firstRow;
                for (int r = firstRow; r <= Math.Min(firstRow + 4, lastRow); r++)
                {
                    int? e = null, n = null;
                    for (int c = firstCol; c <= lastCol; c++)
                    {
                        var words = Words(sheet.Cell(r, c).GetFormattedString());
                        if (e == null && (words.Contains("email") || words.Contains("mail"))) e = c;
                        else if (n == null && (words.Contains("ten") || words.Contains("name") || words.SequenceEqual(new[] { "ho" }))) n = c;
                    }
                    if (e != null)
                    {
                        emailCol = e.Value;
                        nameCol = n ?? (e.Value == firstCol ? e.Value + 1 : firstCol);
                        dataStart = r + 1;
                        break;
                    }
                }

                var rows = new List<Row>();
                for (int r = dataStart; r <= lastRow; r++)
                {
                    var name = Clean(sheet.Cell(r, nameCol).GetFormattedString());
                    var email = Clean(sheet.Cell(r, emailCol).GetFormattedString());
                    if (name == null && email == null) continue;
                    if (rows.Count == maxRows)
                        return new ParseResult(new List<Row>(), $"Mỗi file tối đa {maxRows} giám khảo. Hãy chia thành nhiều file.");
                    rows.Add(new Row(r, name, email?.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) == true ? email[7..] : email));
                }

                return rows.Count == 0
                    ? new ParseResult(rows, "File Excel không có dòng giám khảo nào (cột Họ tên và cột Email).")
                    : new ParseResult(rows, null);
            }
        }

        private static string? Clean(string? value)
        {
            var v = value?.Trim();
            return string.IsNullOrEmpty(v) ? null : v;
        }

        /// <summary>The words of a column title, lower case without Vietnamese marks: "Họ và Tên" -> [ho, va, ten].</summary>
        private static string[] Words(string? value)
            => Normalize(value).Split(new[] { ' ', '-', '_', '/', '.', ',', '(', ')', ':' }, StringSplitOptions.RemoveEmptyEntries);

        private static string Normalize(string? value)
        {
            var decomposed = (value ?? string.Empty).Trim().ToLowerInvariant().Replace('đ', 'd').Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder(decomposed.Length);
            foreach (var ch in decomposed)
                if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(ch);
            return sb.ToString();
        }
    }
}
