using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using DiffRapid.Documents.Internal;
using ZeroDep;
using ZeroDep.Abstractions;

namespace DiffRapid.Documents;

/// <summary>
/// Turns a PDF into comparable text with the ZeroDep reader (no native code, no rendering): one section per page,
/// each headed by "=== Page N ===", with the text runs of a page grouped into lines from top to bottom and left to
/// right. Scanned pages show their embedded OCR layer when they have one; a page of pixels only has no text.
/// </summary>
public static class PdfText
{
    // Runs whose baselines differ by less than this many points are on one line.
    private const double LineTolerance = 3.0;

    // A gap between two runs of at least this share of the font size is a space between words.
    private const double SpaceFraction = 0.2;

    /// <summary>Extracts the text of the PDF at <paramref name="path"/>.</summary>
    /// <exception cref="InvalidDataException">The file is not a readable PDF, is encrypted with a password, or is too large to read.</exception>
    public static string Extract(string path, CancellationToken cancellationToken = default)
    {
        using var stream = File.OpenRead(path);
        return Extract(stream, cancellationToken);
    }

    /// <summary>Extracts the text of a PDF stream.</summary>
    /// <exception cref="InvalidDataException">The stream is not a readable PDF, is encrypted with a password, or is too large to read.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public static string Extract(Stream stream, CancellationToken cancellationToken = default)
    {
        if (stream is null)
        {
            throw new ArgumentNullException(nameof(stream));
        }

        cancellationToken.ThrowIfCancellationRequested();
        DocumentAnalysis analysis;
        try
        {
            analysis = PdfAnalyzer.Analyze(stream, new AnalyzerOptions());
        }
        catch (PdfLimitExceededException ex)
        {
            throw new InvalidDataException("The PDF is larger or more complex than DiffRapid reads: " + ex.Message, ex);
        }
        catch (PdfSyntaxException ex)
        {
            throw new InvalidDataException("The file is not a readable PDF (damaged, or protected by a password): " + ex.Message, ex);
        }

        if (analysis.Status == DocumentStatus.Rejected)
        {
            var reason = analysis.Rejection?.Reason ?? RejectionReason.None;
            var detail = analysis.Rejection?.Detail;
            throw new InvalidDataException(reason == RejectionReason.ResourceLimitExceeded
                ? "The PDF is larger or more complex than DiffRapid reads: " + detail
                : "The file is not a readable PDF (damaged, or protected by a password): " + (detail ?? reason.ToString()));
        }

        // A page that lost content to a resource limit says so in its header: two PDFs that differ only in what that page
        // lost would otherwise compare equal.
        var incomplete = (analysis.Pages ?? Array.Empty<PageClassification>())
            .Where(p => p.Incomplete)
            .ToDictionary(p => p.PageIndex, p => string.Join(", ", p.IncompleteReasons ?? Array.Empty<string>()));
        var runs = analysis.TextRuns ?? Array.Empty<TextRunInfo>();
        var text = new StringBuilder();
        long used = 0;
        var pages = runs.GroupBy(run => run.PageIndex).ToDictionary(group => group.Key, group => (IEnumerable<TextRunInfo>)group);
        foreach (var index in pages.Keys.Union(incomplete.Keys).OrderBy(key => key))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var header = "=== Page " + (index + 1) + (incomplete.TryGetValue(index, out var why)
                ? " (text incomplete: " + (why.Length == 0 ? "a limit was reached" : why) + ")"
                : string.Empty) + " ===\n";
            ExtractLimits.AddText(ref used, header.Length);
            text.Append(header);
            if (!pages.TryGetValue(index, out var pageRuns))
            {
                continue;
            }

            foreach (var line in Lines(pageRuns))
            {
                ExtractLimits.AddText(ref used, line.Length + 1);
                text.Append(line).Append('\n');
            }
        }

        return text.ToString();
    }

    // Groups a page's runs into lines: top to bottom (PDF y grows upwards), then left to right.
    private static IEnumerable<string> Lines(IEnumerable<TextRunInfo> runs)
    {
        var ordered = runs.Where(run => !string.IsNullOrWhiteSpace(run.Text)).OrderByDescending(run => run.Y).ToList();
        var line = new List<TextRunInfo>();
        double lineY = 0;
        foreach (var run in ordered)
        {
            if (line.Count > 0 && Math.Abs(lineY - run.Y) >= LineTolerance)
            {
                yield return Join(line);
                line.Clear();
            }

            if (line.Count == 0)
            {
                lineY = run.Y;
            }

            line.Add(run);
        }

        if (line.Count > 0)
        {
            yield return Join(line);
        }
    }

    // Bullets in PDFs are often a character of a symbol font that maps to the Unicode private use area, which no
    // editor font draws (it shows as a box). The common ones are replaced by the bullets they stand for.
    internal static string Readable(string text) =>
        text.IndexOfAny(PrivateBullets) < 0 ? text : text.Replace('\uF0B7', '\u2022').Replace('\uF0A7', '\u25AA').Replace('\uF0D8', '\u27A2').Replace('\uF0FC', '\u2713');

    private static readonly char[] PrivateBullets = { '\uF0B7', '\uF0A7', '\uF0D8', '\uF0FC' };

    // Runs on a line are joined without a space when one starts where the previous ended (a word split into several
    // pieces by kerning or font changes) and with one when there is a gap of at least a fifth of the font size.
    private static string Join(List<TextRunInfo> line)
    {
        var text = new StringBuilder();
        TextRunInfo? previous = null;
        foreach (var run in line.OrderBy(r => r.X))
        {
            if (previous is not null && text.Length > 0 && !char.IsWhiteSpace(text[text.Length - 1]) && !char.IsWhiteSpace(run.Text[0]))
            {
                var gap = run.X - (previous.X + previous.Width);
                var size = run.FontSize > 0 ? run.FontSize : previous.FontSize;

                // Without a width or font size there is nothing to measure the gap against; keep the words apart.
                if (previous.Width <= 0 || size <= 0 || gap >= size * SpaceFraction)
                {
                    text.Append(' ');
                }
            }

            text.Append(Readable(run.Text));
            previous = run;
        }

        return text.ToString().Trim();
    }
}
