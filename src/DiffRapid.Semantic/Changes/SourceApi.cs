using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DiffRapid.Semantic.Changes;

/// <summary>One declaration visible outside its assembly.</summary>
/// <param name="Key">Identity: the keys of the containing namespaces and types, and its own.</param>
/// <param name="ParentKey">The key of the containing type; null for a top-level type.</param>
/// <param name="Name">The qualified name.</param>
/// <param name="Declaration">The declaration without body, attributes or comments.</param>
/// <param name="Line">One-based line.</param>
/// <param name="IsPartialType">A type declared <c>partial</c>, which other files may also declare.</param>
/// <param name="MustBeImplemented">An abstract or interface member: adding it breaks existing implementations.</param>
internal sealed record ApiSymbol(
    string Key,
    string? ParentKey,
    string Name,
    string Declaration,
    int Line,
    bool IsPartialType,
    bool MustBeImplemented);

/// <summary>
/// Reads the public API of a C# file from its syntax alone. Nothing is compiled, so what needs symbol binding
/// (inherited members, aliases) is not seen, and code inside <c>#if</c> blocks without symbols is skipped.
/// </summary>
internal static class SourceApi
{
    public static IReadOnlyList<ApiSymbol> Read(string text, CancellationToken cancellationToken)
    {
        var symbols = new List<ApiSymbol>();
        Walk(MemberMatcher.ListMembers(text, cancellationToken), string.Empty, null, null, symbols);
        return symbols;
    }

    private static void Walk(
        IReadOnlyList<CSharpMember> members,
        string prefix,
        string? typeKey,
        MemberDeclarationSyntax? type,
        List<ApiSymbol> symbols)
    {
        foreach (var member in members)
        {
            if (member.Node is BaseNamespaceDeclarationSyntax)
            {
                // "namespace A.B" and "namespace A { namespace B" give the same key.
                Walk(member.Children, prefix + member.Name + ".", typeKey, type, symbols);
                continue;
            }

            if (member.Node is not MemberDeclarationSyntax node || !IsVisible(node, type)
                || Declaration(node, member.Name, type) is not { } declaration)
            {
                continue;
            }

            var isType = node is BaseTypeDeclarationSyntax;
            var key = prefix + member.Key;
            symbols.Add(new ApiSymbol(
                key,
                typeKey,
                member.QualifiedName,
                declaration,
                member.Identifier.Span.Length > 0
                    ? member.Identifier.GetLocation().GetLineSpan().StartLinePosition.Line + 1
                    : node.GetLocation().GetLineSpan().StartLinePosition.Line + 1,
                isType && node.Modifiers.Any(SyntaxKind.PartialKeyword),
                MustBeImplemented(node, type)));
            if (isType)
            {
                Walk(member.Children, key + "/", key, node, symbols);
            }
        }
    }

    private static bool IsVisible(MemberDeclarationSyntax node, MemberDeclarationSyntax? type)
    {
        if (node is EnumMemberDeclarationSyntax)
        {
            return true;
        }

        if (node is DestructorDeclarationSyntax || HasExplicitInterface(node))
        {
            return false;
        }

        var modifiers = node.Modifiers;
        if (modifiers.Any(SyntaxKind.PublicKeyword))
        {
            return true;
        }

        if (modifiers.Any(SyntaxKind.PrivateKeyword))
        {
            return false;
        }

        // protected and protected internal: visible to derived types, so only where a type can be derived from.
        if (modifiers.Any(SyntaxKind.ProtectedKeyword))
        {
            return type is not null
                && !type.Modifiers.Any(SyntaxKind.SealedKeyword)
                && !type.Modifiers.Any(SyntaxKind.StaticKeyword)
                && type.Kind() is not (SyntaxKind.StructDeclaration or SyntaxKind.RecordStructDeclaration);
        }

        if (modifiers.Any(SyntaxKind.InternalKeyword) || modifiers.Any(m => m.Text == "file"))
        {
            return false;
        }

        // No access modifier. A partial type may get "public" from a file that did not change, so it is assumed to.
        return type is InterfaceDeclarationSyntax
            || (node is BaseTypeDeclarationSyntax && node.Modifiers.Any(SyntaxKind.PartialKeyword));
    }

    private static bool HasExplicitInterface(MemberDeclarationSyntax node) => node switch
    {
        MethodDeclarationSyntax method => method.ExplicitInterfaceSpecifier is not null,
        BasePropertyDeclarationSyntax property => property.ExplicitInterfaceSpecifier is not null,
        _ => false,
    };

    private static bool MustBeImplemented(MemberDeclarationSyntax node, MemberDeclarationSyntax? type)
    {
        if (node is BaseTypeDeclarationSyntax || type is null)
        {
            return false;
        }

        if (node.Modifiers.Any(SyntaxKind.AbstractKeyword))
        {
            return true;
        }

        if (type is not InterfaceDeclarationSyntax || node.Modifiers.Any(SyntaxKind.StaticKeyword))
        {
            return false;
        }

        return node switch
        {
            MethodDeclarationSyntax method => method.Body is null && method.ExpressionBody is null,
            PropertyDeclarationSyntax property => property.ExpressionBody is null
                && property.AccessorList?.Accessors.All(a => a.Body is null && a.ExpressionBody is null) != false,
            _ => true,
        };
    }

    private static string? Declaration(MemberDeclarationSyntax node, string name, MemberDeclarationSyntax? type)
    {
        var modifiers = Modifiers(node);
        switch (node)
        {
            case TypeDeclarationSyntax declaration:
                return Text(declaration
                    .WithAttributeLists(default)
                    .WithModifiers(default)
                    .WithMembers(default)
                    .WithOpenBraceToken(default)
                    .WithCloseBraceToken(default)
                    .WithSemicolonToken(default), modifiers);

            case EnumDeclarationSyntax declaration:
                return Text(declaration
                    .WithAttributeLists(default)
                    .WithModifiers(default)
                    .WithMembers(default)
                    .WithOpenBraceToken(default)
                    .WithCloseBraceToken(default)
                    .WithSemicolonToken(default), modifiers);

            case DelegateDeclarationSyntax declaration:
                return Text(declaration.WithAttributeLists(default).WithModifiers(default).WithSemicolonToken(default), modifiers);

            case MethodDeclarationSyntax method:
                return Text(method.WithAttributeLists(default).WithModifiers(default)
                    .WithBody(null).WithExpressionBody(null).WithSemicolonToken(default), modifiers);

            case ConstructorDeclarationSyntax constructor:
                // A static constructor cannot be called.
                return constructor.Modifiers.Any(SyntaxKind.StaticKeyword)
                    ? null
                    : Text(constructor.WithAttributeLists(default).WithModifiers(default).WithInitializer(null)
                        .WithBody(null).WithExpressionBody(null).WithSemicolonToken(default), modifiers);

            case OperatorDeclarationSyntax declaration:
                return Text(declaration.WithAttributeLists(default).WithModifiers(default)
                    .WithBody(null).WithExpressionBody(null).WithSemicolonToken(default), modifiers);

            case ConversionOperatorDeclarationSyntax declaration:
                return Text(declaration.WithAttributeLists(default).WithModifiers(default)
                    .WithBody(null).WithExpressionBody(null).WithSemicolonToken(default), modifiers);

            case PropertyDeclarationSyntax property:
                return Join(modifiers, Text(property.Type), name, Accessors(property.AccessorList, type));

            case IndexerDeclarationSyntax indexer:
                return Join(modifiers, Text(indexer.Type), "this" + Text(indexer.ParameterList), Accessors(indexer.AccessorList, type));

            case EventDeclarationSyntax declaration:
                return Join(modifiers, "event", Text(declaration.Type), name);

            case EventFieldDeclarationSyntax declaration:
                return Join(modifiers, "event", Text(declaration.Declaration.Type), name);

            case FieldDeclarationSyntax field:
                // A constant's value is copied into the code that uses it, so it is part of the API.
                var value = field.Modifiers.Any(SyntaxKind.ConstKeyword)
                    && field.Declaration.Variables.FirstOrDefault(v => v.Identifier.Text == name)?.Initializer is { } initializer
                        ? Text(initializer)
                        : string.Empty;
                return Join(modifiers, Text(field.Declaration.Type), name, value);

            case EnumMemberDeclarationSyntax enumMember:
                return Join(name, enumMember.EqualsValue is { } equals ? Text(equals) : string.Empty);

            default:
                return null;
        }
    }

    // Access and meaning only, in a fixed order, so reordering them or adding "async" is not a change.
    private static string Modifiers(MemberDeclarationSyntax node) => string.Join(" ", node.Modifiers
        .Select(modifier => modifier.Text)
        .Where(text => text is not ("partial" or "async" or "unsafe" or "new" or "extern" or "override"))
        .OrderBy(text => text switch { "public" => 0, "protected" => 1, "internal" => 2, _ => 3 })
        .ThenBy(text => text, StringComparer.Ordinal));

    private static string Accessors(AccessorListSyntax? list, MemberDeclarationSyntax? type)
    {
        if (list is null)
        {
            return "{ get; }";
        }

        var visible = list.Accessors
            .Where(accessor => !accessor.Modifiers.Any(SyntaxKind.PrivateKeyword)
                && (!accessor.Modifiers.Any(SyntaxKind.InternalKeyword) || accessor.Modifiers.Any(SyntaxKind.ProtectedKeyword)))
            .Select(accessor => Join(string.Join(" ", accessor.Modifiers.Select(m => m.Text)), accessor.Keyword.Text) + ";");
        return "{ " + string.Join(" ", visible) + " }";
    }

    private static string Text(SyntaxNode node) =>
        node.ReplaceTrivia(node.DescendantTrivia(), (_, _) => default).NormalizeWhitespace(indentation: "", eol: " ").ToString().Trim();

    private static string Text(SyntaxNode node, string modifiers) => Join(modifiers, Text(node));

    private static string Join(params string[] parts) => string.Join(" ", parts.Where(part => part.Length > 0));
}
