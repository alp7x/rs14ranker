using System.IO.Compression;
using System.Xml.Linq;

namespace RsDiff.Core.Export;

/// <summary>Turns the tick columns of a saved workbook into Excel's own cell checkboxes (Insert › Checkbox, Microsoft 365,
/// R50). ClosedXML can't write them, so the saved file is changed afterwards, the way Excel and XlsxWriter write them:
/// a featurePropertyBag part, and an extension on the cell styles of the tick cells that points to it. The tick cells
/// are found by a marker their style has and nothing else does: "hide formulas" (it only does something on a protected
/// sheet). The values stay TRUE/FALSE, so versions of Excel without checkboxes (and LibreOffice) show TRUE/FALSE,
/// and sorting, filtering and COUNTIF(…,TRUE) work everywhere.</summary>
public static class CellCheckboxes
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace Bag = "http://schemas.microsoft.com/office/spreadsheetml/2022/featurepropertybag";
    private static readonly XNamespace Rels = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace Types = "http://schemas.openxmlformats.org/package/2006/content-types";
    private const string PartPath = "xl/featurePropertyBag/featurePropertyBag.xml";
    private const string RelType = "http://schemas.microsoft.com/office/2022/11/relationships/FeaturePropertyBag";
    private const string ExtUri = "{C7286773-470A-42A8-94C5-96B5CB345126}";

    private const string BagXml =
        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\r\n" +
        "<FeaturePropertyBags xmlns=\"http://schemas.microsoft.com/office/spreadsheetml/2022/featurepropertybag\">" +
        "<bag type=\"Checkbox\"/><bag type=\"XFControls\"><bagId k=\"CellControl\">0</bagId></bag>" +
        "<bag type=\"XFComplement\"><bagId k=\"XFControls\">1</bagId></bag>" +
        "<bag type=\"XFComplements\" extRef=\"XFComplementsMapperExtRef\"><a k=\"MappedFeaturePropertyBags\"><bagId>2</bagId></a></bag>" +
        "</FeaturePropertyBags>";

    /// <summary>Adds the checkboxes; returns how many cell styles got one (0: nothing marked, file unchanged).</summary>
    public static int Add(string xlsxPath)
    {
        using var zip = ZipFile.Open(xlsxPath, ZipArchiveMode.Update);
        if (zip.GetEntry(PartPath) != null) return 0;
        var stylesEntry = zip.GetEntry("xl/styles.xml") ?? throw new InvalidDataException("No styles in the workbook.");
        var styles = Load(stylesEntry);
        var marked = styles.Root!.Element(Main + "cellXfs")?.Elements(Main + "xf")
            .Where(xf => (string?)xf.Element(Main + "protection")?.Attribute("hidden") is "1" or "true").ToList() ?? [];
        if (marked.Count == 0) return 0;
        foreach (var xf in marked)
        {
            // The marker has done its job: the checkbox cells keep Excel's default protection.
            xf.Element(Main + "protection")?.Remove();
            xf.Attribute("applyProtection")?.Remove();
            var extLst = xf.Element(Main + "extLst");
            if (extLst is null) xf.Add(extLst = new XElement(Main + "extLst"));   // last child of xf
            extLst.Add(new XElement(Main + "ext", new XAttribute("uri", ExtUri), new XAttribute(XNamespace.Xmlns + "xfpb", Bag),
                new XElement(Bag + "xfComplement", new XAttribute("i", "0"))));
        }
        Save(zip, stylesEntry, styles);

        var relsEntry = zip.GetEntry("xl/_rels/workbook.xml.rels") ?? throw new InvalidDataException("No workbook relationships.");
        var rels = Load(relsEntry);
        var ids = rels.Root!.Elements(Rels + "Relationship").Select(e => (string?)e.Attribute("Id")).ToHashSet();
        string id = Enumerable.Range(1, 10_000).Select(i => $"rId{i}").First(i => !ids.Contains(i));
        rels.Root.Add(new XElement(Rels + "Relationship", new XAttribute("Id", id), new XAttribute("Type", RelType),
            new XAttribute("Target", "featurePropertyBag/featurePropertyBag.xml")));
        Save(zip, relsEntry, rels);

        var typesEntry = zip.GetEntry("[Content_Types].xml") ?? throw new InvalidDataException("No content types.");
        var types = Load(typesEntry);
        types.Root!.Add(new XElement(Types + "Override", new XAttribute("PartName", "/" + PartPath),
            new XAttribute("ContentType", "application/vnd.ms-excel.featurepropertybag+xml")));
        Save(zip, typesEntry, types);

        using (var w = new StreamWriter(zip.CreateEntry(PartPath).Open())) w.Write(BagXml);
        return marked.Count;
    }

    private static XDocument Load(ZipArchiveEntry entry)
    {
        using var s = entry.Open();
        return XDocument.Load(s);
    }

    private static void Save(ZipArchive zip, ZipArchiveEntry entry, XDocument doc)
    {
        string name = entry.FullName;
        entry.Delete();
        using var s = zip.CreateEntry(name).Open();
        doc.Save(s, SaveOptions.DisableFormatting);
    }
}
