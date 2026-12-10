using System.Text;
using DiffRapid.Documents;

namespace DiffRapid.Core.Tests;

public class PdfTextTests
{
    /// <summary>A small valid PDF: one page per entry, each line placed at its own height.</summary>
    internal static byte[] Pdf(params string[][] pages)
    {
        var objects = new List<string> { "<< /Type /Catalog /Pages 2 0 R >>", "" };
        var kids = new List<string>();
        var fontObject = 3 + pages.Length * 2;
        for (var p = 0; p < pages.Length; p++)
        {
            var pageObject = 3 + p * 2;
            kids.Add($"{pageObject} 0 R");
            var content = new StringBuilder("BT /F1 12 Tf\n");
            for (var l = 0; l < pages[p].Length; l++)
            {
                content.Append($"1 0 0 1 72 {720 - l * 20} Tm ({pages[p][l]}) Tj\n");
            }

            content.Append("ET");
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents {pageObject + 1} 0 R /Resources << /Font << /F1 {fontObject} 0 R >> >> >>");
            objects.Add($"<< /Length {content.Length} >>\nstream\n{content}\nendstream");
        }

        objects[1] = $"<< /Type /Pages /Kids [{string.Join(" ", kids)}] /Count {pages.Length} >>";
        objects.Add("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>");

        var pdf = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }

        var xref = pdf.Length;
        pdf.Append($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
        {
            pdf.Append($"{offset:D10} 00000 n \n");
        }

        pdf.Append($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(pdf.ToString());
    }

    [Fact]
    public void Each_page_is_a_section_with_its_lines_top_to_bottom()
    {
        var text = PdfText.Extract(new MemoryStream(Pdf(["First line", "Second line"], ["Other page"])));
        Assert.Equal("=== Page 1 ===\nFirst line\nSecond line\n=== Page 2 ===\nOther page\n", text);
    }

    [Fact]
    public void Two_versions_differ_in_the_changed_line_only()
    {
        var a = PdfText.Extract(new MemoryStream(Pdf(["Total 10", "Tax 2"])));
        var b = PdfText.Extract(new MemoryStream(Pdf(["Total 12", "Tax 2"])));
        Assert.NotEqual(a, b);
        Assert.Equal(a.Split('\n')[2], b.Split('\n')[2]);
    }

    [Fact]
    public void A_file_that_is_not_a_pdf_is_an_invalid_data_error()
    {
        Assert.Throws<InvalidDataException>(() => PdfText.Extract(new MemoryStream(Encoding.ASCII.GetBytes("not a pdf at all"))));
    }

    [Fact]
    public void The_unpacker_is_found_by_extension()
    {
        var unpacker = DocumentUnpackers.Find(@"C:\docs\Report.PDF");
        Assert.NotNull(unpacker);
        Assert.Equal("PDF document", unpacker!.Name);
        Assert.Contains("Hello", unpacker.ExtractText(new MemoryStream(Pdf(["Hello"])), default));
    }

    [Fact]
    public void A_cancelled_read_throws()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => PdfText.Extract(new MemoryStream(Pdf(["x"])), cts.Token));
    }
}

public class PdfRunSpacingTests
{
    // A one-page PDF whose single line is drawn as the given runs, each at its own position.
    private static string Extract(params (int X, string Text)[] runs)
    {
        var content = new StringBuilder("BT /F1 12 Tf\n");
        foreach (var (x, text) in runs)
        {
            content.Append($"1 0 0 1 {x} 700 Tm ({text}) Tj\n");
        }

        content.Append("ET");
        var objects = new[]
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
        };
        var pdf = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Length; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }

        var xref = pdf.Length;
        pdf.Append($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
        {
            pdf.Append($"{offset:D10} 00000 n \n");
        }

        pdf.Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return PdfText.Extract(new MemoryStream(Encoding.ASCII.GetBytes(pdf.ToString())));
    }

    [Fact]
    public void Pieces_of_one_word_are_joined_and_separate_words_stay_apart()
    {
        // "Hel" at 12 pt is about 18 points wide, so "lo" at 90 starts where it ends; "world" starts far later.
        var text = Extract((72, "Hel"), (90, "lo"), (200, "world"));
        Assert.Contains("Hello world", text);
    }
}

public class PdfBulletTests
{
    [Fact]
    public void Private_use_bullets_become_real_bullets_and_other_text_is_untouched()
    {
        Assert.Equal("\u2022 item \u25AA two", PdfText.Readable("\uF0B7 item \uF0A7 two"));
        Assert.Equal("plain text", PdfText.Readable("plain text"));
    }
}
