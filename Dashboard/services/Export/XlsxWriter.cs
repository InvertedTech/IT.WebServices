using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace IT.WebServices.Dashboard.Services.Export
{
    // Minimal, dependency-free .xlsx (Office Open XML) writer: inline strings, numbers, dates,
    // a fixed set of cell styles, column widths, frozen header rows and an auto filter.
    public enum XlsxStyle
    {
        Default = 0,
        Header = 1,
        Integer = 2,        // #,##0
        Currency = 3,       // $#,##0.00
        Percent = 4,        // 0.0%
        DateTime = 5,       // yyyy-mm-dd hh:mm
        Date = 6,           // yyyy-mm-dd
        Title = 7,
        Decimal = 8,        // #,##0.00
        Bold = 9,
        PercentChange = 10, // +0.0%
        Note = 11,
        IntegerChange = 12, // +#,##0
    }

    public readonly struct XlsxCell
    {
        public object Value { get; }
        public XlsxStyle Style { get; }

        private XlsxCell(object value, XlsxStyle style)
        {
            Value = value;
            Style = style;
        }

        public static readonly XlsxCell Blank = new(null, XlsxStyle.Default);

        public static XlsxCell Text(string value, XlsxStyle style = XlsxStyle.Default) => new(value ?? "", style);
        public static XlsxCell Number(double value, XlsxStyle style = XlsxStyle.Default) => new(value, style);
        public static XlsxCell Int(long value) => new((double)value, XlsxStyle.Integer);
        public static XlsxCell Cents(long cents) => new(cents / 100.0, XlsxStyle.Currency);
        public static XlsxCell Ratio(double ratio) => new(ratio, XlsxStyle.Percent);
        public static XlsxCell PercentChange(double percent) => new(percent / 100.0, XlsxStyle.PercentChange);   // 12.5 => +12.5%
        public static XlsxCell RatioChange(double ratioDelta) => new(ratioDelta, XlsxStyle.PercentChange);      // 0.012 => +1.2% (points)
        public static XlsxCell IntChange(long value) => new((double)value, XlsxStyle.IntegerChange);
        public static XlsxCell OnDate(System.DateTime? value) => value.HasValue ? new(value.Value, XlsxStyle.Date) : Blank;
        public static XlsxCell OnDateTime(System.DateTime? value) => value.HasValue ? new(value.Value, XlsxStyle.DateTime) : Blank;

        public static implicit operator XlsxCell(string value) => Text(value);
    }

    public sealed class XlsxSheet
    {
        internal XlsxSheet(string name) => Name = name;

        public string Name { get; }
        public List<XlsxCell[]> Rows { get; } = new();
        public Dictionary<int, double> ColumnWidths { get; } = new();   // 1-based column -> width in characters
        public int FrozenRows { get; set; }
        public int? AutoFilterHeaderRow { get; set; }                   // 1-based row holding the filter headers

        public XlsxSheet AddRow(params XlsxCell[] cells)
        {
            Rows.Add(cells ?? Array.Empty<XlsxCell>());
            return this;
        }

        public XlsxSheet AddBlankRow() => AddRow();

        public XlsxSheet SetWidths(params double[] widths)
        {
            for (var i = 0; i < widths.Length; i++)
                ColumnWidths[i + 1] = widths[i];
            return this;
        }

        // Adds a header row, freezes everything above and including it, and turns on the auto filter
        public XlsxSheet AddHeader(params string[] headers)
        {
            AddRow(headers.Select(h => XlsxCell.Text(h, XlsxStyle.Header)).ToArray());
            FrozenRows = Rows.Count;
            AutoFilterHeaderRow = Rows.Count;
            return this;
        }
    }

    public sealed class XlsxWorkbook
    {
        public const string CONTENT_TYPE = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

        private const string NS_MAIN = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        private const string NS_REL = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        private const string NS_PKG_REL = "http://schemas.openxmlformats.org/package/2006/relationships";

        private readonly List<XlsxSheet> sheets = new();

        public XlsxSheet AddSheet(string name)
        {
            var sheet = new XlsxSheet(UniqueSheetName(name));
            sheets.Add(sheet);
            return sheet;
        }

        public byte[] ToBytes()
        {
            if (sheets.Count == 0)
                AddSheet("Sheet1");

            using var ms = new MemoryStream();
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            {
                Write(zip, "[Content_Types].xml", ContentTypesXml());
                Write(zip, "_rels/.rels",
                    $"<Relationships xmlns=\"{NS_PKG_REL}\">" +
                    $"<Relationship Id=\"rId1\" Type=\"{NS_REL}/officeDocument\" Target=\"xl/workbook.xml\"/>" +
                    "</Relationships>");
                Write(zip, "xl/workbook.xml", WorkbookXml());
                Write(zip, "xl/_rels/workbook.xml.rels", WorkbookRelsXml());
                Write(zip, "xl/styles.xml", StylesXml);
                for (var i = 0; i < sheets.Count; i++)
                    Write(zip, $"xl/worksheets/sheet{i + 1}.xml", SheetXml(sheets[i]));
            }
            return ms.ToArray();
        }

        private static void Write(ZipArchive zip, string path, string xml)
        {
            var entry = zip.CreateEntry(path, CompressionLevel.Optimal);
            using var stream = entry.Open();
            var bytes = new UTF8Encoding(false).GetBytes("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n" + xml);
            stream.Write(bytes, 0, bytes.Length);
        }

        private string ContentTypesXml()
        {
            var sb = new StringBuilder();
            sb.Append("<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">");
            sb.Append("<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>");
            sb.Append("<Default Extension=\"xml\" ContentType=\"application/xml\"/>");
            sb.Append("<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>");
            sb.Append("<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>");
            for (var i = 0; i < sheets.Count; i++)
                sb.Append($"<Override PartName=\"/xl/worksheets/sheet{i + 1}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>");
            sb.Append("</Types>");
            return sb.ToString();
        }

        private string WorkbookXml()
        {
            var sb = new StringBuilder();
            sb.Append($"<workbook xmlns=\"{NS_MAIN}\" xmlns:r=\"{NS_REL}\"><sheets>");
            for (var i = 0; i < sheets.Count; i++)
                sb.Append($"<sheet name=\"{Escape(sheets[i].Name)}\" sheetId=\"{i + 1}\" r:id=\"rId{i + 1}\"/>");
            sb.Append("</sheets>");

            var filters = new StringBuilder();
            for (var i = 0; i < sheets.Count; i++)
            {
                var range = FilterRange(sheets[i]);
                if (range != null)
                {
                    var abs = string.Join(":", range.Split(':').Select(r => "$" + new string(r.TakeWhile(char.IsLetter).ToArray()) + "$" + new string(r.SkipWhile(char.IsLetter).ToArray())));
                    filters.Append($"<definedName name=\"_xlnm._FilterDatabase\" localSheetId=\"{i}\" hidden=\"1\">'{Escape(sheets[i].Name.Replace("'", "''"))}'!{abs}</definedName>");
                }
            }
            if (filters.Length > 0)
                sb.Append("<definedNames>").Append(filters).Append("</definedNames>");

            sb.Append("</workbook>");
            return sb.ToString();
        }

        private string WorkbookRelsXml()
        {
            var sb = new StringBuilder();
            sb.Append($"<Relationships xmlns=\"{NS_PKG_REL}\">");
            for (var i = 0; i < sheets.Count; i++)
                sb.Append($"<Relationship Id=\"rId{i + 1}\" Type=\"{NS_REL}/worksheet\" Target=\"worksheets/sheet{i + 1}.xml\"/>");
            sb.Append($"<Relationship Id=\"rId{sheets.Count + 1}\" Type=\"{NS_REL}/styles\" Target=\"styles.xml\"/>");
            sb.Append("</Relationships>");
            return sb.ToString();
        }

        private static string FilterRange(XlsxSheet sheet)
        {
            if (!sheet.AutoFilterHeaderRow.HasValue)
                return null;

            var headerRow = sheet.AutoFilterHeaderRow.Value;
            if (headerRow < 1 || headerRow > sheet.Rows.Count)
                return null;

            var cols = sheet.Rows[headerRow - 1].Length;
            if (cols == 0)
                return null;

            var lastRow = Math.Max(sheet.Rows.Count, headerRow);
            return $"A{headerRow}:{ColumnName(cols)}{lastRow}";
        }

        private static string SheetXml(XlsxSheet sheet)
        {
            var sb = new StringBuilder();
            sb.Append($"<worksheet xmlns=\"{NS_MAIN}\" xmlns:r=\"{NS_REL}\">");

            sb.Append("<sheetViews><sheetView workbookViewId=\"0\">");
            if (sheet.FrozenRows > 0)
                sb.Append($"<pane ySplit=\"{sheet.FrozenRows}\" topLeftCell=\"A{sheet.FrozenRows + 1}\" activePane=\"bottomLeft\" state=\"frozen\"/>");
            sb.Append("</sheetView></sheetViews>");
            sb.Append("<sheetFormatPr defaultRowHeight=\"15\"/>");

            if (sheet.ColumnWidths.Count > 0)
            {
                sb.Append("<cols>");
                foreach (var kv in sheet.ColumnWidths.OrderBy(k => k.Key))
                    sb.Append($"<col min=\"{kv.Key}\" max=\"{kv.Key}\" width=\"{Num(kv.Value)}\" customWidth=\"1\"/>");
                sb.Append("</cols>");
            }

            sb.Append("<sheetData>");
            for (var r = 0; r < sheet.Rows.Count; r++)
            {
                var row = sheet.Rows[r];
                var rowNum = r + 1;
                sb.Append($"<row r=\"{rowNum}\">");
                for (var c = 0; c < row.Length; c++)
                    AppendCell(sb, row[c], $"{ColumnName(c + 1)}{rowNum}");
                sb.Append("</row>");
            }
            sb.Append("</sheetData>");

            var filter = FilterRange(sheet);
            if (filter != null)
                sb.Append($"<autoFilter ref=\"{filter}\"/>");

            sb.Append("</worksheet>");
            return sb.ToString();
        }

        private static void AppendCell(StringBuilder sb, XlsxCell cell, string reference)
        {
            var style = (int)cell.Style;
            var s = style == 0 ? "" : $" s=\"{style}\"";

            switch (cell.Value)
            {
                case null:
                    if (style != 0)
                        sb.Append($"<c r=\"{reference}\"{s}/>");
                    break;
                case string text:
                    sb.Append($"<c r=\"{reference}\"{s} t=\"inlineStr\"><is><t xml:space=\"preserve\">{Escape(text)}</t></is></c>");
                    break;
                case DateTime date:
                    sb.Append($"<c r=\"{reference}\"{s}><v>{Num(date.ToOADate())}</v></c>");
                    break;
                case double number:
                    if (double.IsNaN(number) || double.IsInfinity(number))
                        sb.Append($"<c r=\"{reference}\"{s}/>");
                    else
                        sb.Append($"<c r=\"{reference}\"{s}><v>{Num(number)}</v></c>");
                    break;
                default:
                    sb.Append($"<c r=\"{reference}\"{s} t=\"inlineStr\"><is><t xml:space=\"preserve\">{Escape(Convert.ToString(cell.Value, CultureInfo.InvariantCulture))}</t></is></c>");
                    break;
            }
        }

        public static string ColumnName(int column)
        {
            var name = "";
            while (column > 0)
            {
                var m = (column - 1) % 26;
                name = (char)('A' + m) + name;
                column = (column - 1) / 26;
            }
            return name;
        }

        private static string Num(double d) => d.ToString("R", CultureInfo.InvariantCulture);

        private static string Escape(string value)
        {
            if (string.IsNullOrEmpty(value))
                return "";

            var sb = new StringBuilder(value.Length);
            foreach (var ch in value)
            {
                switch (ch)
                {
                    case '&': sb.Append("&amp;"); break;
                    case '<': sb.Append("&lt;"); break;
                    case '>': sb.Append("&gt;"); break;
                    case '"': sb.Append("&quot;"); break;
                    default:
                        // Characters XML 1.0 does not allow are dropped
                        if (ch == '\t' || ch == '\n' || ch == '\r' || (ch >= 0x20 && ch != 0xFFFE && ch != 0xFFFF))
                            sb.Append(ch);
                        break;
                }
            }
            if (sb.Length > 32767)
                sb.Length = 32767;   // Excel's cell text limit
            return sb.ToString();
        }

        private string UniqueSheetName(string name)
        {
            var clean = new string((name ?? "Sheet").Select(ch => "[]:*?/\\".IndexOf(ch) >= 0 ? '-' : ch).ToArray()).Trim('\'', ' ');
            if (clean.Length == 0) clean = "Sheet";
            if (clean.Length > 31) clean = clean.Substring(0, 31);

            var candidate = clean;
            for (var n = 2; sheets.Any(s => string.Equals(s.Name, candidate, StringComparison.OrdinalIgnoreCase)); n++)
            {
                var suffix = $" ({n})";
                candidate = (clean.Length + suffix.Length > 31 ? clean.Substring(0, 31 - suffix.Length) : clean) + suffix;
            }
            return candidate;
        }

        private const string StylesXml =
            "<styleSheet xmlns=\"" + NS_MAIN + "\">" +
            "<numFmts count=\"6\">" +
            "<numFmt numFmtId=\"164\" formatCode=\"yyyy-mm-dd hh:mm\"/>" +
            "<numFmt numFmtId=\"165\" formatCode=\"&quot;$&quot;#,##0.00\"/>" +
            "<numFmt numFmtId=\"166\" formatCode=\"0.0%\"/>" +
            "<numFmt numFmtId=\"167\" formatCode=\"+0.0%;-0.0%;0.0%\"/>" +
            "<numFmt numFmtId=\"168\" formatCode=\"yyyy-mm-dd\"/>" +
            "<numFmt numFmtId=\"169\" formatCode=\"+#,##0;-#,##0;0\"/>" +
            "</numFmts>" +
            "<fonts count=\"4\">" +
            "<font><sz val=\"11\"/><name val=\"Calibri\"/><family val=\"2\"/></font>" +
            "<font><b/><sz val=\"11\"/><name val=\"Calibri\"/><family val=\"2\"/></font>" +
            "<font><b/><sz val=\"14\"/><name val=\"Calibri\"/><family val=\"2\"/></font>" +
            "<font><i/><sz val=\"10\"/><color rgb=\"FF666666\"/><name val=\"Calibri\"/><family val=\"2\"/></font>" +
            "</fonts>" +
            "<fills count=\"3\">" +
            "<fill><patternFill patternType=\"none\"/></fill>" +
            "<fill><patternFill patternType=\"gray125\"/></fill>" +
            "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFDCE6F1\"/><bgColor indexed=\"64\"/></patternFill></fill>" +
            "</fills>" +
            "<borders count=\"2\">" +
            "<border><left/><right/><top/><bottom/><diagonal/></border>" +
            "<border><left/><right/><top/><bottom style=\"thin\"><color rgb=\"FF999999\"/></bottom><diagonal/></border>" +
            "</borders>" +
            "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>" +
            "<cellXfs count=\"13\">" +
            "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>" +                                                                                     // 0 Default
            "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"2\" borderId=\"1\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\" wrapText=\"1\"/></xf>" + // 1 Header
            "<xf numFmtId=\"3\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/>" +                                                            // 2 Integer
            "<xf numFmtId=\"165\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/>" +                                                          // 3 Currency
            "<xf numFmtId=\"166\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/>" +                                                          // 4 Percent
            "<xf numFmtId=\"164\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/>" +                                                          // 5 DateTime
            "<xf numFmtId=\"168\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/>" +                                                          // 6 Date
            "<xf numFmtId=\"0\" fontId=\"2\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/>" +                                                                     // 7 Title
            "<xf numFmtId=\"4\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/>" +                                                            // 8 Decimal
            "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/>" +                                                                     // 9 Bold
            "<xf numFmtId=\"167\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/>" +                                                          // 10 PercentChange
            "<xf numFmtId=\"0\" fontId=\"3\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/>" +                                                                     // 11 Note
            "<xf numFmtId=\"169\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/>" +                                                          // 12 IntegerChange
            "</cellXfs>" +
            "<cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles>" +
            "</styleSheet>";
    }
}
