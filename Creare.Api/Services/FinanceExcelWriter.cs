using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;
using System.Xml;
using Creare.Api.Controllers;

namespace Creare.Api.Services;

public static class FinanceExcelWriter
{
    public static byte[] Create(FinanceReportResponse report)
    {
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(archive, "[Content_Types].xml", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/><Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/><Override PartName=\"/xl/worksheets/sheet2.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/></Types>");
            Add(archive, "_rels/.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
            Add(archive, "xl/workbook.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets><sheet name=\"Resumo\" sheetId=\"1\" r:id=\"rId1\"/><sheet name=\"Movimentações\" sheetId=\"2\" r:id=\"rId2\"/></sheets></workbook>");
            Add(archive, "xl/_rels/workbook.xml.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/><Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet2.xml\"/></Relationships>");
            Add(archive, "xl/worksheets/sheet1.xml", Worksheet([
                ["Relatório Creare Jardinagem"],
                ["Período", report.Period],
                ["De", report.StartDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)],
                ["Até", report.EndDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)],
                [],
                ["Indicador", "Valor (R$)"],
                ["Faturamento recebido", report.Revenue],
                ["Custos diretos", report.DirectCosts],
                ["Lucro bruto", report.GrossProfit],
                ["Despesas gerais", report.GeneralExpenses],
                ["Lucro líquido", report.NetProfit],
                ["Serviços concluídos", report.ServicesCompleted],
                ["Atendimentos pagos", report.PaidAppointments.Count]
            ]));

            var rows = new List<object?[]> { new object?[] { "Tipo", "Data", "Cliente / descrição", "Serviço / categoria", "Situação", "Valor (R$)" } };
            rows.AddRange(report.PaidAppointments.Select(item => new object?[]
            {
                "Recebimento", item.ServiceDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                item.CustomerName, item.ServiceName, item.Status, item.Price ?? 0m
            }));
            rows.AddRange(report.Expenses.Select(item => new object?[]
            {
                "Gasto", item.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                item.Description, item.Category, string.Empty, item.Amount
            }));
            Add(archive, "xl/worksheets/sheet2.xml", Worksheet(rows));
        }
        return memory.ToArray();
    }

    private static string Worksheet(IEnumerable<object?[]> rows)
    {
        var xml = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?><worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>");
        var rowIndex = 0;
        foreach (var row in rows)
        {
            rowIndex++;
            xml.Append("<row r=\"").Append(rowIndex).Append("\">");
            for (var columnIndex = 0; columnIndex < row.Length; columnIndex++)
            {
                if (row[columnIndex] is null) continue;
                var cell = ColumnName(columnIndex + 1) + rowIndex.ToString(CultureInfo.InvariantCulture);
                if (row[columnIndex] is decimal or int or long)
                {
                    xml.Append("<c r=\"").Append(cell).Append("\"><v>")
                        .Append(Convert.ToString(row[columnIndex], CultureInfo.InvariantCulture))
                        .Append("</v></c>");
                }
                else
                {
                    var value = XmlSafe(Convert.ToString(row[columnIndex], CultureInfo.InvariantCulture) ?? string.Empty);
                    xml.Append("<c r=\"").Append(cell).Append("\" t=\"inlineStr\"><is><t xml:space=\"preserve\">")
                        .Append(SecurityElement.Escape(value)).Append("</t></is></c>");
                }
            }
            xml.Append("</row>");
        }
        return xml.Append("</sheetData></worksheet>").ToString();
    }

    private static string ColumnName(int index)
    {
        var result = string.Empty;
        while (index > 0)
        {
            index--;
            result = (char)('A' + index % 26) + result;
            index /= 26;
        }
        return result;
    }

    private static string XmlSafe(string value) => new(value.Where(XmlConvert.IsXmlChar).ToArray());

    private static void Add(ZipArchive archive, string path, string content)
    {
        var entry = archive.CreateEntry(path, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(content);
    }
}
