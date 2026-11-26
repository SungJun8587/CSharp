// XlsxRows.cs : .xlsx 안의 표 시트에서 한 존(ZoneId)의 행만 바꿔 쓴다. 외부 패키지 없이 zip + XML 로 직접 고친다.
// 기획 원본이 xlsx 이므로(XlsxConverter 가 xlsx -> json 을 만든다) 맵 내보내기는 json 이 아니라 xlsx 를 고쳐야 다시 변환해도 사라지지 않는다.
// 고치는 시트만 다시 쓰고 다른 부분(다른 시트, 스타일, 열 너비 …)은 바이트 그대로 둔다. 시트 안에서는
//   - 머리글 행과 '#' 설명 행을 포함해 이 존이 아닌 행은 값, 스타일, 순서를 그대로 두고,
//   - 새 행은 이 존의 첫 옛 행 자리(없으면 맨 끝)에 넣고, 새 셀은 같은 열의 기존 데이터 셀 스타일을 따른다.
// 병합 셀, 표(테이블), 조건부 서식 같은 행 위치에 묶인 기능이 있는 시트는 망가뜨릴 수 있으므로 고치지 않고 거절한다.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Game.MapCore;

/// <summary>고칠 시트 하나: 이름, 열 수(머리글 열 수와 같아야 한다), 새 행(double / string 값).</summary>
public sealed class SheetEdit
{
    public string Sheet = "";
    public int Columns;
    public List<object[]> Rows = new List<object[]>();
}

public static class XlsxRows
{
    private static readonly XNamespace M = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PkgRel = "http://schemas.openxmlformats.org/package/2006/relationships";

    private static Dictionary<string, byte[]> ReadParts(string path)
    {
        Dictionary<string, byte[]> parts = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        using ZipArchive zip = ZipFile.OpenRead(path);
        foreach (ZipArchiveEntry e in zip.Entries)
        {
            using Stream s = e.Open();
            using MemoryStream ms = new MemoryStream();
            s.CopyTo(ms);
            parts[e.FullName] = ms.ToArray();
        }
        return parts;
    }

    private static XDocument Parse(byte[] data)
    {
        using MemoryStream ms = new MemoryStream(data);
        return XDocument.Load(ms);
    }

    private static string? SheetPart(Dictionary<string, byte[]> parts, string sheet)
    {
        if (!parts.TryGetValue("xl/workbook.xml", out byte[]? wb) || !parts.TryGetValue("xl/_rels/workbook.xml.rels", out byte[]? rels)) return null;
        XElement? s = Parse(wb).Descendants(M + "sheet").FirstOrDefault(x => (string?)x.Attribute("name") == sheet);
        string? id = (string?)s?.Attribute(RelNs + "id");
        if (id == null) return null;
        XElement? rel = Parse(rels).Descendants(PkgRel + "Relationship").FirstOrDefault(x => (string?)x.Attribute("Id") == id);
        string? target = (string?)rel?.Attribute("Target");
        if (target == null) return null;
        return target.StartsWith("/") ? target.Substring(1) : "xl/" + target;
    }

    private static List<string> SharedStrings(Dictionary<string, byte[]> parts)
    {
        List<string> list = new List<string>();
        if (!parts.TryGetValue("xl/sharedStrings.xml", out byte[]? data)) return list;
        foreach (XElement si in Parse(data).Root!.Elements(M + "si"))
            list.Add(string.Concat(si.Elements(M + "t").Concat(si.Elements(M + "r").Elements(M + "t")).Select(t => t.Value)));
        return list;
    }

    private static int ColumnOf(string cellRef)
    {
        int c = 0;
        foreach (char ch in cellRef) { if (ch >= 'A' && ch <= 'Z') c = c * 26 + (ch - 'A' + 1); else break; }
        return c - 1;
    }

    private static string ColumnName(int col0)
    {
        StringBuilder sb = new StringBuilder();
        for (int c = col0 + 1; c > 0; c = (c - 1) / 26) sb.Insert(0, (char)('A' + (c - 1) % 26));
        return sb.ToString();
    }

    private static object? CellValue(XElement c, List<string> sst)
    {
        string? t = (string?)c.Attribute("t");
        string? v = c.Element(M + "v")?.Value;
        switch (t)
        {
            case "s": return v != null && int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out int i) && i < sst.Count ? sst[i] : null;
            case "inlineStr": return string.Concat(c.Descendants(M + "t").Select(x => x.Value));
            case "str": return v;
            case "b": return v == "1" ? 1.0 : 0.0;
            default: return v != null && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : null;
        }
    }

    private static object?[] RowValues(XElement row, List<string> sst)
    {
        List<object?> vals = new List<object?>();
        foreach (XElement c in row.Elements(M + "c"))
        {
            int col = ColumnOf((string?)c.Attribute("r") ?? "A");
            while (vals.Count <= col) vals.Add(null);
            vals[col] = CellValue(c, sst);
        }
        return vals.ToArray();
    }

    /// <summary>시트의 모든 행(머리글, 설명 행 포함)을 값 배열로 읽는다. 값은 double 또는 string, 빈 칸은 null.</summary>
    public static List<object?[]>? ReadRows(string path, string sheet, out string error)
    {
        error = "";
        try
        {
            Dictionary<string, byte[]> parts = ReadParts(path);
            string? part = SheetPart(parts, sheet);
            if (part == null || !parts.TryGetValue(part, out byte[]? data)) { error = "sheet '" + sheet + "' not found"; return null; }
            List<string> sst = SharedStrings(parts);
            return Parse(data).Descendants(M + "row").Select(r => RowValues(r, sst)).ToList();
        }
        catch (Exception e) when (e is IOException || e is InvalidDataException || e is UnauthorizedAccessException || e is XmlException)
        {
            error = e.Message;
            return null;
        }
    }

    private static string Num(double v) { return Math.Round(v, 4).ToString("0.####", CultureInfo.InvariantCulture); }          // json 내보내기(BlockExport.Num)와 같은 4자리

    private sealed class Strings
    {
        public XDocument? Doc;
        private readonly Dictionary<string, int> _index = new Dictionary<string, int>(StringComparer.Ordinal);
        public int Added;

        public Strings(Dictionary<string, byte[]> parts, List<string> list)
        {
            if (parts.TryGetValue("xl/sharedStrings.xml", out byte[]? data)) Doc = Parse(data);
            for (int i = 0; i < list.Count; ++i) _index.TryAdd(list[i], i);
        }

        /// <summary>문자열의 공유 문자열 번호(없으면 추가). 공유 문자열 표가 없는 파일이면 -1(인라인으로 쓴다).</summary>
        public int Index(string s)
        {
            if (Doc == null) return -1;
            if (_index.TryGetValue(s, out int i)) return i;
            int count = Doc.Root!.Elements(M + "si").Count();                // 표에 중복 항목이 있어도 새 항목의 번호는 실제 개수다
            XElement t = new XElement(M + "t", s);
            if (s.Length > 0 && (char.IsWhiteSpace(s[0]) || char.IsWhiteSpace(s[s.Length - 1]))) t.SetAttributeValue(XNamespace.Xml + "space", "preserve");
            Doc.Root!.Add(new XElement(M + "si", t));
            i = count; _index[s] = i; ++Added;
            return i;
        }
    }

    private static XElement NewCell(string reference, object value, string? style, Strings strings)
    {
        XElement c = new XElement(M + "c", new XAttribute("r", reference));
        if (style != null) c.SetAttributeValue("s", style);
        if (value is string str)
        {
            int idx = strings.Index(str);
            if (idx >= 0) { c.SetAttributeValue("t", "s"); c.Add(new XElement(M + "v", idx.ToString(CultureInfo.InvariantCulture))); }
            else { c.SetAttributeValue("t", "inlineStr"); c.Add(new XElement(M + "is", new XElement(M + "t", str))); }
        }
        else c.Add(new XElement(M + "v", Num(Convert.ToDouble(value, CultureInfo.InvariantCulture))));
        return c;
    }

    private static bool IsNumber(object? v, out double d)
    {
        d = 0;
        if (v is double dd) { d = dd; return true; }
        return false;
    }

    /// <summary>시트 하나에서 zoneId 의 행을 edit.Rows 로 바꾼 XML 을 돌려준다. 문제가 있으면 null 과 사유.</summary>
    private static XDocument? EditSheet(XDocument doc, List<string> sst, Strings strings, uint zoneId, SheetEdit edit, out string error)
    {
        error = "";
        XElement? root = doc.Root;
        XElement? data = root?.Element(M + "sheetData");
        if (root == null || data == null) { error = "sheet '" + edit.Sheet + "' has no sheetData"; return null; }
        foreach (string unsupported in new[] { "mergeCells", "tableParts", "conditionalFormatting", "dataValidations", "autoFilter", "hyperlinks", "drawing", "legacyDrawing" })
            if (root.Element(M + unsupported) != null) { error = "sheet '" + edit.Sheet + "' uses " + unsupported + " which this tool cannot keep in sync; edit the sheet by hand"; return null; }

        List<XElement> rows = data.Elements(M + "row").ToList();
        if (rows.Count == 0) { error = "sheet '" + edit.Sheet + "' is empty (no header row)"; return null; }
        object?[] header = RowValues(rows[0], sst);
        if (header.Length == 0 || !(header[0] is string h0) || !h0.StartsWith("ZoneId", StringComparison.Ordinal)) { error = "sheet '" + edit.Sheet + "' does not start with a ZoneId column"; return null; }
        int headerCols = header.Count(x => x != null);
        if (headerCols != edit.Columns) { error = "sheet '" + edit.Sheet + "' has " + headerCols + " columns, expected " + edit.Columns; return null; }

        // 같은 열의 기존 데이터 셀 스타일(새 셀이 따라 한다)
        string?[] styles = new string?[edit.Columns];
        foreach (XElement r in rows.Skip(1))
        {
            object?[] v = RowValues(r, sst);
            if (v.Length > 0 && IsNumber(v[0], out _))
            {
                foreach (XElement c in r.Elements(M + "c")) { int col = ColumnOf((string?)c.Attribute("r") ?? "A"); if (col < styles.Length) styles[col] = (string?)c.Attribute("s"); }
                break;
            }
        }

        List<XElement> output = new List<XElement>();
        int insertAt = -1;
        for (int i = 0; i < rows.Count; ++i)
        {
            object?[] v = i == 0 ? header : RowValues(rows[i], sst);
            bool mine = i > 0 && v.Length > 0 && IsNumber(v[0], out double z) && z == zoneId;
            if (mine) { if (insertAt < 0) insertAt = output.Count; continue; }
            output.Add(rows[i]);
        }
        if (insertAt < 0) insertAt = output.Count;

        List<XElement> fresh = new List<XElement>();
        foreach (object[] vals in edit.Rows)
        {
            if (vals.Length != edit.Columns) { error = "a new row for '" + edit.Sheet + "' has " + vals.Length + " values, expected " + edit.Columns; return null; }
            XElement row = new XElement(M + "row");
            for (int col = 0; col < vals.Length; ++col) row.Add(NewCell(ColumnName(col) + "1", vals[col], styles[col], strings));
            fresh.Add(row);
        }
        output.InsertRange(insertAt, fresh);

        // 행 번호를 1 부터 다시 매기고 셀 주소도 따라 바꾼다(앞 행이 빠지거나 끼어들어 번호가 밀린다).
        for (int i = 0; i < output.Count; ++i)
        {
            int n = i + 1;
            output[i].SetAttributeValue("r", n.ToString(CultureInfo.InvariantCulture));
            output[i].SetAttributeValue("spans", null);
            foreach (XElement c in output[i].Elements(M + "c"))
                c.SetAttributeValue("r", ColumnName(ColumnOf((string?)c.Attribute("r") ?? "A")) + n.ToString(CultureInfo.InvariantCulture));
        }
        data.RemoveNodes();
        foreach (XElement r in output) data.Add(r);
        XElement? dim = root.Element(M + "dimension");
        if (dim != null) dim.SetAttributeValue("ref", "A1:" + ColumnName(Math.Max(0, headerCols - 1)) + Math.Max(1, output.Count).ToString(CultureInfo.InvariantCulture));
        return doc;
    }

    private static byte[] Serialize(XDocument doc)
    {
        using MemoryStream ms = new MemoryStream();
        using (XmlWriter w = XmlWriter.Create(ms, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = false }))
            doc.Save(w);
        return ms.ToArray();
    }

    /// <summary>
    /// xlsx 의 여러 시트에서 zoneId 의 행만 새 행으로 바꿔 한 번에 쓴다. 하나라도 문제가 있으면 파일을 건드리지 않는다.
    /// 쓰기 전에 원본을 path + ".bak" 으로 복사해 두고, 임시 파일에 쓴 뒤 교체한다(쓰다 끊겨도 원본이 남는다).
    /// </summary>
    public static bool ReplaceZoneRows(string path, uint zoneId, IList<SheetEdit> edits, out string error)
    {
        error = "";
        try
        {
            Dictionary<string, byte[]> parts = ReadParts(path);
            List<string> sst = SharedStrings(parts);
            Strings strings = new Strings(parts, sst);
            Dictionary<string, byte[]> changed = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (SheetEdit edit in edits)
            {
                string? part = SheetPart(parts, edit.Sheet);
                if (part == null || !parts.TryGetValue(part, out byte[]? data)) { error = "sheet '" + edit.Sheet + "' not found in " + Path.GetFileName(path); return false; }
                XDocument? edited = EditSheet(Parse(data), sst, strings, zoneId, edit, out error);
                if (edited == null) return false;
                changed[part] = Serialize(edited);
            }
            if (strings.Added > 0 && strings.Doc != null)
            {
                XElement root = strings.Doc.Root!;
                root.SetAttributeValue("uniqueCount", root.Elements(M + "si").Count().ToString(CultureInfo.InvariantCulture));
                if (root.Attribute("count") != null) root.SetAttributeValue("count", (int.Parse((string?)root.Attribute("count") ?? "0", CultureInfo.InvariantCulture) + strings.Added).ToString(CultureInfo.InvariantCulture));
                changed["xl/sharedStrings.xml"] = Serialize(strings.Doc);
            }

            string tmp = path + ".tmp";
            using (ZipArchive src = ZipFile.OpenRead(path))
            using (FileStream fs = File.Create(tmp))
            using (ZipArchive dst = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                foreach (ZipArchiveEntry e in src.Entries)
                {
                    ZipArchiveEntry o = dst.CreateEntry(e.FullName, CompressionLevel.Optimal);
                    using Stream os = o.Open();
                    if (changed.TryGetValue(e.FullName, out byte[]? replaced)) os.Write(replaced, 0, replaced.Length);
                    else { using Stream es = e.Open(); es.CopyTo(os); }
                }
            }
            File.Copy(path, path + ".bak", true);
            File.Move(tmp, path, true);
            return true;
        }
        catch (Exception e) when (e is IOException || e is InvalidDataException || e is UnauthorizedAccessException || e is XmlException || e is FormatException)
        {
            error = e.Message;
            try { File.Delete(path + ".tmp"); } catch (IOException) { }
            return false;
        }
    }
}
