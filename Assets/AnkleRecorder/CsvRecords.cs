using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace AnkleRecorder
{
    // Read/write one CSV record at a time, including quoted commas, quotes and newlines.
    // Export keeps the original cell strings; it never reparses or rounds numeric values.
    internal static class CsvRecords
    {
        static readonly char[] SpecialCharacters = { ',', '"', '\r', '\n' };
        public static string[] Read(TextReader reader)
        {
            var cells = new List<string>();
            var cell = new StringBuilder();
            bool quoted = false, closedQuote = false, readAny = false;
            int value;
            while ((value = reader.Read()) >= 0)
            {
                readAny = true;
                char ch = (char)value;
                if (quoted)
                {
                    if (ch != '"') cell.Append(ch);
                    else if (reader.Peek() == '"') { reader.Read(); cell.Append('"'); }
                    else { quoted = false; closedQuote = true; }
                    continue;
                }
                if (ch == ',') { cells.Add(cell.ToString()); cell.Clear(); closedQuote = false; }
                else if (ch == '\r' || ch == '\n')
                {
                    if (ch == '\r' && reader.Peek() == '\n') reader.Read();
                    cells.Add(cell.ToString());
                    return cells.ToArray();
                }
                else if (ch == '"' && cell.Length == 0 && !closedQuote) quoted = true;
                else
                {
                    if (closedQuote || ch == '"') throw new InvalidDataException("Invalid CSV quotation");
                    cell.Append(ch);
                }
            }
            if (quoted) throw new InvalidDataException("Unterminated CSV field");
            if (!readAny) return null;
            cells.Add(cell.ToString());
            return cells.ToArray();
        }

        public static void Write(TextWriter writer, string[] cells, int[] columns = null)
        {
            int count = columns == null ? cells.Length : columns.Length;
            for (int i = 0; i < count; i++)
            {
                if (i != 0) writer.Write(',');
                string value = cells[columns == null ? i : columns[i]];
                if (string.IsNullOrEmpty(value)) continue;
                if (value.IndexOfAny(SpecialCharacters) >= 0)
                {
                    writer.Write('"'); writer.Write(value.Replace("\"", "\"\"")); writer.Write('"');
                }
                else writer.Write(value);
            }
            writer.WriteLine();
        }
    }
}
