using System.Text;
using Lantern.Core.Extraction;
using NPOI.SS.UserModel;
using NPOI.XSSF.UserModel;
using Toxy;

namespace Lantern.Infrastructure.Extraction;

public sealed class XlsxExtractor : IDocumentExtractor
{
    public bool CanExtract(DocFormat format) =>
        format is DocFormat.Xlsx or DocFormat.Csv;

    public Task<ExtractedDocument> ExtractAsync(DocumentInput input, CancellationToken cancellationToken = default)
    {
        return Task.Run(() => Extract(input, cancellationToken), cancellationToken);
    }

    private static ExtractedDocument Extract(DocumentInput input, CancellationToken cancellationToken)
    {
        string? filePath = input.FilePath;
        if (filePath == null)
            throw new ArgumentException("XlsxExtractor requires FilePath");

        if (string.Equals(Path.GetExtension(filePath), ".xlsx", StringComparison.OrdinalIgnoreCase))
            return ExtractWorkbook(input, filePath, cancellationToken);

        ParserContext context = new ParserContext(filePath);
        ISpreadsheetParser parser = ParserFactory.CreateSpreadsheet(context);
        if (parser == null)
            throw new InvalidOperationException($"No Toxy spreadsheet parser for {input.Extension}");

        ToxySpreadsheet spreadsheet = parser.Parse();
        if (spreadsheet?.Tables == null)
            return EmptyDocument(input, DocFormat.Xlsx);

        List<ExtractedBlock> blocks = new List<ExtractedBlock>();
        List<string> worksheetNames = new List<string>();

        foreach (ToxyTable? table in spreadsheet.Tables)
        {
            string sheetName = table.Name ?? "Sheet";
            worksheetNames.Add(sheetName);

            if (table.Rows == null || table.Rows.Count == 0) continue;

            // Build table block per sheet
            StringBuilder sb = new System.Text.StringBuilder();
            sb.AppendLine($"[{sheetName}]");

            SheetLineMapBuilder lineMap = new();
            lineMap.AddSyntheticLines(1);
            bool hasContent = false;
            foreach (ToxyRow? row in table.Rows)
            {
                if (row?.Cells == null) continue;
                List<string> cellValues = row.Cells
                    .Select(c => c?.Value?.Trim() ?? "")
                    .ToList();
                // Skip entirely empty rows
                if (cellValues.All(string.IsNullOrEmpty)) continue;
                string rowText = string.Join("\t", cellValues);
                sb.AppendLine(rowText);
                hasContent = true;
                // Toxy reports the record's zero-based row index; cell values are compacted, so
                // only the row (not the column range) is recorded for CSV.
                lineMap.AddRow(row.RowIndex + 1, rowText, 0, 0);
            }

            if (hasContent)
            {
                string text = TextNormalizer.NormalizeAll(sb.ToString());
                blocks.Add(new ExtractedBlock(BlockType.Table, text, SheetName: sheetName, LineMap: lineMap.Build(text)));
            }
        }

        string title = input.FileName != null ? Path.GetFileNameWithoutExtension(input.FileName) : "Untitled";

        return new ExtractedDocument
        {
            Title = title,
            Blocks = blocks,
            Metadata = new ExtractedDocumentMetadata(
                Title: title,
                Format: DocFormat.Xlsx,
                WorksheetNames: worksheetNames)
        };
    }

    private static ExtractedDocument ExtractWorkbook(DocumentInput input, string filePath, CancellationToken cancellationToken)
    {
        using FileStream stream = File.OpenRead(filePath);
        using XSSFWorkbook workbook = new XSSFWorkbook(stream);
        DataFormatter formatter = new DataFormatter { UseCachedValuesForFormulaCells = true };
        List<string> sheetNames = [];
        List<ExtractedBlock> blocks = [];
        for (int i = 0; i < workbook.NumberOfSheets; i++)
        {
            ISheet sheet = workbook.GetSheetAt(i);
            sheetNames.Add(sheet.SheetName);
            StringBuilder text = new StringBuilder().AppendLine($"[{sheet.SheetName}]");
            SheetLineMapBuilder lineMap = new();
            lineMap.AddSyntheticLines(1);
            bool hasContent = false;
            foreach (IRow row in sheet)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (row.LastCellNum <= 0) continue;

                string[] values = new string[row.LastCellNum];
                for (int c = 0; c < values.Length; c++)
                    values[c] = formatter.FormatCellValue(row.GetCell(c)).Trim();
                if (values.All(string.IsNullOrEmpty)) continue;

                hasContent = true;
                string rowText = string.Join("\t", values);
                text.AppendLine(rowText);
                // Original worksheet coordinates (NPOI row and cell indexes are zero-based).
                lineMap.AddRow(row.RowNum + 1, rowText,
                    Array.FindIndex(values, v => v.Length > 0) + 1,
                    Array.FindLastIndex(values, v => v.Length > 0) + 1);
            }
            if (hasContent)
            {
                string sheetText = TextNormalizer.NormalizeAll(text.ToString());
                blocks.Add(new ExtractedBlock(BlockType.Table, sheetText, SheetName: sheet.SheetName, LineMap: lineMap.Build(sheetText)));
            }
        }

        string title = Path.GetFileNameWithoutExtension(input.FileName) ?? "Untitled";
        return new ExtractedDocument
        {
            Title = title,
            Blocks = blocks,
            Metadata = new ExtractedDocumentMetadata(Title: title, Format: DocFormat.Xlsx, WorksheetNames: sheetNames)
        };
    }

    private static ExtractedDocument EmptyDocument(DocumentInput input, DocFormat format) =>
        new()
        {
            Title = input.FileName != null ? Path.GetFileNameWithoutExtension(input.FileName) : "Untitled",
            Blocks = [],
            Metadata = new ExtractedDocumentMetadata(Format: format)
        };
}
