using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using DiffRapid.Core.Merge;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DiffRapid.Semantic;

/// <summary>
/// Settles merge conflicts in C# by treating each side of the conflict as a list of members (or using directives)
/// and merging the lists as sets: a member changed on one side is taken, the same change on both sides is taken once,
/// additions on either side are kept, and a deletion wins only over an unchanged member. Two different edits of one
/// member, duplicate members, or text that does not parse as members leave the conflict alone.
/// </summary>
public sealed class CSharpConflictResolver : IStructuralConflictResolver
{
    private const string WrapperPrefix = "class __DiffRapidWrapper\n{\n";

    /// <inheritdoc />
    public string? TryResolve(string baseText, string leftText, string rightText)
    {
        if (baseText is null)
        {
            throw new ArgumentNullException(nameof(baseText));
        }

        if (leftText is null)
        {
            throw new ArgumentNullException(nameof(leftText));
        }

        if (rightText is null)
        {
            throw new ArgumentNullException(nameof(rightText));
        }

        var ending = leftText.Contains("\r\n") || rightText.Contains("\r\n") || baseText.Contains("\r\n") ? "\r\n" : "\n";
        var texts = new[] { baseText, leftText, rightText };
        if (texts.All(string.IsNullOrWhiteSpace))
        {
            return null;
        }

        // The same reading must work for all three texts: all using directives, or all members.
        var parsed = texts.Select(t => ParseUsings(t, ending)).ToArray();
        if (parsed.Any(p => p is null))
        {
            parsed = texts.Select(t => ParseMembers(t, ending)).ToArray();
            if (parsed.Any(p => p is null))
            {
                return null;
            }
        }

        var merged = Merge(parsed[0]!, parsed[1]!, parsed[2]!);
        return merged is null ? null : string.Concat(merged.Select(i => i.Text));
    }

    private static List<Item>? ParseUsings(string text, string ending)
    {
        var items = new List<Item>();
        foreach (var raw in SplitLines(text))
        {
            var trimmed = raw.Trim();
            if (trimmed.Length == 0)
            {
                // A blank line stays attached to the directive before it; a leading one is dropped.
                continue;
            }

            if (!trimmed.StartsWith("using ", StringComparison.Ordinal) || !trimmed.EndsWith(";", StringComparison.Ordinal))
            {
                return null;
            }

            items.Add(new Item(UsingKey(trimmed), raw.TrimEnd('\r', '\n') + ending));
        }

        return UniqueKeys(items) ? items : null;
    }

    // An alias directive ("using Id = System.Int32;") is identified by its alias, so two sides that give the same alias
    // different targets are two edits of one item (left unresolved), not two additions that would declare the alias
    // twice. Every other directive is identified by its whole line.
    private static string UsingKey(string directive)
    {
        var equals = directive.IndexOf('=');
        if (equals < 0)
        {
            return directive;
        }

        var name = directive.Substring("using ".Length, equals - "using ".Length).Trim();
        return name.Length > 0 && name.All(c => char.IsLetterOrDigit(c) || c == '_') ? "using alias " + name : directive;
    }

    private static List<Item>? ParseMembers(string text, string ending)
    {
        var items = new List<Item>();
        if (string.IsNullOrWhiteSpace(text))
        {
            return items;
        }

        var wrapped = WrapperPrefix + text + "\n}\n";
        var tree = CSharpSyntaxTree.ParseText(wrapped);
        if (tree.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error))
        {
            return null;
        }

        var root = tree.GetCompilationUnitRoot();
        if (root.Members.Count != 1 || root.Usings.Count != 0 || root.Externs.Count != 0 || root.Members[0] is not ClassDeclarationSyntax)
        {
            return null;
        }

        var wrapper = MemberMatcher.ListMembers(wrapped).FirstOrDefault();
        if (wrapper is null || wrapper.Kind != CSharpMemberKind.Class || wrapper.Children.Count == 0)
        {
            return null;
        }

        var textStart = WrapperPrefix.Length;
        var textEnd = textStart + text.Length;
        var position = textStart;
        var nodes = wrapper.Children.GroupBy(m => m.Node).ToList();
        for (var n = 0; n < nodes.Count; n++)
        {
            var span = nodes[n].Key.FullSpan;
            if (span.Start != position)
            {
                return null;
            }

            var end = n == nodes.Count - 1 ? textEnd : Math.Min(span.End, textEnd);
            var key = string.Join("|", nodes[n].Select(m => m.Key));
            items.Add(new Item(key, EnsureEnding(wrapped.Substring(span.Start, end - span.Start), ending)));
            position = end;
        }

        return UniqueKeys(items) ? items : null;
    }

    private static List<Item>? Merge(List<Item> baseItems, List<Item> leftItems, List<Item> rightItems)
    {
        var baseKeys = new HashSet<string>(baseItems.Select(i => i.Key), StringComparer.Ordinal);
        var left = leftItems.ToDictionary(i => i.Key, StringComparer.Ordinal);
        var right = rightItems.ToDictionary(i => i.Key, StringComparer.Ordinal);

        // Additions are anchored after the nearest preceding member that exists in the base (null: the start).
        var leftAdds = Additions(leftItems, baseKeys);
        var rightAdds = Additions(rightItems, baseKeys);
        var result = new List<Item>();
        var failed = false;

        void EmitAdditions(string anchor)
        {
            leftAdds.TryGetValue(anchor, out var l);
            rightAdds.TryGetValue(anchor, out var r);
            foreach (var item in l ?? Enumerable.Empty<Item>())
            {
                result.Add(item);
            }

            foreach (var item in r ?? Enumerable.Empty<Item>())
            {
                if (left.TryGetValue(item.Key, out var other))
                {
                    // Both sides added this member: fine when identical, a conflict otherwise.
                    failed |= other.Text != item.Text;
                    continue;
                }

                result.Add(item);
            }
        }

        EmitAdditions(string.Empty);
        foreach (var original in baseItems)
        {
            left.TryGetValue(original.Key, out var l);
            right.TryGetValue(original.Key, out var r);
            Item? chosen;
            if (l is null && r is null)
            {
                chosen = null;
            }
            else if (l is null)
            {
                failed |= r!.Text != original.Text;
                chosen = null;
            }
            else if (r is null)
            {
                failed |= l.Text != original.Text;
                chosen = null;
            }
            else if (l.Text == r.Text || r.Text == original.Text)
            {
                chosen = l;
            }
            else if (l.Text == original.Text)
            {
                chosen = r;
            }
            else
            {
                return null;
            }

            if (failed)
            {
                return null;
            }

            if (chosen is not null)
            {
                result.Add(chosen);
            }

            EmitAdditions(original.Key);
        }

        return failed ? null : result;
    }

    private static Dictionary<string, List<Item>> Additions(List<Item> side, HashSet<string> baseKeys)
    {
        var additions = new Dictionary<string, List<Item>>(StringComparer.Ordinal);
        var anchor = string.Empty;
        foreach (var item in side)
        {
            if (baseKeys.Contains(item.Key))
            {
                anchor = item.Key;
                continue;
            }

            if (!additions.TryGetValue(anchor, out var list))
            {
                list = new List<Item>();
                additions.Add(anchor, list);
            }

            list.Add(item);
        }

        return additions;
    }

    private static bool UniqueKeys(List<Item> items) =>
        items.Select(i => i.Key).Distinct(StringComparer.Ordinal).Count() == items.Count;

    private static string EnsureEnding(string text, string ending) =>
        text.EndsWith("\n", StringComparison.Ordinal) || text.EndsWith("\r", StringComparison.Ordinal) ? text : text + ending;

    private static IEnumerable<string> SplitLines(string text)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < text.Length; i++)
        {
            sb.Append(text[i]);
            if (text[i] == '\n')
            {
                yield return sb.ToString();
                sb.Clear();
            }
        }

        if (sb.Length > 0)
        {
            yield return sb.ToString();
        }
    }

    private sealed record Item(string Key, string Text);
}
