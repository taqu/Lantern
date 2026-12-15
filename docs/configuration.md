# Lantern configuration reference

[日本語](configuration.ja.md) · [Installation](INSTALL.md) · [Administration](administration.md)

## Loading and precedence

For settings read from `IConfiguration`, this is the order from lowest to highest priority.

1. ASP.NET Core host fallback, then content-root `appsettings.json` and
   `appsettings.{Environment}.json`, Development User Secrets, unprefixed
   environment variables and command-line configuration. The distribution removes
   the two source JSON files from `app/`. Launchers use `app/` as the working directory.
2. With `--portable`, Lantern then requires `config/appsettings.json` beside `app/`.
   Without that flag, Lantern adds `appsettings.Development.Local.json` in Development,
   or the resolved installation configuration if present in Production. It then adds the
   package-local configuration if present beside an `app/` directory, or the
   content-root `config/appsettings.json`. The Testing environment skips installation files
   unless `--portable` is explicit.
3. When package configuration is in use, missing search executable, search data, master-key
   and secret-store paths are filled from deployment resolution. A blank string in an existing
   setting can have different behavior from an omitted setting.

The late installation file wins over earlier providers for keys it defines. For example,
`SearchDiagnostics__Enabled=true` can override the source defaults, but a release template
already defines that key. Change just that key in `config/appsettings.json` and restart.
Where a key is absent from late files, use `__` for hierarchy and array indices
(`Mcp__AllowedIndexes__0`), or use a switch such as `--Meilisearch:Url=https://search.example.org`
on the executable. JSON objects merge by key across providers and array items merge by index.
Production uses no Development User Secrets. The two launchers generate the editable file from
`config/appsettings.example.json` before setup and keep it on later starts. A direct
`setup --portable` on an empty installation writes a smaller generated configuration instead.

Release configuration is read at startup with file watching disabled. Restart after changing it
or the process environment. In source runs the framework watches the default JSON files.
Only consumers that reevaluate configuration can pick up such changes. Changes to hosting,
storage, process and startup-validated settings should be applied with a restart. Invalid JSON,
unconvertible bound values and startup validation errors can prevent startup. Incorrect
embedding settings can disable embedding while keyword search continues, and managed
Meilisearch applies its configured startup failure policy.

## Paths and secrets

The installation root is the directory containing the launchers. With `--portable`, the
editable configuration stays in `config/` under that root. Default mutable data lives under
`data/lantern/`, `data/meilisearch/` and `secrets/`. Set the absolute
`LANTERN_STORAGE_ROOT` before initial setup, or use Windows `start-lantern.ps1 -DataRoot`
or Linux `start-lantern.sh --data-dir`. Linux also accepts `LANTERN_DATA_ROOT` in its
launcher. Existing explicit appsettings paths take precedence over computed defaults.

The optional installation-local `config/deployment.json` is read separately at startup.
`SchemaVersion` is integer `1`. `Deployment:Mode` is `Portable`, `Legacy`, or `Custom`
and defaults to `Portable`. `Deployment:StorageRoot` defaults to `"."` (installation root),
with relative values based on the installation root. `LANTERN_STORAGE_ROOT` takes precedence.
The optional `Deployment:Paths` strings below are relative to the resolved storage root,
or absolute. These settings apply on both platforms and require restart.

| Path key under `Deployment:Paths` | Relative default and purpose |
| --- | --- |
| `Configuration` | `config`, for the resolved non-portable configuration file |
| `Secrets` | `secrets`, secret files |
| `DataProtection` | `secrets/data-protection`, authentication key ring |
| `LanternDatabase` | `data/lantern`, directory containing `lantern.db` |
| `Meilisearch` | `data/meilisearch`, managed search storage |
| `Models` | `models`, model directory in the resolved layout |
| `Logs` | `logs`, log directory in the resolved layout |
| `Temp` | `temp`, temporary directory in the resolved layout |
| `Backups` | `backups`, backup directory in the resolved layout |
| `Runtime` | `runtime`, runtime directory in the resolved layout |

Without a storage override or an initialized portable configuration, Lantern can detect
legacy configuration at `%ProgramData%\Lantern\config\appsettings.json` on Windows or
`/etc/lantern/appsettings.json` on Linux. Use absolute paths for services. Relative
`Storage` paths use the content root, managed Meilisearch executable/data/master-key
paths and embedding model use the binary directory, and `SecretStore:Directory` and
`Meilisearch:ApiKeyFile` use the process working directory when relative. These
directories coincide under the package launchers.

Use setup to generate the managed master key. Lantern stores managed search and MCP
tokens separately from configuration. Startup provisions role keys using the master
key from `MeilisearchProcess:MasterKeyFile` or loads pre-provisioned role credentials
from the local secret store. This also applies to an external search instance.
`Meilisearch:ApiKeyFile` and `MEILI_API_KEY` are inputs to the legacy single-key
resolver. The current credential bootstrap does not call it. Windows protects
its stored secrets and Data Protection keys with user-scoped DPAPI. Linux secret
files are owner-only. Keep passwords and actual API keys out of JSON.

## Settings

Defaults are for a fresh Production package launched with the shipped template. Where
the template omits a key, the table gives the runtime fallback. `dynamic` means a
deployment-dependent path. Keys, types, defaults and examples are checked against the
template and application options during release qualification. All rows apply to Windows
and Linux, are optional unless their description states a condition, and require a restart
in a package. The examples column shows JSON values. Values in path examples are
placeholders. Credential filenames are not the credentials themselves. The only sensitive
values in the tables are the two password settings. Diagnostic switches may log
sensitive content when enabled.

For `ForwardedHeaders_Enabled`, leave the equivalent
`ASPNETCORE_FORWARDEDHEADERS_ENABLED` and `DOTNET_FORWARDEDHEADERS_ENABLED` switches
unset or false. See the HTTPS deployment guide for Kestrel endpoint, certificate and
reverse-proxy configuration. `Logging` and `Kestrel` are extensible ASP.NET Core sections.
[HTTPS deployment](security.md#https-deployment)

`Mcp:AllowedIndexes` defaults to the template's primary document index in a fresh
package and falls back to an empty list when omitted. It controls connection information
and Public-mode validation. The upstream Meilisearch credential sets the actual
index scope and document permissions. Lantern provisions the managed MCP key for
`lantern-*` with search, index metadata and document read permissions. The gateway
enforces access mode, client tokens, its HTTPS policy, body size and request timeout.
For per-client rate limits, use the reverse proxy. `MeilisearchProcess:Managed`
defaults to true in the release template and false when omitted. Without the template,
the embedding model option defaults to `resources/granite-embedding-97M-multilingual-r2.gguf`.
Direct setup can instead write an absolute model path under the installation root. Source
Development uses dev-specific index names, ports and logging, and enables embedding and
hybrid search through source configuration. Keep release deployments in Production.

Omit the distribution object or set it to null to disable score distribution calibration.
When supplying it, set both measured values. A null matching-passage ranking threshold
inherits the hybrid threshold. A null semantic-only threshold turns off that extra filter.
Re-crawl affected sources after changing chunking or activating hybrid search.

Administration cookies have a fixed 30-minute lifetime and use SameSite Strict. Crawler
profiles, categories and schedules live in SQLite and are configured in the admin UI.
There are no appsettings keys for these records, custom dictionaries or Meilisearch ranking
rules. Use the search engine's own settings for custom dictionaries.

### Hosting

| Key | Type | Default | Purpose | Values | Unit | Example |
| --- | --- | --- | --- | --- | --- | --- |
| `AllowedHosts` | string | `"*"` | Allowed host names for HTTP host filtering | Semicolon-delimited hosts or * | — | `"*"` |
| `Urls` | string | `"http://127.0.0.1:5000"` | Listener addresses when Kestrel has no explicit endpoints | Semicolon-delimited HTTP/HTTPS URLs | — | `"http://127.0.0.1:5000"` |

### Security

| Key | Type | Default | Purpose | Values | Unit | Example |
| --- | --- | --- | --- | --- | --- | --- |
| `Security:RequireHttps` | bool | `false` | Require HTTPS, secure cookies and HSTS | true, false | — | `true` |
| `Security:TrustedProxies` | string | `""` | Trust forwarded host transport and client IP information from these immediate proxy IPs | Comma-delimited individual IPs | — | `"127.0.0.1"` |

### Hosting

| Key | Type | Default | Purpose | Values | Unit | Example |
| --- | --- | --- | --- | --- | --- | --- |
| `ForwardedHeaders_Enabled` | bool | `false` | Automatic forwarded headers must be disabled for Lantern transport policy | false only | — | `false` |

### Storage

| Key | Type | Default | Purpose | Values | Unit | Example |
| --- | --- | --- | --- | --- | --- | --- |
| `Storage:DatabasePath` | string | `dynamic` | SQLite database file | File path outside web root | — | `"data/lantern/lantern.db"` |
| `Storage:DataProtectionKeysPath` | string | `dynamic` | Cookie and antiforgery key ring directory | Directory outside web root | — | `"secrets/data-protection"` |

### SecretStore

| Key | Type | Default | Purpose | Values | Unit | Example |
| --- | --- | --- | --- | --- | --- | --- |
| `SecretStore:Directory` | string | `dynamic` | Directory for search and MCP credentials | Directory path | — | `"../secrets"` |

### Meilisearch

| Key | Type | Default | Purpose | Values | Unit | Example |
| --- | --- | --- | --- | --- | --- | --- |
| `Meilisearch:Url` | string | `"http://127.0.0.1:7700"` | Search server endpoint | Absolute HTTP/HTTPS URL | — | `"http://127.0.0.1:7700"` |
| `Meilisearch:ApiKeyFile` | string | `""` | Legacy single-key resolver only. Current startup uses role keys | Path or empty | — | `"../private/search.key"` |
| `Meilisearch:IndexName` | string | `"lantern-documents"` | Primary document index UID | Index UID | — | `"lantern-documents"` |
| `Meilisearch:MaxDocumentsPerBatch` | int | `100` | Largest indexing batch by document count | Positive recommended | — | `100` |
| `Meilisearch:MaxPayloadBytesPerBatch` | int | `4194304` | Largest indexing batch payload | Positive recommended | bytes | `4194304` |
| `Meilisearch:TaskTimeoutSeconds` | int | `60` | Deadline for index setup and synchronous maintenance tasks | > 0 | seconds | `60` |
| `Meilisearch:CrawlTaskNoProgressTimeoutSeconds` | int | `6000` | Observation limit for an idle scheduler with pending work or an active indexing batch whose stage and counters stay unchanged. The task UID is retained for reconciliation | > 0 | seconds | `900` |
| `Meilisearch:CrawlTaskUnobservableTimeoutSeconds` | int | `7200` | Observation limit when the relevant scheduler or batch cannot show progress, including when Meilisearch is waiting on embedding requests | > 0 | seconds | `1800` |
| `Meilisearch:CrawlTaskOutageTimeoutSeconds` | int | `60` | Limit for consecutive crawl task API communication failures. A task whose outcome is unknown remains recoverable | > 0 | seconds | `60` |
| `Meilisearch:TaskPollIntervalMilliseconds` | int | `500` | Delay between task status requests | Positive recommended | ms | `500` |
| `Meilisearch:TaskReconciliationIntervalSeconds` | int | `30` | Delay between checks for pending indexing tasks | Positive recommended | seconds | `30` |
| `Meilisearch:HttpRequestTimeoutSeconds` | int | `100` | Overall search client HTTP timeout | Positive recommended | seconds | `100` |
| `Meilisearch:ConnectTimeoutSeconds` | int | `10` | Search client connection timeout | Positive recommended | seconds | `10` |

### MeilisearchProcess

| Key | Type | Default | Purpose | Values | Unit | Example |
| --- | --- | --- | --- | --- | --- | --- |
| `MeilisearchProcess:Managed` | bool | `true` | Launch and supervise the bundled search engine | true, false | — | `false` |
| `MeilisearchProcess:ExecutablePath` | string | `dynamic` | Managed search executable | Executable path | — | `"../bin/meilisearch/meilisearch"` |
| `MeilisearchProcess:DataDirectory` | string | `dynamic` | Managed search database directory | Directory path | — | `"../data/meilisearch"` |
| `MeilisearchProcess:MasterKeyFile` | string | `dynamic` | Managed master key file, protected by DPAPI on Windows | File path | — | `"../secrets/meili-master-key.txt"` |
| `MeilisearchProcess:BindAddress` | string | `"127.0.0.1"` | Managed search listener IP | IPv4 or IPv6 address | — | `"127.0.0.1"` |
| `MeilisearchProcess:Port` | int | `7700` | Managed search port, which must match the search URL | 1–65535 | — | `7700` |
| `MeilisearchProcess:StartupTimeoutSeconds` | int | `60` | Readiness deadline per startup attempt | > 0 | seconds | `60` |
| `MeilisearchProcess:MaxRestartAttempts` | int | `3` | Separate startup and runtime retry budgets | ≥ 0 | — | `3` |
| `MeilisearchProcess:RestartDelaySeconds` | int | `5` | Delay between managed process retries | ≥ 0 | seconds | `5` |
| `MeilisearchProcess:FailOnStartupError` | bool | `true` | Terminate on unrecoverable managed startup failure | true, false | — | `false` |
| `MeilisearchProcess:AllowedIpNetworks` | string | `"127.0.0.0/8"` | Allowed networks in Meilisearch's outbound IP policy | CIDR list or empty | — | `"127.0.0.0/8"` |

### Embedding

| Key | Type | Default | Purpose | Values | Unit | Example |
| --- | --- | --- | --- | --- | --- | --- |
| `Embedding:Enabled` | bool | `false` | Run the local embedding service | true, false | — | `true` |
| `Embedding:ModelPath` | string | `"../models/granite-embedding-97M-multilingual-r2.gguf"` | GGUF model for local inference | Nonempty GGUF path | — | `"../models/granite-embedding-97M-multilingual-r2.gguf"` |
| `Embedding:ListenAddress` | string | `"127.0.0.1"` | Embedding service listening host | Hostname or IP | — | `"127.0.0.1"` |
| `Embedding:Port` | int | `7701` | Embedding service HTTP port | 1–65535 | — | `7701` |
| `Embedding:ContextSize` | uint | `4096` | Model context window | > 0 | — | `4096` |
| `Embedding:Threads` | int | `4` | Native inference threads | > 0 | — | `4` |
| `Embedding:InferenceWorkers` | int | `1` | Reserved worker-count setting. The host starts one worker | Positive count | — | `1` |
| `Embedding:QueueCapacity` | int | `32` | Maximum waiting inference requests | > 0 | — | `32` |
| `Embedding:RequestTimeoutSeconds` | int | `60` | Response deadline once native inference starts. Queue admission and inference queue waiting are governed by the caller's HTTP connection | > 0 | seconds | `60` |

### Chunking

| Key | Type | Default | Purpose | Values | Unit | Example |
| --- | --- | --- | --- | --- | --- | --- |
| `Chunking:TargetTokens` | int | `512` | Preferred passage size | Positive recommended | tokens | `512` |
| `Chunking:MaxTokens` | int | `768` | Passage size cap | Positive recommended | tokens | `768` |
| `Chunking:OverlapTokens` | int | `64` | Reserved overlap setting. Current chunkers do not read it | ≥ 0 | tokens | `64` |

### HybridSearch

| Key | Type | Default | Purpose | Values | Unit | Example |
| --- | --- | --- | --- | --- | --- | --- |
| `HybridSearch:Enabled` | bool | `false` | Enable hybrid search over the chunk index | true, false | — | `true` |
| `HybridSearch:EmbedderName` | string | `"lantern-granite"` | Meilisearch embedder identifier | Nonempty name | — | `"lantern-granite"` |
| `HybridSearch:ChunkIndexName` | string | `"lantern-chunks"` | Passage index UID | Index UID | — | `"lantern-chunks"` |
| `HybridSearch:SemanticRatio` | double | `0.5` | Weight for semantic retrieval, from keyword-only to semantic-only | 0–1 | — | `0.5` |
| `HybridSearch:RankingScoreThreshold` | double | `0.6` | Minimum accepted hybrid ranking score | 0–1 | — | `0.6` |
| `HybridSearch:LogRankingScores` | bool | `false` | Write individual ranking scores to diagnostics | true, false | — | `true` |
| `HybridSearch:MinChunkContentCharacters` | int | `0` | Skip chunks whose content is shorter than this threshold | ≥ 0 | characters | `0` |
| `HybridSearch:Distribution:Mean` | double | `null` | Measured mean cosine similarity for unrelated document pairs | 0–1 | — | `0.48` |
| `HybridSearch:Distribution:Sigma` | double | `null` | Measured standard deviation for that distribution | > 0 and ≤ 1 | — | `0.06` |

### SearchDiagnostics

| Key | Type | Default | Purpose | Values | Unit | Example |
| --- | --- | --- | --- | --- | --- | --- |
| `SearchDiagnostics:Enabled` | bool | `false` | Enable administrator search diagnostics | true, false | — | `true` |

### DocumentExtraction

| Key | Type | Default | Purpose | Values | Unit | Example |
| --- | --- | --- | --- | --- | --- | --- |
| `DocumentExtraction:MaxFileSizeMB` | int | `100` | Largest file accepted for content extraction | Positive recommended | MiB | `100` |
| `DocumentExtraction:MaxExtractedCharacters` | int | `5000000` | Cap on extracted text | Positive recommended | characters | `5000000` |
| `DocumentExtraction:TimeoutSeconds` | int | `60` | Reserved timeout. Extraction uses caller cancellation | Positive recommended | seconds | `60` |
| `DocumentExtraction:MaxConcurrentExtractions` | int | `2` | Concurrent extraction limit | Positive recommended | — | `2` |

### DocumentAccess

| Key | Type | Default | Purpose | Values | Unit | Example |
| --- | --- | --- | --- | --- | --- | --- |
| `DocumentAccess:Enabled` | bool | `false` | Enable the endpoints serving original files | true, false | — | `true` |
| `DocumentAccess:AllowInlinePreview` | bool | `true` | Allow presenting files inline | true, false | — | `false` |
| `DocumentAccess:AllowDownload` | bool | `true` | Allow original file downloads | true, false | — | `false` |

### DocumentPreview

| Key | Type | Default | Purpose | Values | Unit | Example |
| --- | --- | --- | --- | --- | --- | --- |
| `DocumentPreview:Enabled` | bool | `true` | Enable previews on search results | true, false | — | `false` |
| `DocumentPreview:AllowNativePreview` | bool | `true` | Allow browser-native PDF and image preview with document access | true, false | — | `false` |
| `DocumentPreview:AllowExtractedTextPreview` | bool | `true` | Show extracted text previews | true, false | — | `false` |
| `DocumentPreview:AllowWebContentPreview` | bool | `false` | Allow previews of indexed web content | true, false | — | `true` |
| `DocumentPreview:InitialSectionCount` | int | `3` | Sections displayed when a preview opens | 1–MaxSectionsPerRequest | — | `3` |
| `DocumentPreview:MaxSectionsPerRequest` | int | `10` | Cap on fetched sections | 1–50 | — | `10` |
| `DocumentPreview:MaxCharactersPerResponse` | int | `50000` | Cap on preview response text | 1000–1000000 | — | `50000` |

### MatchingPassages

| Key | Type | Default | Purpose | Values | Unit | Example |
| --- | --- | --- | --- | --- | --- | --- |
| `MatchingPassages:Enabled` | bool | `true` | Enable matched passage retrieval | true, false | — | `false` |
| `MatchingPassages:InitialPassageCount` | int | `3` | Passages shown initially | 1–MaxPassagesPerDocument | — | `3` |
| `MatchingPassages:MaxPassagesPerDocument` | int | `10` | Maximum passages returned for a document | 1–50 | — | `10` |
| `MatchingPassages:CandidateLimit` | int | `30` | Candidates examined per document | MaxPassagesPerDocument–200 | — | `30` |
| `MatchingPassages:RankingScoreThreshold` | double? | `null` | Optional stricter score floor than the hybrid threshold | 0–1 or null | — | `0.7` |
| `MatchingPassages:SemanticOnlyThreshold` | double? | `0.86` | Minimum score for passages with no keyword match | 0–1 or null | — | `0.86` |
| `MatchingPassages:OverlapThreshold` | double | `0.7` | Overlap ratio above which to merge or drop passages | > 0 and ≤ 1 | — | `0.7` |
| `MatchingPassages:MaxSnippetCharacters` | int | `600` | Maximum snippet length | 100–5000 | characters | `600` |
| `MatchingPassages:MaxResponseCharacters` | int | `10000` | Combined passage text budget | MaxSnippetCharacters–200000 | characters | `10000` |

### SimilarDocuments

| Key | Type | Default | Purpose | Values | Unit | Example |
| --- | --- | --- | --- | --- | --- | --- |
| `SimilarDocuments:Enabled` | bool | `true` | Enable related documents | true, false | — | `false` |
| `SimilarDocuments:PassageSimilarityEnabled` | bool | `true` | Use passage similarity in hybrid mode | true, false | — | `false` |
| `SimilarDocuments:DocumentSimilarityEnabled` | bool | `true` | Use document-level similarity | true, false | — | `false` |
| `SimilarDocuments:RankingScoreThreshold` | double | `0.75` | Minimum similar-document ranking score | 0–1 | — | `0.75` |
| `SimilarDocuments:CandidateLimitPerSource` | int | `50` | Candidate cap per similarity source | 5–200 | — | `50` |
| `SimilarDocuments:InitialResultCount` | int | `5` | Initially shown related results | 1–MaxResults | — | `5` |
| `SimilarDocuments:MaxResults` | int | `10` | Maximum similar results | 1–50 | — | `10` |
| `SimilarDocuments:MaxSourceChunks` | int | `3` | Maximum query chunks from the source | 1–10 | — | `3` |
| `SimilarDocuments:MaxConcurrentSourceQueries` | int | `2` | Parallel similarity queries | 1–5 | — | `2` |
| `SimilarDocuments:AllowCrossCategoryDiscovery` | bool | `true` | Reserved category switch. Current retrieval does not read it | true, false | — | `false` |
| `SimilarDocuments:RequestTimeoutMilliseconds` | int | `5000` | Similarity request deadline | 500–30000 | ms | `5000` |
| `SimilarDocuments:MaxSnippetCharacters` | int | `600` | Related result snippet cap | 100–5000 | characters | `600` |
| `SimilarDocuments:Aggregation:Method` | string | `"ReciprocalRankFusion"` | Combine ranked lists by reciprocal rank or maximum score | ReciprocalRankFusion, MaxScore | — | `"ReciprocalRankFusion"` |
| `SimilarDocuments:Aggregation:RrfK` | int | `60` | Reciprocal rank fusion constant | 1–1000 | — | `60` |

### DesktopIntegration

| Key | Type | Default | Purpose | Values | Unit | Example |
| --- | --- | --- | --- | --- | --- | --- |
| `DesktopIntegration:Enabled` | bool | `false` | Enable Desktop Helper actions | true, false | — | `true` |
| `DesktopIntegration:ServerId` | string | `"lantern"` | Identifier registered with the Desktop Helper | 1–40 chars [a-z0-9-] | — | `"lantern"` |
| `DesktopIntegration:AllowAnonymousLaunchTickets` | bool | `false` | Allow ticket issuance to unsigned-in users | true, false | — | `true` |
| `DesktopIntegration:AllowOpenOriginal` | bool | `true` | Allow opening the original file | true, false | — | `false` |
| `DesktopIntegration:AllowRevealFile` | bool | `true` | Allow revealing a file in its folder | true, false | — | `false` |
| `DesktopIntegration:AllowOpenDirectory` | bool | `true` | Allow opening the containing directory | true, false | — | `false` |
| `DesktopIntegration:AllowOpenInEditor` | bool | `true` | Allow opening in the configured editor | true, false | — | `false` |
| `DesktopIntegration:LaunchTicketLifetimeSeconds` | int | `60` | Validity of Desktop Helper tickets | 10–300 | seconds | `60` |
| `DesktopIntegration:MaxOutstandingTickets` | int | `1024` | Cap on outstanding tickets | 1–100000 | — | `1024` |
| `DesktopIntegration:RateLimiting:Enabled` | bool | `true` | Enable ticket endpoint rate limiting | true, false | — | `false` |
| `DesktopIntegration:RateLimiting:RequestsPerMinute` | int | `30` | Ticket requests per client per minute | 1–10000 | requests/minute | `30` |

### Search

| Key | Type | Default | Purpose | Values | Unit | Example |
| --- | --- | --- | --- | --- | --- | --- |
| `Search:Assistance:Enabled` | bool | `true` | Master switch for interactive search assistance | true, false | — | `false` |
| `Search:Assistance:Autocomplete:Enabled` | bool | `true` | Show query completions | true, false | — | `false` |
| `Search:Assistance:Autocomplete:MinimumQueryLength` | int | `2` | Minimum input length for suggestions | 1–20 | characters | `2` |
| `Search:Assistance:Autocomplete:DebounceMilliseconds` | int | `200` | Pause before sending an autocomplete request | 50–2000 | ms | `200` |
| `Search:Assistance:Autocomplete:CandidateLimit` | int | `30` | Autocomplete candidates examined | 1–100 | — | `30` |
| `Search:Assistance:Autocomplete:MaxSuggestions` | int | `8` | Maximum suggestions sent to the UI | 1–50 | — | `8` |
| `Search:Assistance:Autocomplete:RequestTimeoutMilliseconds` | int | `1500` | Autocomplete deadline | 100–10000 | ms | `1500` |
| `Search:Assistance:Autocomplete:MaxQueryCharacters` | int | `512` | Longest input accepted for autocomplete | 1–2000 | characters | `512` |
| `Search:Assistance:History:Allowed` | bool | `true` | Allow local browser history for search | true, false | — | `false` |
| `Search:Assistance:History:DefaultEnabled` | bool | `false` | Initial history preference for new browsers | true, false | — | `true` |
| `Search:Assistance:History:MaxEntries` | int | `50` | Maximum stored history entries | 0–500 | — | `50` |
| `Search:Assistance:History:MaxVisibleEntries` | int | `5` | Maximum history entries displayed | 0–50 | — | `5` |
| `Search:Assistance:History:RetentionDays` | int | `90` | Expire browser history entries after this period | 1–3650 | days | `90` |
| `Search:Assistance:SpellingSuggestions:Enabled` | bool | `false` | Reserved spelling suggestion switch | true, false | — | `true` |
| `Search:Assistance:ZeroResultAssistance:Enabled` | bool | `true` | Offer assistance when no results are found | true, false | — | `false` |

### FileCrawling

| Key | Type | Default | Purpose | Values | Unit | Example |
| --- | --- | --- | --- | --- | --- | --- |
| `FileCrawling:QueueCapacity` | int | `32` | Bounded file crawler work queue | Positive recommended | — | `32` |
| `FileCrawling:HybridReadinessTimeoutSeconds` | int | `90` | No-progress window while waiting for local embedder setup. Submitted REST embedder settings and crawl indexing tasks use the Meilisearch task progress monitor | > 0 | seconds | `90` |
| `FileCrawling:FollowDirectoryLinks` | bool | `false` | Reserved link traversal switch. Directory enumeration applies its existing link policy | true, false | — | `true` |

### WebCrawling

| Key | Type | Default | Purpose | Values | Unit | Example |
| --- | --- | --- | --- | --- | --- | --- |
| `WebCrawling:RequestTimeoutSeconds` | int | `30` | Deadline of a web crawl request | Positive recommended | seconds | `30` |
| `WebCrawling:MaximumRedirects` | int | `5` | Redirect limit per request | ≥ 0 | — | `5` |
| `WebCrawling:MaximumHtmlSizeMB` | int | `10` | Reserved response size field. The crawler uses its profile size limit | Positive recommended | MiB | `10` |
| `WebCrawling:MaximumPendingUrls` | int | `100000` | Reserved pending URL limit | Positive recommended | — | `100000` |
| `WebCrawling:UserAgent` | string | `"LanternCrawler/0.8 (+https://github.com/lantern)"` | User agent sent by the web crawler | HTTP user-agent | — | `"LanternCrawler/0.8 (+https://github.com/lantern)"` |
| `WebCrawling:RobotsRefreshHours` | int | `24` | Reserved refresh field. The robots cache uses a fixed 24 hours | Positive recommended | hours | `24` |

### CrawlerJobs

| Key | Type | Default | Purpose | Values | Unit | Example |
| --- | --- | --- | --- | --- | --- | --- |
| `CrawlerJobs:MaximumConcurrentJobs` | int | `2` | Maximum simultaneously executing jobs | Positive recommended | — | `2` |
| `CrawlerJobs:QueueCapacity` | int | `32` | Reserved job queue capacity. The dispatcher polls persisted jobs | Positive recommended | — | `32` |
| `CrawlerJobs:DispatcherPollIntervalSeconds` | int | `2` | Interval between pending-job scans | Positive recommended | seconds | `2` |
| `CrawlerJobs:ProgressPersistenceIntervalSeconds` | int | `5` | Reserved interval for progress persistence | Positive recommended | seconds | `5` |
| `CrawlerJobs:HistoryRetentionDays` | int | `90` | Retention of completed job records | Positive recommended | days | `90` |
| `CrawlerJobs:EventRetentionDays` | int | `30` | Retention of job events | Positive recommended | days | `30` |
| `CrawlerJobs:BackoffBaseSeconds` | double | `1` | Initial crawler retry backoff | Positive recommended | seconds | `1` |

### Mcp

| Key | Type | Default | Purpose | Values | Unit | Example |
| --- | --- | --- | --- | --- | --- | --- |
| `Mcp:AccessMode` | enum | `"Disabled"` | Disable the gateway or accept a valid public/restricted token | Disabled, Public, Restricted | — | `"Disabled"` |
| `Mcp:ExposeConnectionInfo` | bool | `true` | Show connection information to anonymous visitors in Public mode | true, false | — | `false` |
| `Mcp:AllowAnonymousKeyDisclosure` | bool | `false` | Allow anonymous retrieval of the public token in Public mode | true, false | — | `true` |
| `Mcp:AllowedIndexes` | string[] | `["lantern-documents"]` | Index UIDs shown in connection info. Public mode requires at least one. Upstream credentials determine access | Index UIDs without wildcards | — | `["lantern-documents"]` |
| `Mcp:AllowDocumentRead` | bool | `true` | Displayed as a capability hint. The upstream credential determines document access | true, false | — | `false` |
| `Mcp:ExternalBaseUrl` | string | `""` | Advertised base URL for connection examples | Absolute HTTP/HTTPS URL or empty | — | `""` |
| `Mcp:Security:RequireHttpsForRemoteClients` | bool | `true` | Require HTTPS from non-local MCP clients | true, false | — | `false` |
| `Mcp:RateLimiting:Enabled` | bool | `true` | Displayed in administration. The gateway does not enforce it | true, false | — | `false` |
| `Mcp:RateLimiting:RequestsPerMinute` | int | `60` | Displayed request limit. The gateway does not enforce it | Positive recommended | requests/minute | `60` |
| `Mcp:RateLimiting:MaxConcurrentRequests` | int | `4` | Displayed concurrency limit. The gateway does not enforce it | Positive recommended | — | `4` |
| `Mcp:Limits:MaxRequestBodyBytes` | int | `262144` | Maximum MCP request body size | Positive recommended | bytes | `262144` |
| `Mcp:Limits:MaxSearchResultsPerQuery` | int | `50` | Validated setting. The gateway does not impose a result count | 1–1000 | — | `50` |
| `Mcp:Limits:MaxQueriesPerRequest` | int | `5` | Validated setting. The gateway does not count queries per request | 1–50 | — | `5` |
| `Mcp:Limits:RequestTimeoutSeconds` | int | `30` | Gateway request deadline | 5–300 | seconds | `30` |
| `Mcp:Diagnostics:EnableAuditLogging` | bool | `true` | Write MCP audit events | true, false | — | `false` |
| `Mcp:Diagnostics:LogQueryText` | bool | `false` | Reserved query logging switch. The gateway does not log query text through it | true, false | — | `true` |

### Hosting

| Key | Type | Default | Purpose | Values | Unit | Example |
| --- | --- | --- | --- | --- | --- | --- |
| `DevAdmin:Username` | string | `null` | Initial administrator name, used only in Development | 1–80 chars | — | `"local-admin"` |
| `DevAdmin:Password` | string | `null` | Initial administrator password, used only in Development | 5–128 chars | — | `"replace-this-dev-password"` |
| `LANTERN_ADMIN_USERNAME` | string | `null` | Initial administrator name when supplied non-interactively | 1–80 chars | — | `"local-admin"` |
| `LANTERN_ADMIN_PASSWORD` | string | `null` | Initial administrator password when supplied non-interactively | 5–128 chars | — | `"replace-this-password"` |

### Logging

| Key | Type | Default | Purpose | Values | Unit | Example |
| --- | --- | --- | --- | --- | --- | --- |
| `Logging:LogLevel:Default` | string | `"Warning"` | Default logging threshold | Logging level | — | `"Information"` |
| `Logging:LogLevel:Microsoft.AspNetCore` | string | `"Warning"` | Framework logging threshold | Logging level | — | `"Warning"` |

## Deployment examples

Merge each example's keys into `config/appsettings.json` before starting or restarting.
The default uses the shipped template without edits. Substitute your domains and paths.
The LAN example assumes a trusted TLS-terminating proxy on the same host with access
restricted at the proxy or firewall. Provision the GGUF before using the hybrid example.
Stop both processes before relocating existing data.

### Default standalone

```json
{}
```

### Keyword only

```json
{
  "Embedding": {
    "Enabled": false
  },
  "HybridSearch": {
    "Enabled": false
  }
}
```

### Hybrid with local embedding

```json
{
  "Embedding": {
    "Enabled": true,
    "ModelPath": "../models/granite-embedding-97M-multilingual-r2.gguf"
  },
  "HybridSearch": {
    "Enabled": true
  }
}
```

### Large collections

```json
{
  "Meilisearch": {
    "MaxDocumentsPerBatch": 50,
    "MaxPayloadBytesPerBatch": 2097152,
    "TaskTimeoutSeconds": 120
  },
  "CrawlerJobs": {
    "MaximumConcurrentJobs": 1
  }
}
```

### External Meilisearch

```json
{
  "MeilisearchProcess": {
    "Managed": false,
    "MasterKeyFile": "../secrets/meili-master-key.txt"
  },
  "Meilisearch": {
    "Url": "https://search.example.org"
  }
}
```

Replace the host and provision a master-key file under the Lantern account, in Lantern's
platform-specific secret format. The key must match the external server. A generated
Lantern master key can be configured on the external server, or the operator can
provision the required role credentials in Lantern's secret store.

### Restricted LAN through a local TLS proxy

```json
{
  "Urls": "http://127.0.0.1:5000",
  "AllowedHosts": "lantern.example.org",
  "Security": {
    "RequireHttps": true,
    "TrustedProxies": "127.0.0.1"
  }
}
```

### Temporary diagnostic logging

```json
{
  "Logging": {
    "LogLevel": {
      "Lantern": "Debug",
      "Microsoft.AspNetCore": "Warning"
    }
  }
}
```

### Explicit Windows storage paths

```json
{
  "Storage": {
    "DatabasePath": "E:\\Lantern データ\\database\\lantern.db",
    "DataProtectionKeysPath": "E:\\Lantern データ\\keys"
  },
  "SecretStore": {
    "Directory": "E:\\Lantern データ\\secrets"
  },
  "MeilisearchProcess": {
    "DataDirectory": "E:\\Lantern データ\\meilisearch",
    "MasterKeyFile": "E:\\Lantern データ\\secrets\\meili-master-key.txt"
  }
}
```

To choose a custom data directory at first launch, run one of these commands from the installation root.

```powershell
.\start-lantern.ps1 -DataRoot 'E:\Lantern データ'
```

```bash
./start-lantern.sh --data-dir '/srv/Lantern データ'
```

The legacy non-interactive `--admin-reset` command consumes
`LANTERN_ADMIN_RESET_PASSWORD`. `LANTERN_DEV_RESET_ADMIN=1` is for Development.
`ASPNETCORE_ENVIRONMENT` and `DOTNET_ENVIRONMENT` select the host environment.
The inventory check replaces a standalone JSON Schema. Option classes alone cannot
express provider precedence, dynamic deployment defaults, code-based validation, or
the open-ended framework sections.
