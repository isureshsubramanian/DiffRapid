using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace DiffRapid.Semantic.Changes;

/// <summary>
/// The references written in a project or props file. The XML is read as written: MSBuild is not run, so conditions
/// are ignored and properties are not expanded.
/// </summary>
internal sealed class ProjectFile
{
    private ProjectFile()
    {
    }

    public List<string> ProjectReferences { get; } = [];

    /// <summary>Package name to the version written on the reference, or null when it has none.</summary>
    public Dictionary<string, string?> PackageReferences { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Central versions (<c>PackageVersion</c> items).</summary>
    public Dictionary<string, string?> PackageVersions { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Returns null when the text is not well-formed XML.</summary>
    public static ProjectFile? Parse(string xml)
    {
        XDocument document;
        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
            using var reader = XmlReader.Create(new StringReader(xml), settings);
            document = XDocument.Load(reader);
        }
        catch (XmlException)
        {
            return null;
        }

        var file = new ProjectFile();
        foreach (var element in document.Descendants())
        {
            switch (element.Name.LocalName)
            {
                case "ProjectReference":
                    file.ProjectReferences.AddRange(Names(element, "Include"));
                    break;

                case "PackageReference":
                    foreach (var name in Names(element, "Include").Concat(Names(element, "Update")))
                    {
                        Add(file.PackageReferences, name, Metadata(element, "VersionOverride") ?? Metadata(element, "Version"));
                    }

                    break;

                case "PackageVersion":
                    foreach (var name in Names(element, "Include"))
                    {
                        Add(file.PackageVersions, name, Metadata(element, "Version"));
                    }

                    break;
            }
        }

        return file;
    }

    // The same package listed twice, usually under two conditions, shows both versions.
    private static void Add(Dictionary<string, string?> items, string name, string? version)
    {
        if (!items.TryGetValue(name, out var existing) || existing is null)
        {
            items[name] = version;
        }
        else if (version is not null && !existing.Split(new[] { " | " }, StringSplitOptions.None).Contains(version))
        {
            items[name] = existing + " | " + version;
        }
    }

    private static IEnumerable<string> Names(XElement element, string attribute) =>
        (element.Attribute(attribute)?.Value ?? string.Empty)
            .Split(';')
            .Select(name => name.Trim())
            .Where(name => name.Length > 0);

    private static string? Metadata(XElement element, string name) =>
        (element.Attribute(name)?.Value ?? element.Elements().FirstOrDefault(child => child.Name.LocalName == name)?.Value)?.Trim();
}
