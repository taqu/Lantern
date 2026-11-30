# Sample Documents

This directory contains fixtures for the Lantern document extraction tests.

## Office Fixtures

The integration tests use the checked-in copies.

| File | Format | Contains |
|------|--------|---------|
| sample.docx | DOCX | English/Japanese paragraphs, table |
| sample.xlsx | XLSX | TestData and Summary worksheets with sample cells |
| sample.pptx | PPTX | 4 slides with English/Japanese text |

## Manually Created (committed to repo)

| File | Format | Contains |
|------|--------|---------|
| sample.txt | Plain text | English + Japanese paragraphs |
| sample.html | HTML | Markup, table, Japanese text, script/comment noise |

## Required Manual Addition

### PDF (sample.pdf)

PDF binary files cannot be generated reliably in a cross-platform manner without external tools.
To create a test PDF:

1. Open `sample.txt` or `sample.html` in any browser.
2. Use "Print to PDF" (Ctrl+P -> Save as PDF).
3. Save as `samples/documents/sample.pdf`.
4. Verify the file contains **selectable text** (not a scanned image).

The PDF should contain these known verification strings:
- "Lantern is a lightweight"
- "full-text search platform"
- "全文検索" (Japanese, may not extract if rendered as image)

### Known PDF Limitations with Toxy/PdfPig

- Text-based PDFs: supported by PdfPig (bundled in Toxy 2.6.0)
- Scanned image PDFs: NOT supported (OCR is out of scope for v1.0)
- Password-protected PDFs: NOT supported

## Gitignore Note

The three Office fixtures listed above are tracked. Other generated Office
documents and PDFs in this directory are ignored.
