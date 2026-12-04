using System.IO.Compression;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using NPOI.SS.UserModel;
using NPOI.XSSF.UserModel;

namespace Lantern.IntegrationTests.SourceLocations;

/// <summary>
/// Deterministic fixture documents with known source locations (UX-6). Every fixture is generated
/// in code so tests need no Office, LibreOffice, OCR or network access. The expected positions are
/// documented next to each generator and asserted by <see cref="SourceLocationExtractionTests"/>.
/// </summary>
public static class SourceLocationFixtures
{
    public const string PdfName = "locations.pdf";
    public const string PptxName = "locations.pptx";
    public const string DocxName = "locations.docx";
    public const string XlsxName = "locations.xlsx";
    public const string HlslLfName = "lighting-lf.hlsl";
    public const string HlslCrlfName = "lighting-crlf.hlsl";
    public const string TxtName = "notes.txt";
    public const string MarkdownName = "guide.md";
    public const string HtmlName = "page.html";
    public const string OdtName = "outline.odt";
    public const string OdsName = "sparse.ods";

    /// <summary>Unique search token placed on PDF page 9 (printed label "4").</summary>
    public const string PdfPage9Token = "Lightprobe sampling uses spherical harmonics";
    /// <summary>One-based line of the first line of the EvaluateLighting function in both HLSL fixtures.</summary>
    public const int HlslFunctionStartLine = 128;
    public const int HlslFunctionEndLine = 146;
    public const int HlslLongLine = 170;

    public static void WriteAll(string directory)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllBytes(Path.Combine(directory, PdfName), BuildPdf());
        File.WriteAllBytes(Path.Combine(directory, PptxName), BuildPptx());
        WriteDocx(Path.Combine(directory, DocxName));
        WriteXlsx(Path.Combine(directory, XlsxName));
        File.WriteAllBytes(Path.Combine(directory, HlslLfName), Encoding.UTF8.GetBytes(BuildHlsl("\n")));
        File.WriteAllBytes(Path.Combine(directory, HlslCrlfName), [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(BuildHlsl("\r\n"))]);
        File.WriteAllBytes(Path.Combine(directory, TxtName), [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(BuildText())]);
        File.WriteAllText(Path.Combine(directory, MarkdownName), BuildMarkdown(), new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(directory, HtmlName), BuildHtml(), new UTF8Encoding(false));
        File.WriteAllBytes(Path.Combine(directory, OdtName), BuildOdt());
        File.WriteAllBytes(Path.Combine(directory, OdsName), BuildOds());
    }

    // ── PDF ────────────────────────────────────────────────────────────────────
    // 12 physical pages. Page 3 has no text. Pages 1–5 carry roman labels (i–v); from page 6 the
    // labels restart at decimal 1, so physical page 9 prints "4" and page 12 prints "7".
    // Page 9 contains PdfPage9Token; its last paragraph continues on page 10.

    public static string PdfPageText(int page) => page switch
    {
        3 => "",
        9 => $"Chapter four. {PdfPage9Token} for indirect lighting.|The probe grid is placed by artists and continues",
        10 => "on the next page where blending between probes is described.|Page ten closing paragraph.",
        _ => $"Physical page {page} body text about rendering topic {page}.",
    };

    public static byte[] BuildPdf() => BuildPdf(12, PdfPageText, pageLabels: true);

    /// <summary>A Helvetica PDF with <paramref name="pageCount"/> pages; '|' separates paragraphs in page text.</summary>
    public static byte[] BuildPdf(int pageCount, Func<int, string> pageText, bool pageLabels)
    {
        List<string> objects = [];
        // 1: catalog, 2: pages, 3: font, then per page: page object + content stream.
        string kids = string.Join(" ", Enumerable.Range(0, pageCount).Select(i => $"{4 + i * 2} 0 R"));
        objects.Add(pageLabels
            ? "<< /Type /Catalog /Pages 2 0 R /PageLabels << /Nums [0 << /S /r >> 5 << /S /D >>] >> >>"
            : "<< /Type /Catalog /Pages 2 0 R >>");
        objects.Add($"<< /Type /Pages /Kids [{kids}] /Count {pageCount} >>");
        objects.Add("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>");
        for (int page = 1; page <= pageCount; page++)
        {
            int contentObj = 5 + (page - 1) * 2;
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 3 0 R >> >> /Contents {contentObj} 0 R >>");
            StringBuilder stream = new();
            string text = pageText(page);
            if (text.Length > 0)
            {
                int y = 720;
                foreach (string paragraph in text.Split('|'))
                {
                    stream.Append($"BT /F1 12 Tf 72 {y} Td ({EscapePdf(paragraph)}) Tj ET\n");
                    y -= 120; // A large gap so layout analysis separates paragraphs.
                }
            }
            string body = stream.ToString();
            objects.Add($"<< /Length {Encoding.ASCII.GetByteCount(body)} >>\nstream\n{body}endstream");
        }

        using MemoryStream output = new();
        void Write(string s) { byte[] b = Encoding.ASCII.GetBytes(s); output.Write(b, 0, b.Length); }
        Write("%PDF-1.4\n");
        List<long> offsets = [];
        for (int i = 0; i < objects.Count; i++)
        {
            offsets.Add(output.Position);
            Write($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        long xref = output.Position;
        Write($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (long offset in offsets) Write($"{offset:D10} 00000 n \n");
        Write($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return output.ToArray();
    }

    private static string EscapePdf(string s) => s.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");

    // ── PPTX ───────────────────────────────────────────────────────────────────
    // 80 slides in presentation order. Slide parts are named in reverse (presentation slide 1 is
    // ppt/slides/slide80.xml) and relationship IDs are reversed too, so part names and
    // relationship order never match presentation order. Slide 5 is empty, slide 7 is hidden,
    // slide 12 has speaker notes, slide 79 is titled "間接光の概要".

    public const int PptxSlideCount = 80;

    public static string PptxSlideTitle(int slide) => slide switch
    {
        5 => "",
        79 => "間接光の概要",
        _ => $"Slide title {slide}",
    };

    public static string PptxSlideBody(int slide) => slide switch
    {
        5 => "",
        7 => "Hidden slide body token hiddenslideseven",
        79 => "光源から一度以上物体に反射して届く光 indirectoverview token",
        _ => $"Presentation body token slidetoken{slide:000}",
    };

    public static byte[] BuildPptx() => BuildPptx(PptxSlideCount, PptxSlideTitle, PptxSlideBody, original: true);

    /// <summary>
    /// A PPTX with <paramref name="count"/> slides whose part names and relationships are in reverse
    /// presentation order. <paramref name="original"/> adds the hidden slide 7 and slide 12 notes.
    /// </summary>
    public static byte[] BuildPptx(int count, Func<int, string> title, Func<int, string> slideBody, bool original)
    {
        int Part(int slide) => count + 1 - slide;
        int SlideOf(int part) => count + 1 - part;
        const string p = "http://schemas.openxmlformats.org/presentationml/2006/main";
        const string a = "http://schemas.openxmlformats.org/drawingml/2006/main";
        const string r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        const string relSlide = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/slide";
        const string relLayout = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/slideLayout";
        const string relMaster = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/slideMaster";
        const string relTheme = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/theme";
        const string relNotes = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/notesSlide";

        static string Shape(int id, string name, string? ph, string text) =>
            $"<p:sp><p:nvSpPr><p:cNvPr id=\"{id}\" name=\"{name}\"/><p:cNvSpPr/><p:nvPr>{(ph == null ? "" : $"<p:ph type=\"{ph}\"/>")}</p:nvPr></p:nvSpPr><p:spPr/>" +
            $"<p:txBody><a:bodyPr/><a:p><a:r><a:t>{System.Security.SecurityElement.Escape(text)}</a:t></a:r></a:p></p:txBody></p:sp>";
        static string Tree(string shapes) =>
            "<p:cSld><p:spTree><p:nvGrpSpPr><p:cNvPr id=\"1\" name=\"\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr/>" + shapes + "</p:spTree></p:cSld>";

        using MemoryStream ms = new();
        using (ZipArchive zip = new(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            StringBuilder types = new();
            types.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">");
            types.Append("<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/>");
            types.Append("<Override PartName=\"/ppt/presentation.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.presentationml.presentation.main+xml\"/>");
            types.Append("<Override PartName=\"/ppt/slideMasters/slideMaster1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.presentationml.slideMaster+xml\"/>");
            types.Append("<Override PartName=\"/ppt/slideLayouts/slideLayout1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.presentationml.slideLayout+xml\"/>");
            types.Append("<Override PartName=\"/ppt/theme/theme1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.theme+xml\"/>");
            for (int part = 1; part <= count; part++)
                types.Append($"<Override PartName=\"/ppt/slides/slide{part}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.presentationml.slide+xml\"/>");
            if (original) types.Append("<Override PartName=\"/ppt/notesSlides/notesSlide1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.presentationml.notesSlide+xml\"/>");
            types.Append("</Types>");
            Entry(zip, "[Content_Types].xml", types.ToString());
            Entry(zip, "_rels/.rels", $"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"ppt/presentation.xml\"/></Relationships>");

            StringBuilder pres = new($"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><p:presentation xmlns:a=\"{a}\" xmlns:r=\"{r}\" xmlns:p=\"{p}\">");
            pres.Append("<p:sldMasterIdLst><p:sldMasterId id=\"2147483648\" r:id=\"rId1\"/></p:sldMasterIdLst><p:sldIdLst>");
            StringBuilder presRels = new("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">");
            presRels.Append($"<Relationship Id=\"rId1\" Type=\"{relMaster}\" Target=\"slideMasters/slideMaster1.xml\"/>");
            presRels.Append($"<Relationship Id=\"rId2\" Type=\"{relTheme}\" Target=\"theme/theme1.xml\"/>");
            // Relationships are written in part-name order (slide1.xml first), the reverse of presentation order.
            for (int part = 1; part <= count; part++)
                presRels.Append($"<Relationship Id=\"rId{100 + part}\" Type=\"{relSlide}\" Target=\"slides/slide{part}.xml\"/>");
            for (int slide = 1; slide <= count; slide++)
                pres.Append($"<p:sldId id=\"{256 + slide}\" r:id=\"rId{100 + Part(slide)}\"/>");
            pres.Append("</p:sldIdLst><p:sldSz cx=\"9144000\" cy=\"6858000\"/><p:notesSz cx=\"6858000\" cy=\"9144000\"/></p:presentation>");
            presRels.Append("</Relationships>");
            Entry(zip, "ppt/presentation.xml", pres.ToString());
            Entry(zip, "ppt/_rels/presentation.xml.rels", presRels.ToString());

            Entry(zip, "ppt/slideMasters/slideMaster1.xml", $"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><p:sldMaster xmlns:a=\"{a}\" xmlns:r=\"{r}\" xmlns:p=\"{p}\">{Tree("")}<p:clrMap bg1=\"lt1\" tx1=\"dk1\" bg2=\"lt2\" tx2=\"dk2\" accent1=\"accent1\" accent2=\"accent2\" accent3=\"accent3\" accent4=\"accent4\" accent5=\"accent5\" accent6=\"accent6\" hlink=\"hlink\" folHlink=\"folHlink\"/><p:sldLayoutIdLst><p:sldLayoutId id=\"2147483649\" r:id=\"rId1\"/></p:sldLayoutIdLst></p:sldMaster>");
            Entry(zip, "ppt/slideMasters/_rels/slideMaster1.xml.rels", $"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"{relLayout}\" Target=\"../slideLayouts/slideLayout1.xml\"/><Relationship Id=\"rId2\" Type=\"{relTheme}\" Target=\"../theme/theme1.xml\"/></Relationships>");
            Entry(zip, "ppt/slideLayouts/slideLayout1.xml", $"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><p:sldLayout xmlns:a=\"{a}\" xmlns:r=\"{r}\" xmlns:p=\"{p}\">{Tree("")}</p:sldLayout>");
            Entry(zip, "ppt/slideLayouts/_rels/slideLayout1.xml.rels", $"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"{relMaster}\" Target=\"../slideMasters/slideMaster1.xml\"/></Relationships>");
            Entry(zip, "ppt/theme/theme1.xml", $"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><a:theme xmlns:a=\"{a}\" name=\"Fixture\"><a:themeElements><a:clrScheme name=\"F\"><a:dk1><a:srgbClr val=\"000000\"/></a:dk1><a:lt1><a:srgbClr val=\"FFFFFF\"/></a:lt1><a:dk2><a:srgbClr val=\"000000\"/></a:dk2><a:lt2><a:srgbClr val=\"FFFFFF\"/></a:lt2><a:accent1><a:srgbClr val=\"000000\"/></a:accent1><a:accent2><a:srgbClr val=\"000000\"/></a:accent2><a:accent3><a:srgbClr val=\"000000\"/></a:accent3><a:accent4><a:srgbClr val=\"000000\"/></a:accent4><a:accent5><a:srgbClr val=\"000000\"/></a:accent5><a:accent6><a:srgbClr val=\"000000\"/></a:accent6><a:hlink><a:srgbClr val=\"000000\"/></a:hlink><a:folHlink><a:srgbClr val=\"000000\"/></a:folHlink></a:clrScheme><a:fontScheme name=\"F\"><a:majorFont><a:latin typeface=\"Arial\"/><a:ea typeface=\"\"/><a:cs typeface=\"\"/></a:majorFont><a:minorFont><a:latin typeface=\"Arial\"/><a:ea typeface=\"\"/><a:cs typeface=\"\"/></a:minorFont></a:fontScheme><a:fmtScheme name=\"F\"><a:fillStyleLst><a:noFill/><a:noFill/><a:noFill/></a:fillStyleLst><a:lnStyleLst><a:ln/><a:ln/><a:ln/></a:lnStyleLst><a:effectStyleLst><a:effectStyle><a:effectLst/></a:effectStyle><a:effectStyle><a:effectLst/></a:effectStyle><a:effectStyle><a:effectLst/></a:effectStyle></a:effectStyleLst><a:bgFillStyleLst><a:noFill/><a:noFill/><a:noFill/></a:bgFillStyleLst></a:fmtScheme></a:themeElements></a:theme>");

            // Write slide parts in a shuffled order so ZIP entry order is not presentation order either.
            foreach (int part in Enumerable.Range(1, count).OrderBy(x => (x * 37) % count))
            {
                int slide = SlideOf(part);
                string slideTitle = title(slide);
                string body = slideBody(slide);
                string shapes = (slideTitle.Length > 0 ? Shape(2, "Title", "title", slideTitle) : "") + (body.Length > 0 ? Shape(3, "Body", "body", body) : "");
                string show = original && slide == 7 ? " show=\"0\"" : "";
                Entry(zip, $"ppt/slides/slide{part}.xml", $"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><p:sld xmlns:a=\"{a}\" xmlns:r=\"{r}\" xmlns:p=\"{p}\"{show}>{Tree(shapes)}</p:sld>");
                string notesRel = original && slide == 12 ? $"<Relationship Id=\"rId2\" Type=\"{relNotes}\" Target=\"../notesSlides/notesSlide1.xml\"/>" : "";
                Entry(zip, $"ppt/slides/_rels/slide{part}.xml.rels", $"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"{relLayout}\" Target=\"../slideLayouts/slideLayout1.xml\"/>{notesRel}</Relationships>");
            }
            if (original) Entry(zip, "ppt/notesSlides/notesSlide1.xml", $"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><p:notes xmlns:a=\"{a}\" xmlns:r=\"{r}\" xmlns:p=\"{p}\">{Tree(Shape(2, "Notes", "body", "Speaker note for slide twelve notestoken"))}</p:notes>");
            if (original) Entry(zip, "ppt/notesSlides/_rels/notesSlide1.xml.rels", $"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"{relSlide}\" Target=\"../slides/slide{Part(12)}.xml\"/></Relationships>");
        }
        return ms.ToArray();
    }

    /// <summary>Part number (slideN.xml) holding presentation slide <paramref name="slide"/>.</summary>
    public static int PartFor(int slide) => PptxSlideCount + 1 - slide;
    private static int SlideFor(int part) => PptxSlideCount + 1 - part;

    private static void Entry(ZipArchive zip, string name, string content)
    {
        ZipArchiveEntry entry = zip.CreateEntry(name, CompressionLevel.Fastest);
        using StreamWriter writer = new(entry.Open(), new UTF8Encoding(false));
        writer.Write(content);
    }

    // ── DOCX ───────────────────────────────────────────────────────────────────
    // Heading 1 "Rendering" > Heading 2 "Lighting" > Heading 3 "Light Probe"; a second
    // Heading 1 "Tools" with its own Heading 2 "Overview" (the heading name "Overview" also
    // appears under "Rendering"), a table, and an explicit page break. No page numbers expected.

    public static void WriteDocx(string path)
    {
        using WordprocessingDocument doc = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document);
        MainDocumentPart main = doc.AddMainDocumentPart();
        Body body = new();
        void Heading(int level, string text) => body.Append(new Paragraph(
            new ParagraphProperties(new ParagraphStyleId { Val = $"Heading{level}" }), new Run(new Text(text))));
        void Para(string text) => body.Append(new Paragraph(new Run(new Text(text))));

        Heading(1, "Rendering");
        Para("Rendering introduction paragraph renderingintro.");
        Heading(2, "Overview");
        Para("Rendering overview paragraph overviewone.");
        Heading(2, "Lighting");
        Para("Lighting paragraph before probes lightingbefore.");
        Heading(3, "Light Probe");
        Para("Light probes capture indirect light lightprobedocx.");
        body.Append(new Paragraph(new Run(new Break { Type = BreakValues.Page })));
        body.Append(new DocumentFormat.OpenXml.Wordprocessing.Table(
            new TableRow(new TableCell(new Paragraph(new Run(new Text("Probe")))), new TableCell(new Paragraph(new Run(new Text("Density"))))),
            new TableRow(new TableCell(new Paragraph(new Run(new Text("Indoor")))), new TableCell(new Paragraph(new Run(new Text("tabletoken high")))))));
        Heading(1, "Tools");
        Heading(2, "Overview");
        Para("Tools overview paragraph overviewtwo.");
        main.Document = new Document(body);
        main.Document.Save();
    }

    // ── XLSX ───────────────────────────────────────────────────────────────────
    // Sheets in order: "概要" (A1 only), "Lighting Data" (header A1:D1, data B12:D18, a value in
    // AA100 and BA100; rows 2–11 and 19–99 empty).

    public static void WriteXlsx(string path)
    {
        using XSSFWorkbook workbook = new();
        ISheet overview = workbook.CreateSheet("概要");
        overview.CreateRow(0).CreateCell(0).SetCellValue("ワークブック概要 overviewsheet");

        ISheet sheet = workbook.CreateSheet("Lighting Data");
        IRow header = sheet.CreateRow(0);
        string[] headers = ["Name", "Probe", "Weight", "Notes"];
        for (int c = 0; c < headers.Length; c++) header.CreateCell(c).SetCellValue(headers[c]);
        for (int row = 12; row <= 18; row++)
        {
            IRow r = sheet.CreateRow(row - 1);
            r.CreateCell(1).SetCellValue($"probe{row}");          // B
            r.CreateCell(2).SetCellValue(row * 10);                // C
            r.CreateCell(3).SetCellValue($"cellrangetoken {row}"); // D
        }
        IRow far = sheet.CreateRow(99);
        far.CreateCell(26).SetCellValue("columnAAvalue");          // AA100
        far.CreateCell(52).SetCellValue("columnBAvalue");          // BA100
        using FileStream fs = File.Create(path);
        workbook.Write(fs);
    }

    // ── HLSL ───────────────────────────────────────────────────────────────────

    public static string BuildHlsl(string newline)
    {
        List<string> lines = [];
        lines.Add("// Lighting.hlsl — fixture for UX-6 line locations");
        lines.Add("// 間接光の計算 (Unicode comment) 😀");
        lines.Add("");
        lines.Add("#include \"Common.hlsl\"");
        lines.Add("");
        lines.Add("");
        int helper = 0;
        while (lines.Count < 127)
        {
            // Helper functions separated by two blank lines (the extractor's block boundary).
            lines.Add($"float Helper{helper}(float x)");
            lines.Add("{");
            lines.Add($"    return x * {helper + 1}.0; // helper {helper}");
            lines.Add("}");
            lines.Add("");
            lines.Add("");
            helper++;
        }
        while (lines.Count > 127) lines.RemoveAt(lines.Count - 1);
        lines[^1] = "";
        lines[^2] = "";
        // Lines 128–146: the relevant function.
        lines.Add("float3 EvaluateLighting(");                 // 128
        lines.Add("    Material material,");                   // 129
        lines.Add("    Light light)");                         // 130
        lines.Add("{");                                        // 131
        lines.Add("    // EvaluateLightProbeSH: 間接光");       // 132
        lines.Add("    float3 sh = EvaluateLightProbeSH(material.normal);");
        lines.Add("");                                         // 134 single blank line stays inside the block
        lines.Add("    float3 direct = EvaluateBRDF(material, light);");
        for (int i = 136; i <= 145; i++) lines.Add($"    direct += sh * {i - 135}.0;");
        lines.Add("}");                                        // 146
        lines.Add("");
        lines.Add("");
        while (lines.Count < HlslLongLine - 1) lines.Add($"// filler line {lines.Count + 1}");
        // Line 170: a single very long comment line, longer than one chunk.
        lines.Add("// " + string.Concat(Enumerable.Range(0, 260).Select(i => $"Longline sentence {i}. ")));
        lines.Add("float Tail() { return 1.0; }");
        return string.Join(newline, lines) + newline;
    }

    // ── TXT ────────────────────────────────────────────────────────────────────
    // CRLF, a UTF-8 BOM, runs of three or more blank lines (collapsed by normalization),
    // whitespace-only lines and a target paragraph at lines 20–22.

    public static string BuildText()
    {
        string[] lines =
        [
            "Field notes",                       // 1
            "",                                  // 2
            "First paragraph line one.",         // 3
            "First paragraph line two.",         // 4
            "",                                  // 5
            "",                                  // 6
            "",                                  // 7
            "   ",                               // 8 whitespace only
            "",                                  // 9
            "Second paragraph 混在 mixed text.", // 10
            "",                                  // 11
            "", "", "", "", "", "", "",          // 12–18
            "  ",                                // 19
            "Target paragraph textlinetoken.",   // 20
            "Target continues 日本語 line.",      // 21
            "Target ends here.",                 // 22
            "",                                  // 23
            "Final line.",                       // 24
        ];
        return string.Join("\r\n", lines) + "\r\n";
    }

    // ── Markdown ───────────────────────────────────────────────────────────────

    public static string BuildMarkdown()
    {
        string[] lines =
        [
            "# Rendering",                                   // 1
            "",                                              // 2
            "Intro paragraph.",                              // 3
            "",                                              // 4
            "## Lighting",                                   // 5
            "",                                              // 6
            "<a id=\"light-probes\"></a>",                   // 7
            "### Light Probe",                               // 8
            "",                                              // 9
            "Light probes store indirect light mdprobetoken.", // 10
            "Second line of the probe paragraph.",           // 11
            "",                                              // 12
            "```hlsl",                                       // 13
            "# not a heading inside code",                   // 14
            "float3 sh = 0;",                                // 15
            "```",                                           // 16
            "",                                              // 17
            "",                                              // 18
            "",                                              // 19
            "## Lighting",                                   // 20 repeated heading name
            "",                                              // 21
            "Second lighting section 日本語 mdrepeattoken.",   // 22
            "",                                              // 23
            "# Tools",                                       // 24
            "",                                              // 25
            "Tools paragraph.",                              // 26
        ];
        return string.Join("\n", lines) + "\n";
    }

    // ── HTML ───────────────────────────────────────────────────────────────────

    public static string BuildHtml() => """
        <!DOCTYPE html>
        <html><head><title>Fixture Documentation</title><script>alert('x')</script></head>
        <body>
        <h1 id="rendering">Rendering</h1>
        <p>Intro paragraph htmlintro.</p>
        <h2 id="lighting">Lighting</h2>
        <h3 id="light-probes">Light Probes</h3>
        <p>Light probes paragraph htmlprobetoken.</p>
        <h3>Shadows</h3>
        <p>Shadows paragraph without anchor htmlshadowtoken.</p>
        <h2 id="lighting-2">Lighting</h2>
        <p>Second lighting section htmlrepeattoken.</p>
        <h2 id="x&quot; onmouseover=&quot;alert(1)">Unsafe <img src=x onerror=alert(1)> heading</h2>
        <p>Unsafe section text htmlunsafetoken.</p>
        </body></html>
        """;

    // ── ODT / ODS ──────────────────────────────────────────────────────────────

    public static byte[] BuildOdt() => BuildOdf("application/vnd.oasis.opendocument.text", """
        <office:document-content xmlns:office="urn:oasis:names:tc:opendocument:xmlns:office:1.0" xmlns:text="urn:oasis:names:tc:opendocument:xmlns:text:1.0" office:version="1.3">
        <office:body><office:text>
        <text:h text:outline-level="1">Rendering</text:h>
        <text:p>ODT intro odtintro.</text:p>
        <text:h text:outline-level="2">Lighting</text:h>
        <text:h text:outline-level="3">Light Probe</text:h>
        <text:p>ODT probe paragraph odtprobetoken.</text:p>
        <text:h text:outline-level="1">Tools</text:h>
        <text:p>ODT tools paragraph.</text:p>
        </office:text></office:body></office:document-content>
        """);

    // Rows: 1 header, 2–10 empty (one repeated row element), 11 data, then 5 repeated identical rows
    // (12–16), then a value in column E of row 17 after four repeated empty cells.
    public static byte[] BuildOds() => BuildOdf("application/vnd.oasis.opendocument.spreadsheet", """
        <office:document-content xmlns:office="urn:oasis:names:tc:opendocument:xmlns:office:1.0" xmlns:table="urn:oasis:names:tc:opendocument:xmlns:table:1.0" xmlns:text="urn:oasis:names:tc:opendocument:xmlns:text:1.0" office:version="1.3">
        <office:body><office:spreadsheet>
        <table:table table:name="計測 Sheet">
        <table:table-row><table:table-cell><text:p>Header</text:p></table:table-cell></table:table-row>
        <table:table-row table:number-rows-repeated="9"><table:table-cell/></table:table-row>
        <table:table-row><table:table-cell/><table:table-cell><text:p>odsrowtoken</text:p></table:table-cell></table:table-row>
        <table:table-row table:number-rows-repeated="5"><table:table-cell><text:p>repeated</text:p></table:table-cell></table:table-row>
        <table:table-row><table:table-cell table:number-columns-repeated="4"/><table:table-cell><text:p>odscolumntoken</text:p></table:table-cell></table:table-row>
        </table:table>
        </office:spreadsheet></office:body></office:document-content>
        """);

    private static byte[] BuildOdf(string mimeType, string content)
    {
        using MemoryStream ms = new();
        using (ZipArchive zip = new(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            ZipArchiveEntry mime = zip.CreateEntry("mimetype", CompressionLevel.NoCompression);
            using (StreamWriter w = new(mime.Open(), new UTF8Encoding(false))) w.Write(mimeType);
            Entry(zip, "content.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\"?>" + content);
            Entry(zip, "META-INF/manifest.xml", $"<?xml version=\"1.0\" encoding=\"UTF-8\"?><manifest:manifest xmlns:manifest=\"urn:oasis:names:tc:opendocument:xmlns:manifest:1.0\" manifest:version=\"1.3\"><manifest:file-entry manifest:full-path=\"/\" manifest:media-type=\"{mimeType}\"/><manifest:file-entry manifest:full-path=\"content.xml\" manifest:media-type=\"text/xml\"/></manifest:manifest>");
        }
        return ms.ToArray();
    }
}
