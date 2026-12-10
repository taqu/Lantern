# Lantern

Self-hosted full-text and hybrid search platform for Windows and Linux.

Lantern crawls local files and web pages, extracts their content, and makes them
searchable through a browser-based interface. It supports keyword search and optional
local AI-powered semantic search — entirely offline, with no cloud dependencies.

---

## Features

- Incremental file and web crawlers
- Full-text keyword search (Meilisearch)
- Hybrid search — keyword + local semantic embeddings (Granite 97M)
- Administrator-managed search categories
- [Document preview](docs/document-preview.md) from authorized Keyword and Hybrid results, with native PDF and image views and indexed text
- Document extraction: PDF, DOCX, XLSX, PPTX, legacy DOC/XLS/PPT (Office 97–2003), OpenDocument ODT/ODS/ODP (plus OTT/OTS/OTP templates), HTML, plain text
- Windows Service support
- Offline operation — no internet required after installation

---

## Quick Start

1. Extract `Lantern-<version>-win-x64.zip` to a directory of your choice.

2. Open PowerShell in the extracted directory.

3. Start Lantern (no elevation required):

   ```powershell
   .\start-lantern.ps1
   ```

4. On first launch, create the administrator account when prompted.

5. Open the URL displayed by Lantern in your browser.

On first launch, the startup script copies the release template
`config/appsettings.example.json` to `config/appsettings.json`. Edit
`config/appsettings.json` to customize your installation. Later launches and
template updates leave your saved settings intact.

Release packages run in `Production` by default. The default loopback HTTP
listener is for local use. Configure HTTPS before opening network access.

On Linux, verify and extract the tarball, then run `./start-lantern.sh` from the
extracted directory. See the [installation guide](docs/INSTALL.md) for both platforms
and service setup. The [release documentation index](docs/README.md) is included in the archive.
[日本語のクイックスタートと運用ガイド](docs/deployment.ja.md)

---

## Documentation

| Document | Description |
|----------|-------------|
| [INSTALL.md](docs/INSTALL.md) | Installation and first-run |
| [development.md](docs/development.md) | Developer guide |
| [administration.md](docs/administration.md) | Administrator reference |
| [operations.md](docs/operations.md) | Operations reference |
| [Backup and recovery](docs/backup-recovery.md) / [日本語](docs/backup-recovery.ja.md) | Backup and restore |
| [Configuration](docs/configuration.md) / [日本語](docs/configuration.ja.md) | Settings, precedence and deployment examples |
| [security.md](docs/security.md) | Security model |
| [Document preview](docs/document-preview.md) / [日本語](docs/document-preview.ja.md) | Previewing search results, access requirements, configuration |
| [Source locations](docs/source-locations.md) / [日本語](docs/source-locations.ja.md) | Pages, slides, worksheet ranges, lines and sections of search results; refreshing older indexes |
| [Matching passages](docs/matching-passages.md) / [日本語](docs/matching-passages.ja.md) | Expanding a result into its other relevant passages; policy, limits, access |
| [Desktop Helper](docs/desktop-helper.md) / [日本語](docs/desktop-helper.ja.md) | Optional per-user helper: open originals, reveal in folder, open in VS Code |
| [Desktop integration](docs/desktop-integration.md) / [日本語](docs/desktop-integration.ja.md) | Administrator setup, authorization and launch-ticket protocol |
| [Passage retrieval](docs/passage-retrieval.md) / [日本語](docs/passage-retrieval.ja.md) | Developer reference: document-scoped search, query vector reuse, deduplication |
| [Source location model](docs/source-location-model.md) / [日本語](docs/source-location-model.ja.md) | Developer reference: location model, provenance, index fields, migration |
| [deployment.ja.md](docs/deployment.ja.md) | インストール、管理、HTTPS、トラブルシューティング |
| [dependencies.md](docs/dependencies.md) | Third-party components and licenses |
| [Release](docs/release.md) / [日本語](docs/release.ja.md) | Building and verifying release packages |

---

## System Requirements

- Windows 10 x64 (build 1903+) or Windows 11 x64
- Linux x64
- 2 GB RAM minimum (4 GB recommended with embedding)
- 2 GB disk (plus ~200 MB for the Granite model if using hybrid search)
- No Docker, Java, Node.js, or separately installed .NET runtime required

---

## Components

| Component | Version | License |
|-----------|---------|---------|
| .NET | 10 (self-contained) | MIT |
| Meilisearch Community Edition | 1.57.0 | MIT |
| LlamaPure | 1.0.7 | MIT |
| IBM Granite Embedding 97M | R2 | Apache 2.0 |

See [dependencies.md](docs/dependencies.md) for full component versions and license information.
