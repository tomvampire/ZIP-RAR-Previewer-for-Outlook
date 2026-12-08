using System;
using System.IO;
using System.Text;
using System.Globalization;
using ExcelDataReader;

// Binary Excel workbook reader. No Office automation or formula evaluation.
internal static class LegacyXls
{
    const int MaxRows = 200, MaxColumns = 60, MaxCells = 5000, MaxSheets = 100;
    static readonly CultureInfo Culture = CultureInfo.InvariantCulture;
    internal static string Read(byte[] data, int page, out int pages)
    {
        if (data == null || data.Length < 8 || data.Length > 32 * 1024 * 1024)
            throw new InvalidDataException("XLS size outside preview limit.");
        using (var stream = new MemoryStream(data, false))
        using (var reader = ExcelReaderFactory.CreateBinaryReader(stream))
        {
            pages = Math.Min(reader.ResultsCount, MaxSheets);
            if (page < 0 || page >= pages) throw new InvalidDataException("Worksheet index out of range.");
            for (int i = 0; i < page; i++) if (!reader.NextResult()) throw new InvalidDataException("Worksheet unavailable.");
            var text = new StringBuilder();
            text.AppendLine("Sheet: " + Clean(reader.Name, 256) + " (XLS; cached values; formulas not calculated)");
            text.AppendLine("Cell\tValue");
            int row = 0, cells = 0;
            bool limited = reader.ResultsCount > MaxSheets || reader.FieldCount > MaxColumns || reader.RowCount > MaxRows;
            while (row < MaxRows && reader.Read())
            {
                row++;
                for (int col = 0; col < Math.Min(reader.FieldCount, MaxColumns); col++)
                {
                    object value = reader.GetValue(col);
                    if (value == null || value == DBNull.Value) continue;
                    string line = ColumnName(col + 1) + row.ToString(Culture) + "\t" + Clean(Format(value, reader.GetNumberFormatIndex(col), reader.GetNumberFormatString(col)), 8192);
                    if (cells >= MaxCells || text.Length + line.Length + 32 > Render.MaxText / 2)
                    { text.AppendLine("[Preview limited]"); return text.ToString(); }
                    text.AppendLine(line); cells++;
                }
            }
            if (limited) text.AppendLine("[Preview limited]");
            return text.ToString();
        }
    }
    static string Clean(string value, int max)
    {
        if (String.IsNullOrEmpty(value)) return "";
        if (value.Length > max) value = value.Substring(0, max) + "…";
        return value.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ').Replace('\0', ' ');
    }
    static string ColumnName(int n)
    {
        string result = "";
        while (n > 0) { n--; result = (char)('A' + n % 26) + result; n /= 26; }
        return result;
    }
    static string Format(object value, int format, string pattern)
    {
        if (value is DateTime) return ((DateTime)value).ToString("yyyy-MM-dd HH:mm:ss", Culture);
        if (value is TimeSpan) return ((TimeSpan)value).ToString("c", Culture);
        if (value is bool) return (bool)value ? "TRUE" : "FALSE";
        if (value is double || value is int)
        {
            double n = Convert.ToDouble(value, Culture);
            if (pattern == "0.00%") return n.ToString("0.00%", Culture);
            if (pattern == "0%") return n.ToString("0%", Culture);
            switch (format)
            {
                case 1: return n.ToString("0", Culture);
                case 2: return n.ToString("0.00", Culture);
                case 3: return n.ToString("#,##0", Culture);
                case 4: return n.ToString("#,##0.00", Culture);
                case 9: return n.ToString("0%", Culture);
                case 10: return n.ToString("0.00%", Culture);
            }
            return n.ToString("G15", Culture);
        }
        return Convert.ToString(value, Culture);
    }
}
