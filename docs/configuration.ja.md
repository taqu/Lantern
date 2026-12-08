# Lantern 設定リファレンス

サポートされているすべての設定オプションをここに記載します。リリースパッケージには
同じデフォルト値を含む `config/appsettings.example.json` が含まれています。

英語の完全なリファレンスは [configuration.md](configuration.md) を参照してください。

## 設定ファイルの場所

Lantern は以下のソースを優先度の低い順に読み込みます（後のソースが優先されます）：

1. `app/appsettings.json` — 組み込みの本番デフォルト値
2. `config/deployment.json` — デプロイメントレイアウト（`Lantern.Web setup` が生成）
3. `config/appsettings.json` — `Lantern.Web setup` が初回起動時に生成
4. 環境固有のファイル（例：開発環境の `appsettings.Development.json`）
5. 環境変数（階層区切りに `__`、例：`Meilisearch__Url`）

`config/appsettings.json` の変更はアプリケーションの再起動が必要です。
`app/appsettings.json` を直接編集しないでください。アップグレード時に上書きされます。

## パスの解決

設定中の相対パスは、アプリケーションのコンテンツルート
（`Lantern.Web.exe` / `Lantern.Web` があるディレクトリ）を基準に解決されます。

ポータブルインストールでは、すべての永続データはインストールディレクトリ内に保存されます：

```
<インストールディレクトリ>/
  config/appsettings.json         ← 設定ファイル
  secrets/meili-master-key.txt    ← Meilisearch マスターキー（Windows では DPAPI で保護）
  secrets/data-protection/        ← ASP.NET Core データ保護キー
  data/lantern/lantern.db         ← SQLite データベース
  data/meilisearch/               ← Meilisearch インデックスデータ
  models/                         ← 埋め込みモデル（オプション）
```

`LANTERN_STORAGE_ROOT` 環境変数、または `start-lantern.ps1 -DataRoot <パス>` で
ストレージルートを上書きできます。

## シークレット管理

センシティブな値（Meilisearch キー、セッションキー）は `appsettings.json` ではなく
`secrets/` ディレクトリに保存されます。Windows では DPAPI で暗号化され、Linux では
ディレクトリのパーミッションが `700`、ファイルが `600` に制限されます。

`appsettings.json` に認証情報を直接記述しないでください。

---

## 主要な設定セクション

### セキュリティ — `Security`

| キー | 型 | デフォルト |
|---|---|---|
| `Security:RequireHttps` | bool | `false` |
| `Security:TrustedProxies` | string | `""` |

`RequireHttps` を `true` にすると HTTP リクエストを拒否し、HTTPS 専用の Cookie と
HSTS を有効にします。TLS を終端するリバースプロキシの背後か、Kestrel HTTPS エンドポイントを
設定している場合のみ `true` にしてください。

### Meilisearch — `Meilisearch`

| キー | 型 | デフォルト |
|---|---|---|
| `Meilisearch:Url` | string | `"http://127.0.0.1:7700"` |
| `Meilisearch:ApiKeyFile` | string | `""` |
| `Meilisearch:IndexName` | string | `"lantern-documents"` |
| `Meilisearch:MaxDocumentsPerBatch` | int | `100` |
| `Meilisearch:MaxPayloadBytesPerBatch` | int | `4194304`（4 MB） |
| `Meilisearch:TaskTimeoutSeconds` | int | `60` |

### Meilisearch プロセス — `MeilisearchProcess`

| キー | 型 | デフォルト |
|---|---|---|
| `MeilisearchProcess:Managed` | bool | `false` |
| `MeilisearchProcess:ExecutablePath` | string | `"bin/meilisearch/meilisearch"` |
| `MeilisearchProcess:DataDirectory` | string | `""` |
| `MeilisearchProcess:BindAddress` | string | `"127.0.0.1"` |
| `MeilisearchProcess:Port` | int | `7700` |
| `MeilisearchProcess:MasterKeyFile` | string | `""` |
| `MeilisearchProcess:StartupTimeoutSeconds` | int | `60` |
| `MeilisearchProcess:MaxRestartAttempts` | int | `3` |
| `MeilisearchProcess:RestartDelaySeconds` | int | `5` |
| `MeilisearchProcess:FailOnStartupError` | bool | `true` |
| `MeilisearchProcess:AllowedIpNetworks` | string | `"127.0.0.0/8"` |

`Managed` を `true` にすると Lantern が Meilisearch プロセスを管理します。
`Lantern.Web setup` によるパッケージインストールでは自動的に `true` に設定されます。

### 埋め込みサーバー — `Embedding`

| キー | 型 | デフォルト |
|---|---|---|
| `Embedding:Enabled` | bool | `false` |
| `Embedding:ModelPath` | string | `"models/granite-embedding-97M-multilingual-r2.gguf"` |
| `Embedding:ListenAddress` | string | `"127.0.0.1"` |
| `Embedding:Port` | int | `7701` |
| `Embedding:ContextSize` | uint | `4096` |
| `Embedding:Threads` | int | `4` |
| `Embedding:InferenceWorkers` | int | `1` |
| `Embedding:QueueCapacity` | int | `32` |
| `Embedding:RequestTimeoutSeconds` | int | `60` |

### ハイブリッド検索 — `HybridSearch`

| キー | 型 | デフォルト |
|---|---|---|
| `HybridSearch:Enabled` | bool | `false` |
| `HybridSearch:EmbedderName` | string | `"lantern-granite"` |
| `HybridSearch:ChunkIndexName` | string | `"lantern-chunks"` |
| `HybridSearch:SemanticRatio` | double | `0.5` |
| `HybridSearch:RankingScoreThreshold` | double | `0.6` |
| `HybridSearch:LogRankingScores` | bool | `false` |

### ドキュメントアクセス — `DocumentAccess`

| キー | 型 | デフォルト |
|---|---|---|
| `DocumentAccess:Enabled` | bool | `false` |
| `DocumentAccess:AllowInlinePreview` | bool | `true` |
| `DocumentAccess:AllowDownload` | bool | `true` |

### ドキュメントプレビュー — `DocumentPreview`

| キー | 型 | デフォルト |
|---|---|---|
| `DocumentPreview:Enabled` | bool | `true` |
| `DocumentPreview:AllowNativePreview` | bool | `true` |
| `DocumentPreview:AllowExtractedTextPreview` | bool | `true` |
| `DocumentPreview:AllowWebContentPreview` | bool | `false` |
| `DocumentPreview:InitialSectionCount` | int | `3` |
| `DocumentPreview:MaxSectionsPerRequest` | int | `10` |
| `DocumentPreview:MaxCharactersPerResponse` | int | `50000` |

### 類似ドキュメント — `SimilarDocuments`

| キー | 型 | デフォルト |
|---|---|---|
| `SimilarDocuments:Enabled` | bool | `true` |
| `SimilarDocuments:PassageSimilarityEnabled` | bool | `true` |
| `SimilarDocuments:DocumentSimilarityEnabled` | bool | `true` |
| `SimilarDocuments:RankingScoreThreshold` | double | `0.75` |
| `SimilarDocuments:CandidateLimitPerSource` | int | `50` |
| `SimilarDocuments:InitialResultCount` | int | `5` |
| `SimilarDocuments:MaxResults` | int | `10` |
| `SimilarDocuments:MaxSourceChunks` | int | `3` |
| `SimilarDocuments:MaxConcurrentSourceQueries` | int | `2` |
| `SimilarDocuments:AllowCrossCategoryDiscovery` | bool | `true` |
| `SimilarDocuments:RequestTimeoutMilliseconds` | int | `5000` |
| `SimilarDocuments:MaxSnippetCharacters` | int | `600` |
| `SimilarDocuments:Aggregation:Method` | string | `"ReciprocalRankFusion"` |
| `SimilarDocuments:Aggregation:RrfK` | int | `60` |

### 検索アシスト — `Search:Assistance`

| キー | 型 | デフォルト |
|---|---|---|
| `Search:Assistance:Enabled` | bool | `true` |
| `Search:Assistance:Autocomplete:Enabled` | bool | `true` |
| `Search:Assistance:Autocomplete:MinimumQueryLength` | int | `2` |
| `Search:Assistance:Autocomplete:DebounceMilliseconds` | int | `200` |
| `Search:Assistance:Autocomplete:CandidateLimit` | int | `30` |
| `Search:Assistance:Autocomplete:MaxSuggestions` | int | `8` |
| `Search:Assistance:Autocomplete:RequestTimeoutMilliseconds` | int | `1500` |
| `Search:Assistance:Autocomplete:MaxQueryCharacters` | int | `512` |
| `Search:Assistance:History:Allowed` | bool | `true` |
| `Search:Assistance:History:DefaultEnabled` | bool | `false` |
| `Search:Assistance:History:MaxEntries` | int | `50` |
| `Search:Assistance:History:MaxVisibleEntries` | int | `5` |
| `Search:Assistance:History:RetentionDays` | int | `90` |
| `Search:Assistance:SpellingSuggestions:Enabled` | bool | `false` |
| `Search:Assistance:ZeroResultAssistance:Enabled` | bool | `true` |

### MCP ゲートウェイ — `Mcp`

| キー | 型 | デフォルト |
|---|---|---|
| `Mcp:AccessMode` | enum | `"Disabled"` |
| `Mcp:ExposeConnectionInfo` | bool | `true` |
| `Mcp:AllowedIndexes` | string[] | `[]` |
| `Mcp:AllowDocumentRead` | bool | `true` |
| `Mcp:ExternalBaseUrl` | string | `""` |
| `Mcp:Security:RequireHttpsForRemoteClients` | bool | `true` |
| `Mcp:RateLimiting:Enabled` | bool | `true` |
| `Mcp:RateLimiting:RequestsPerMinute` | int | `60` |
| `Mcp:RateLimiting:MaxConcurrentRequests` | int | `4` |
| `Mcp:Limits:MaxRequestBodyBytes` | int | `262144` |
| `Mcp:Limits:MaxSearchResultsPerQuery` | int | `50` |
| `Mcp:Limits:MaxQueriesPerRequest` | int | `5` |
| `Mcp:Limits:RequestTimeoutSeconds` | int | `30` |
| `Mcp:Diagnostics:EnableAuditLogging` | bool | `true` |
| `Mcp:Diagnostics:LogQueryText` | bool | `false` |

`AccessMode` の有効な値：`"Disabled"`（無効）、`"Public"`（公開）、`"Restricted"`（制限付き）。

---

## 環境変数

| 変数名 | 用途 |
|---|---|
| `LANTERN_STORAGE_ROOT` | ストレージルートディレクトリの上書き |
| `LANTERN_ADMIN_USERNAME` | 初回起動時の管理者ユーザー名 |
| `LANTERN_ADMIN_PASSWORD` | 初回起動時の管理者パスワード |
| `MEILI_API_KEY` | Meilisearch API キー（`Meilisearch:ApiKeyFile` が未設定の場合） |
| `ASPNETCORE_ENVIRONMENT` | 実行環境（`Production`、`Development`） |

ASP.NET Core の環境変数上書きは `__`（ダブルアンダースコア）を階層区切りとして使います。
例：`Meilisearch__Url=http://127.0.0.1:7700`
