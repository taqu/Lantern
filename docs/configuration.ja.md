# Lantern 設定リファレンス

[English](configuration.md) · [インストールと管理](deployment.ja.md)

## 読み込み順と優先順位

`IConfiguration` は次の順で読み込み、後の設定が優先されます。

1. ASP.NET Core のホスト設定、コンテンツルートの `appsettings.json` と
   `appsettings.{Environment}.json`、Development の User Secrets、プレフィックスなしの
   環境変数、コマンドライン設定。リリースの `app/` にはソースの JSON は含まれません。
   起動スクリプトは `app/` を作業ディレクトリにします。
2. `--portable` 付きでは `app/` と並ぶ `config/appsettings.json` が必須です。
   フラグがない場合は、Development の `appsettings.Development.Local.json`、または
   Production で存在する解決済みの設定ファイルを追加します。その後、パッケージ内の
   設定、またはコンテンツルートの `config/appsettings.json` を追加します。
   Testing では明示的に `--portable` を指定した場合を除きインストール設定を読みません。
3. パッケージ設定が有効なら、未設定の検索実行ファイル、検索データ、マスターキーファイル、
   シークレットディレクトリは配置設定から補完します。空文字と未指定が区別される項目もあります。

後から読むパッケージ設定にキーがあれば、対応する環境変数や CLI より優先されます。
例えば `SearchDiagnostics__Enabled=true` はソースの既定値を上書きできますが、
配布テンプレートには同じキーがあるため、リリースでは `config/appsettings.json` の
該当値だけを編集して再起動します。後段のファイルにないキーは `__` 区切りの環境変数や
`--Meilisearch:Url=https://search.example.org` のような引数で指定できます。
オブジェクトはキーごと、配列は添字ごとにマージされます。起動スクリプトは初回だけ
テンプレートから編集用ファイルを作ります。実行ファイルで `setup --portable` を直接使うと、
未初期化のインストールに必要な設定だけを生成します。

リリースの設定ファイルは自動再読み込みされません。ファイルや環境変数の変更後は
再起動してください。ソース実行では ASP.NET Core が標準 JSON を監視しますが、
再評価するコンポーネントだけに変更が反映されます。無効な JSON、型変換エラーや
起動時検証エラーで起動が停止することがあります。埋め込み設定のエラーはキーワード検索を
残して埋め込みを無効にすることがあります。管理対象 Meilisearch は起動失敗時の設定に従います。

## パスとシークレット

起動スクリプトのある場所がインストールルートです。ポータブルモードでは編集するファイルは
`config/appsettings.json` です。既定の永続データは `data/lantern/`、
`data/meilisearch/`、`secrets/` に保存されます。初回セットアップ前に
`LANTERN_STORAGE_ROOT` を絶対パスで指定するか、Windows で `start-lantern.ps1 -DataRoot`、
Linux で `start-lantern.sh --data-dir` を指定します。Linux の起動スクリプトは
`LANTERN_DATA_ROOT` も受け付けます。appsettings に明示したパスが既定値に優先します。

任意の `config/deployment.json` は別途読み込まれます。`SchemaVersion` は整数の
`1`、`Deployment:Mode` は `Portable`、`Legacy`、`Custom` のいずれかで既定は
`Portable` です。`Deployment:StorageRoot` は既定で `"."`（インストールルート）、
相対パスもインストールルート基準です。`LANTERN_STORAGE_ROOT` が優先されます。
次の `Deployment:Paths` の各値は文字列で、絶対パスまたはストレージルートからの
相対パスを使います。両 OS 共通で再起動が必要です。

| `Deployment:Paths` のキー | 既定の相対パスと用途 |
| --- | --- |
| `Configuration` | `config`、非ポータブルモードの設定 |
| `Secrets` | `secrets`、シークレット |
| `DataProtection` | `secrets/data-protection`、認証キーストア |
| `LanternDatabase` | `data/lantern`、`lantern.db` のディレクトリ |
| `Meilisearch` | `data/meilisearch`、検索データ |
| `Models` | `models`、モデル用ディレクトリ |
| `Logs` | `logs`、ログ用ディレクトリ |
| `Temp` | `temp`、一時ディレクトリ |
| `Backups` | `backups`、バックアップ用ディレクトリ |
| `Runtime` | `runtime`、ランタイム用ディレクトリ |

旧構成は Windows の `%ProgramData%\Lantern\config\appsettings.json` または Linux の
`/etc/lantern/appsettings.json` で検出されます。サービスには絶対パスを推奨します。
`Storage` の相対パスはコンテンツルート基準です。管理対象 Meilisearch の実行ファイル・
データ・マスターキーと埋め込みモデルは実行ファイルのディレクトリが基準です。
`SecretStore:Directory` と `Meilisearch:ApiKeyFile` の相対パスは作業ディレクトリが基準です。

セットアップは管理対象のマスターキーを生成します。検索と MCP のトークンは JSON とは別に
保管されます。起動時に `MeilisearchProcess:MasterKeyFile` のマスターキーでロール別キーを
作成するか、シークレットストアから事前登録されたロール別の認証情報を読み込みます。
外部検索でも同じです。`Meilisearch:ApiKeyFile` と `MEILI_API_KEY` は旧単一キー解決用で、
現在の起動時には使われません。
Windows は保存したシークレットとデータ保護キーをユーザー単位の DPAPI で保護します。
Linux のシークレットは所有者だけがアクセスできます。JSON に実際のパスワードやキーは
記入しないでください。

## 設定項目

既定値は配布テンプレートを使う Production パッケージの値です。テンプレートにない項目は
プログラムの既定値を示します。`dynamic` は配置によって決まるパスです。
キー、既定値、例は配布テンプレートと型定義に基づいて検証します。
表の項目は両 OS 共通で、条件が記載された項目以外は省略可能です。変更後は再起動します。
例は JSON の値で、ファイルパスとパスワードの例は置き換えて使用してください。値そのものが
機密なのは表の 2 つのパスワード項目です。診断を有効にすると機密情報がログに含まれる場合が
あります。

`ForwardedHeaders_Enabled` に対応する `ASPNETCORE_FORWARDEDHEADERS_ENABLED` と
`DOTNET_FORWARDEDHEADERS_ENABLED` も未指定または false にします。
`Logging` と `Kestrel` には ASP.NET Core の追加設定を指定できます。
[HTTPS とプロキシ設定](deployment.ja.md#https-とリバースプロキシ)

`Mcp:AllowedIndexes` は配布テンプレートでは文書インデックスを含み、省略時の
プログラム既定値は空の配列です。接続情報の表示と公開モードの検証に使います。
実際のインデックスと文書のアクセス範囲は上流の Meilisearch 認証情報で決まります。
Lantern が生成する MCP キーは `lantern-*` の検索、インデックスメタデータ、文書の読み取りを
許可します。ゲートウェイはアクセスモード、クライアントトークン、HTTPS、本文サイズ、
タイムアウトを確認します。クライアントごとのレート制限はリバースプロキシで設定します。
`MeilisearchProcess:Managed` はテンプレートでは true、
省略時は false です。`Embedding:ModelPath` はテンプレートを使わない場合
`resources/granite-embedding-97M-multilingual-r2.gguf` が型の既定値で、直接セットアップ
した場合はインストール先から計算した絶対パスが書き込まれます。ソースの Development は
専用のインデックス名、ポートとログ設定を使い、埋め込みとハイブリッド検索を有効にします。

分布補正を無効にするには `HybridSearch:Distribution` を省略するか null にします。
有効にするときは平均と標準偏差の両方を指定します。一致箇所のランキングしきい値が null の
場合はハイブリッドのしきい値を使い、意味検索のみのしきい値が null なら追加制限を解除します。
チャンク設定の変更やハイブリッド検索の有効化後は、対象のソースを再クロールします。

管理者 Cookie の有効期間は 30 分で、SameSite Strict が適用されます。クローラー、
カテゴリとスケジュールは SQLite に保存され、管理画面で設定します。カスタム辞書や
Meilisearch のランキングルールは検索エンジン側の設定です。

### ホスティングと管理者の初期設定

| キー | 型 | 既定値 | 用途 | 値の形式・範囲 | 単位 | 例 |
| --- | --- | --- | --- | --- | --- | --- |
| `AllowedHosts` | string | `"*"` | HTTP の Host フィルターで許可するホスト名 | セミコロン区切りのホスト名または * | — | `"*"` |
| `Urls` | string | `"http://127.0.0.1:5000"` | Kestrel の明示的なエンドポイントがない場合の待受 URL | セミコロン区切りの HTTP/HTTPS URL | — | `"http://127.0.0.1:5000"` |

### 通信の保護

| キー | 型 | 既定値 | 用途 | 値の形式・範囲 | 単位 | 例 |
| --- | --- | --- | --- | --- | --- | --- |
| `Security:RequireHttps` | bool | `false` | HTTPS、セキュア Cookie、HSTS を有効化 | true, false | — | `true` |
| `Security:TrustedProxies` | string | `""` | 直前のプロキシからの転送プロトコルとクライアント IP を信頼 | カンマ区切りの個別 IP | — | `"127.0.0.1"` |

### ホスティングと管理者の初期設定

| キー | 型 | 既定値 | 用途 | 値の形式・範囲 | 単位 | 例 |
| --- | --- | --- | --- | --- | --- | --- |
| `ForwardedHeaders_Enabled` | bool | `false` | Lantern の転送ヘッダー制御を使用するため自動転送を無効化 | false のみ | — | `false` |

### ストレージ

| キー | 型 | 既定値 | 用途 | 値の形式・範囲 | 単位 | 例 |
| --- | --- | --- | --- | --- | --- | --- |
| `Storage:DatabasePath` | string | `dynamic` | SQLite データベースファイル | 公開ディレクトリ外のファイルパス | — | `"data/lantern/lantern.db"` |
| `Storage:DataProtectionKeysPath` | string | `dynamic` | Cookie と偽造防止に使うデータ保護キーのディレクトリ | 公開ディレクトリ外のディレクトリ | — | `"secrets/data-protection"` |

### シークレット

| キー | 型 | 既定値 | 用途 | 値の形式・範囲 | 単位 | 例 |
| --- | --- | --- | --- | --- | --- | --- |
| `SecretStore:Directory` | string | `dynamic` | 検索と MCP の認証情報を保管するディレクトリ | ディレクトリパス | — | `"../secrets"` |

### Meilisearch クライアント

| キー | 型 | 既定値 | 用途 | 値の形式・範囲 | 単位 | 例 |
| --- | --- | --- | --- | --- | --- | --- |
| `Meilisearch:Url` | string | `"http://127.0.0.1:7700"` | 検索サーバーのエンドポイント | 絶対 HTTP/HTTPS URL | — | `"http://127.0.0.1:7700"` |
| `Meilisearch:ApiKeyFile` | string | `""` | 旧単一キーの解決処理の項目。起動時はロール別キーを使用 | パスまたは空文字 | — | `"../private/search.key"` |
| `Meilisearch:IndexName` | string | `"lantern-documents"` | 文書インデックスの UID | インデックス UID | — | `"lantern-documents"` |
| `Meilisearch:MaxDocumentsPerBatch` | int | `100` | 索引登録バッチあたりの文書数上限 | 正の値を推奨 | — | `100` |
| `Meilisearch:MaxPayloadBytesPerBatch` | int | `4194304` | 索引登録バッチのペイロード上限 | 正の値を推奨 | バイト | `4194304` |
| `Meilisearch:TaskTimeoutSeconds` | int | `60` | インデックスの初期設定や同期メンテナンスタスクの完了待ち時間 | > 0 | 秒 | `60` |
| `Meilisearch:CrawlTaskNoProgressTimeoutSeconds` | int | `6000` | 待機中のタスクがあるのにスケジューラーが稼働していない場合、またはバッチの処理段階とカウンターが変化しない場合の監視時間。照合用のタスク UID を保持 | > 0 | 秒 | `900` |
| `Meilisearch:CrawlTaskUnobservableTimeoutSeconds` | int | `7200` | スケジューラーやバッチの進捗を確認できない場合の監視時間。埋め込みリクエストの応答待ちを含む | > 0 | 秒 | `1800` |
| `Meilisearch:CrawlTaskOutageTimeoutSeconds` | int | `60` | クロールタスク API との通信障害が続いた場合の監視時間。結果が未確定のタスクは再照合可能 | > 0 | 秒 | `60` |
| `Meilisearch:TaskPollIntervalMilliseconds` | int | `500` | タスク状態を問い合わせる間隔 | 正の値を推奨 | ms | `500` |
| `Meilisearch:TaskReconciliationIntervalSeconds` | int | `30` | 保留中の索引登録タスクを再確認する間隔 | 正の値を推奨 | 秒 | `30` |
| `Meilisearch:HttpRequestTimeoutSeconds` | int | `100` | 検索クライアントの HTTP タイムアウト | 正の値を推奨 | 秒 | `100` |
| `Meilisearch:ConnectTimeoutSeconds` | int | `10` | 検索クライアントの接続タイムアウト | 正の値を推奨 | 秒 | `10` |

### Meilisearch プロセス

| キー | 型 | 既定値 | 用途 | 値の形式・範囲 | 単位 | 例 |
| --- | --- | --- | --- | --- | --- | --- |
| `MeilisearchProcess:Managed` | bool | `true` | 同梱の検索エンジンを起動・監視 | true, false | — | `false` |
| `MeilisearchProcess:ExecutablePath` | string | `dynamic` | 管理対象の検索実行ファイル | 実行ファイルのパス | — | `"../bin/meilisearch/meilisearch"` |
| `MeilisearchProcess:DataDirectory` | string | `dynamic` | 管理対象の検索データベースのディレクトリ | ディレクトリパス | — | `"../data/meilisearch"` |
| `MeilisearchProcess:MasterKeyFile` | string | `dynamic` | 管理対象のマスターキーファイル。Windows では DPAPI で保護 | ファイルパス | — | `"../secrets/meili-master-key.txt"` |
| `MeilisearchProcess:BindAddress` | string | `"127.0.0.1"` | 管理対象の検索エンジンが待ち受ける IP | IPv4 または IPv6 アドレス | — | `"127.0.0.1"` |
| `MeilisearchProcess:Port` | int | `7700` | 管理対象の検索ポート。検索 URL と一致させる | 1–65535 | — | `7700` |
| `MeilisearchProcess:StartupTimeoutSeconds` | int | `60` | 起動試行ごとの準備完了までの制限時間 | > 0 | 秒 | `60` |
| `MeilisearchProcess:MaxRestartAttempts` | int | `3` | 起動時と稼働中それぞれの再試行回数 | ≥ 0 | — | `3` |
| `MeilisearchProcess:RestartDelaySeconds` | int | `5` | プロセスの再試行間隔 | ≥ 0 | 秒 | `5` |
| `MeilisearchProcess:FailOnStartupError` | bool | `true` | 管理対象検索エンジンの起動失敗時に終了 | true, false | — | `false` |
| `MeilisearchProcess:AllowedIpNetworks` | string | `"127.0.0.0/8"` | Meilisearch の送信先として許可するネットワーク | CIDR のリストまたは空文字 | — | `"127.0.0.0/8"` |

### 埋め込み

| キー | 型 | 既定値 | 用途 | 値の形式・範囲 | 単位 | 例 |
| --- | --- | --- | --- | --- | --- | --- |
| `Embedding:Enabled` | bool | `false` | ローカル埋め込みサービスを起動 | true, false | — | `true` |
| `Embedding:ModelPath` | string | `"../models/granite-embedding-97M-multilingual-r2.gguf"` | ローカル推論用の GGUF モデル | 空でない GGUF パス | — | `"../models/granite-embedding-97M-multilingual-r2.gguf"` |
| `Embedding:ListenAddress` | string | `"127.0.0.1"` | 埋め込みサービスの待受ホスト | ホスト名または IP | — | `"127.0.0.1"` |
| `Embedding:Port` | int | `7701` | 埋め込みサービスの HTTP ポート | 1–65535 | — | `7701` |
| `Embedding:ContextSize` | uint | `4096` | モデルのコンテキスト幅 | > 0 | — | `4096` |
| `Embedding:Threads` | int | `4` | ネイティブ推論のスレッド数 | > 0 | — | `4` |
| `Embedding:InferenceWorkers` | int | `1` | ワーカー数の予約項目。実際には 1 ワーカーで動作 | 正の整数 | — | `1` |
| `Embedding:QueueCapacity` | int | `32` | 推論待ちリクエスト数の上限 | > 0 | — | `32` |
| `Embedding:RequestTimeoutSeconds` | int | `60` | ネイティブ推論の開始から応答までの制限時間。キューへの登録と順番待ちは呼び出し元の HTTP 接続に従う | > 0 | 秒 | `60` |

### チャンク分割

| キー | 型 | 既定値 | 用途 | 値の形式・範囲 | 単位 | 例 |
| --- | --- | --- | --- | --- | --- | --- |
| `Chunking:TargetTokens` | int | `512` | パッセージの目標サイズ | 正の値を推奨 | トークン | `512` |
| `Chunking:MaxTokens` | int | `768` | パッセージの最大サイズ | 正の値を推奨 | トークン | `768` |
| `Chunking:OverlapTokens` | int | `64` | オーバーラップの予約項目。現在のチャンク分割では未使用 | ≥ 0 | トークン | `64` |

### ハイブリッド検索

| キー | 型 | 既定値 | 用途 | 値の形式・範囲 | 単位 | 例 |
| --- | --- | --- | --- | --- | --- | --- |
| `HybridSearch:Enabled` | bool | `false` | チャンクインデックスのハイブリッド検索を有効化 | true, false | — | `true` |
| `HybridSearch:EmbedderName` | string | `"lantern-granite"` | Meilisearch の埋め込み設定名 | 空でない名前 | — | `"lantern-granite"` |
| `HybridSearch:ChunkIndexName` | string | `"lantern-chunks"` | パッセージインデックスの UID | インデックス UID | — | `"lantern-chunks"` |
| `HybridSearch:SemanticRatio` | double | `0.5` | キーワードのみから意味検索のみまでの意味検索の重み | 0–1 | — | `0.5` |
| `HybridSearch:RankingScoreThreshold` | double | `0.6` | ハイブリッド検索の最小採用スコア | 0–1 | — | `0.6` |
| `HybridSearch:LogRankingScores` | bool | `false` | 個々のランキングスコアを診断ログに記録 | true, false | — | `true` |
| `HybridSearch:MinChunkContentCharacters` | int | `0` | 指定文字数に満たないチャンクを除外 | ≥ 0 | 文字 | `0` |
| `HybridSearch:Distribution:Mean` | double | `null` | 無関係な文書ペアのコサイン類似度の実測平均 | 0–1 | — | `0.48` |
| `HybridSearch:Distribution:Sigma` | double | `null` | 同じ分布の実測標準偏差 | > 0 かつ ≤ 1 | — | `0.06` |

### 検索診断

| キー | 型 | 既定値 | 用途 | 値の形式・範囲 | 単位 | 例 |
| --- | --- | --- | --- | --- | --- | --- |
| `SearchDiagnostics:Enabled` | bool | `false` | 管理者用検索診断を有効化 | true, false | — | `true` |

### 本文抽出

| キー | 型 | 既定値 | 用途 | 値の形式・範囲 | 単位 | 例 |
| --- | --- | --- | --- | --- | --- | --- |
| `DocumentExtraction:MaxFileSizeMB` | int | `100` | 本文抽出を受け付けるファイルサイズの上限 | 正の値を推奨 | MiB | `100` |
| `DocumentExtraction:MaxExtractedCharacters` | int | `5000000` | 抽出する本文の文字数上限 | 正の値を推奨 | 文字 | `5000000` |
| `DocumentExtraction:TimeoutSeconds` | int | `60` | タイムアウトの予約項目。抽出には呼び出し元のキャンセルが適用される | 正の値を推奨 | 秒 | `60` |
| `DocumentExtraction:MaxConcurrentExtractions` | int | `2` | 同時抽出数の上限 | 正の値を推奨 | — | `2` |

### 文書アクセス

| キー | 型 | 既定値 | 用途 | 値の形式・範囲 | 単位 | 例 |
| --- | --- | --- | --- | --- | --- | --- |
| `DocumentAccess:Enabled` | bool | `false` | 原本ファイルを提供するエンドポイントを有効化 | true, false | — | `true` |
| `DocumentAccess:AllowInlinePreview` | bool | `true` | ファイルのインライン表示を許可 | true, false | — | `false` |
| `DocumentAccess:AllowDownload` | bool | `true` | 原本ファイルのダウンロードを許可 | true, false | — | `false` |

### 文書プレビュー

| キー | 型 | 既定値 | 用途 | 値の形式・範囲 | 単位 | 例 |
| --- | --- | --- | --- | --- | --- | --- |
| `DocumentPreview:Enabled` | bool | `true` | 検索結果のプレビューを有効化 | true, false | — | `false` |
| `DocumentPreview:AllowNativePreview` | bool | `true` | 文書アクセスで PDF と画像のブラウザープレビューを許可 | true, false | — | `false` |
| `DocumentPreview:AllowExtractedTextPreview` | bool | `true` | 抽出したテキストのプレビューを表示 | true, false | — | `false` |
| `DocumentPreview:AllowWebContentPreview` | bool | `false` | 索引化した Web 本文のプレビューを許可 | true, false | — | `true` |
| `DocumentPreview:InitialSectionCount` | int | `3` | プレビューを開いたときのセクション数 | 1–MaxSectionsPerRequest | — | `3` |
| `DocumentPreview:MaxSectionsPerRequest` | int | `10` | 取得するセクション数の上限 | 1–50 | — | `10` |
| `DocumentPreview:MaxCharactersPerResponse` | int | `50000` | プレビュー応答の文字数上限 | 1000–1000000 | — | `50000` |

### 一致箇所

| キー | 型 | 既定値 | 用途 | 値の形式・範囲 | 単位 | 例 |
| --- | --- | --- | --- | --- | --- | --- |
| `MatchingPassages:Enabled` | bool | `true` | 一致箇所の取得を有効化 | true, false | — | `false` |
| `MatchingPassages:InitialPassageCount` | int | `3` | 初期表示する一致箇所数 | 1–MaxPassagesPerDocument | — | `3` |
| `MatchingPassages:MaxPassagesPerDocument` | int | `10` | 文書ごとに返す一致箇所の上限 | 1–50 | — | `10` |
| `MatchingPassages:CandidateLimit` | int | `30` | 文書ごとに評価する候補数 | MaxPassagesPerDocument–200 | — | `30` |
| `MatchingPassages:RankingScoreThreshold` | double? | `null` | ハイブリッド検索の下限に加える一致箇所独自の下限 | 0–1 または null | — | `0.7` |
| `MatchingPassages:SemanticOnlyThreshold` | double? | `0.86` | キーワード一致がない箇所の最小スコア | 0–1 または null | — | `0.86` |
| `MatchingPassages:OverlapThreshold` | double | `0.7` | 重複した一致箇所をまとめるための比率 | > 0 かつ ≤ 1 | — | `0.7` |
| `MatchingPassages:MaxSnippetCharacters` | int | `600` | 抜粋の最大文字数 | 100–5000 | 文字 | `600` |
| `MatchingPassages:MaxResponseCharacters` | int | `10000` | 応答に含める一致箇所の総文字数上限 | MaxSnippetCharacters–200000 | 文字 | `10000` |

### 類似文書

| キー | 型 | 既定値 | 用途 | 値の形式・範囲 | 単位 | 例 |
| --- | --- | --- | --- | --- | --- | --- |
| `SimilarDocuments:Enabled` | bool | `true` | 類似文書を有効化 | true, false | — | `false` |
| `SimilarDocuments:PassageSimilarityEnabled` | bool | `true` | ハイブリッド時に箇所の類似度を使用 | true, false | — | `false` |
| `SimilarDocuments:DocumentSimilarityEnabled` | bool | `true` | 文書単位の類似度を使用 | true, false | — | `false` |
| `SimilarDocuments:RankingScoreThreshold` | double | `0.75` | 類似文書の最小ランキングスコア | 0–1 | — | `0.75` |
| `SimilarDocuments:CandidateLimitPerSource` | int | `50` | 類似度の取得元ごとの候補数上限 | 5–200 | — | `50` |
| `SimilarDocuments:InitialResultCount` | int | `5` | 類似文書の初期表示件数 | 1–MaxResults | — | `5` |
| `SimilarDocuments:MaxResults` | int | `10` | 類似文書の最大件数 | 1–50 | — | `10` |
| `SimilarDocuments:MaxSourceChunks` | int | `3` | 元の文書から照会するチャンク数の上限 | 1–10 | — | `3` |
| `SimilarDocuments:MaxConcurrentSourceQueries` | int | `2` | 類似度照会の並列数 | 1–5 | — | `2` |
| `SimilarDocuments:AllowCrossCategoryDiscovery` | bool | `true` | カテゴリに関する予約項目。現在の類似文書取得では未使用 | true, false | — | `false` |
| `SimilarDocuments:RequestTimeoutMilliseconds` | int | `5000` | 類似文書リクエストの制限時間 | 500–30000 | ms | `5000` |
| `SimilarDocuments:MaxSnippetCharacters` | int | `600` | 類似文書の抜粋の文字数上限 | 100–5000 | 文字 | `600` |
| `SimilarDocuments:Aggregation:Method` | string | `"ReciprocalRankFusion"` | 相互順位または最大スコアで順位リストを結合 | ReciprocalRankFusion, MaxScore | — | `"ReciprocalRankFusion"` |
| `SimilarDocuments:Aggregation:RrfK` | int | `60` | 相互順位融合の定数 | 1–1000 | — | `60` |

### デスクトップ連携

| キー | 型 | 既定値 | 用途 | 値の形式・範囲 | 単位 | 例 |
| --- | --- | --- | --- | --- | --- | --- |
| `DesktopIntegration:Enabled` | bool | `false` | Desktop Helper の操作を有効化 | true, false | — | `true` |
| `DesktopIntegration:ServerId` | string | `"lantern"` | Desktop Helper に登録するサーバー識別子 | 1–40 文字 [a-z0-9-] | — | `"lantern"` |
| `DesktopIntegration:AllowAnonymousLaunchTickets` | bool | `false` | 未認証ユーザーへの起動チケット発行を許可 | true, false | — | `true` |
| `DesktopIntegration:AllowOpenOriginal` | bool | `true` | 原本を開く操作を許可 | true, false | — | `false` |
| `DesktopIntegration:AllowRevealFile` | bool | `true` | フォルダー内のファイル表示を許可 | true, false | — | `false` |
| `DesktopIntegration:AllowOpenDirectory` | bool | `true` | 格納ディレクトリを開く操作を許可 | true, false | — | `false` |
| `DesktopIntegration:AllowOpenInEditor` | bool | `true` | 設定済みエディターで開く操作を許可 | true, false | — | `false` |
| `DesktopIntegration:LaunchTicketLifetimeSeconds` | int | `60` | 起動チケットの有効期間 | 10–300 | 秒 | `60` |
| `DesktopIntegration:MaxOutstandingTickets` | int | `1024` | 有効な起動チケット数の上限 | 1–100000 | — | `1024` |
| `DesktopIntegration:RateLimiting:Enabled` | bool | `true` | 起動チケット発行のレート制限を有効化 | true, false | — | `false` |
| `DesktopIntegration:RateLimiting:RequestsPerMinute` | int | `30` | クライアントごとの毎分チケット要求数 | 1–10000 | 件/分 | `30` |

### 検索アシスト

| キー | 型 | 既定値 | 用途 | 値の形式・範囲 | 単位 | 例 |
| --- | --- | --- | --- | --- | --- | --- |
| `Search:Assistance:Enabled` | bool | `true` | 検索アシスト全体を有効化 | true, false | — | `false` |
| `Search:Assistance:Autocomplete:Enabled` | bool | `true` | 入力候補を表示 | true, false | — | `false` |
| `Search:Assistance:Autocomplete:MinimumQueryLength` | int | `2` | 入力候補を表示する最小文字数 | 1–20 | 文字 | `2` |
| `Search:Assistance:Autocomplete:DebounceMilliseconds` | int | `200` | 入力候補を取得するまでの遅延 | 50–2000 | ms | `200` |
| `Search:Assistance:Autocomplete:CandidateLimit` | int | `30` | 評価する入力候補数 | 1–100 | — | `30` |
| `Search:Assistance:Autocomplete:MaxSuggestions` | int | `8` | 画面に返す入力候補数の上限 | 1–50 | — | `8` |
| `Search:Assistance:Autocomplete:RequestTimeoutMilliseconds` | int | `1500` | 入力候補の制限時間 | 100–10000 | ms | `1500` |
| `Search:Assistance:Autocomplete:MaxQueryCharacters` | int | `512` | 入力候補を取得できる最大文字数 | 1–2000 | 文字 | `512` |
| `Search:Assistance:History:Allowed` | bool | `true` | ブラウザー内の検索履歴を許可 | true, false | — | `false` |
| `Search:Assistance:History:DefaultEnabled` | bool | `false` | 新しいブラウザーでの検索履歴の初期設定 | true, false | — | `true` |
| `Search:Assistance:History:MaxEntries` | int | `50` | 保存する履歴数の上限 | 0–500 | — | `50` |
| `Search:Assistance:History:MaxVisibleEntries` | int | `5` | 画面に表示する履歴件数の上限 | 0–50 | — | `5` |
| `Search:Assistance:History:RetentionDays` | int | `90` | 検索履歴を保持する期間 | 1–3650 | 日 | `90` |
| `Search:Assistance:SpellingSuggestions:Enabled` | bool | `false` | 綴り候補の予約項目 | true, false | — | `true` |
| `Search:Assistance:ZeroResultAssistance:Enabled` | bool | `true` | 検索結果がない場合にアシストを表示 | true, false | — | `false` |

### ファイルクロール

| キー | 型 | 既定値 | 用途 | 値の形式・範囲 | 単位 | 例 |
| --- | --- | --- | --- | --- | --- | --- |
| `FileCrawling:QueueCapacity` | int | `32` | ファイルクローラーの処理待ちキュー容量 | 正の値を推奨 | — | `32` |
| `FileCrawling:HybridReadinessTimeoutSeconds` | int | `90` | ローカルの埋め込みサービスのセットアップに進展がない場合の待機時間。送信済みの REST エンベッダー設定タスクとクロールのインデックス作成タスクは Meilisearch のタスク進捗監視を使用 | > 0 | 秒 | `90` |
| `FileCrawling:FollowDirectoryLinks` | bool | `false` | リンク探索の予約項目。ディレクトリ列挙は既存のリンクポリシーに従う | true, false | — | `true` |

### Web クロール

| キー | 型 | 既定値 | 用途 | 値の形式・範囲 | 単位 | 例 |
| --- | --- | --- | --- | --- | --- | --- |
| `WebCrawling:RequestTimeoutSeconds` | int | `30` | Web クロールのリクエスト制限時間 | 正の値を推奨 | 秒 | `30` |
| `WebCrawling:MaximumRedirects` | int | `5` | リクエストごとのリダイレクト上限 | ≥ 0 | — | `5` |
| `WebCrawling:MaximumHtmlSizeMB` | int | `10` | HTML サイズの予約項目。クローラープロファイルの上限を使用 | 正の値を推奨 | MiB | `10` |
| `WebCrawling:MaximumPendingUrls` | int | `100000` | 保留 URL 数の予約項目 | 正の値を推奨 | — | `100000` |
| `WebCrawling:UserAgent` | string | `"LanternCrawler/0.8 (+https://github.com/lantern)"` | Web クローラーが送信する User-Agent | HTTP User-Agent | — | `"LanternCrawler/0.8 (+https://github.com/lantern)"` |
| `WebCrawling:RobotsRefreshHours` | int | `24` | 再取得間隔の予約項目。robots のキャッシュは 24 時間固定 | 正の値を推奨 | 時間 | `24` |

### クロールジョブ

| キー | 型 | 既定値 | 用途 | 値の形式・範囲 | 単位 | 例 |
| --- | --- | --- | --- | --- | --- | --- |
| `CrawlerJobs:MaximumConcurrentJobs` | int | `2` | 同時実行ジョブ数の上限 | 正の値を推奨 | — | `2` |
| `CrawlerJobs:QueueCapacity` | int | `32` | キュー容量の予約項目。ディスパッチャーは保存済みジョブを定期取得 | 正の値を推奨 | — | `32` |
| `CrawlerJobs:DispatcherPollIntervalSeconds` | int | `2` | 保留ジョブを確認する間隔 | 正の値を推奨 | 秒 | `2` |
| `CrawlerJobs:ProgressPersistenceIntervalSeconds` | int | `5` | 進捗保存間隔の予約項目 | 正の値を推奨 | 秒 | `5` |
| `CrawlerJobs:HistoryRetentionDays` | int | `90` | 完了ジョブの履歴保持期間 | 正の値を推奨 | 日 | `90` |
| `CrawlerJobs:EventRetentionDays` | int | `30` | ジョブイベントの保持期間 | 正の値を推奨 | 日 | `30` |
| `CrawlerJobs:BackoffBaseSeconds` | double | `1` | クロール再試行の初期待機時間 | 正の値を推奨 | 秒 | `1` |

### MCP ゲートウェイ

| キー | 型 | 既定値 | 用途 | 値の形式・範囲 | 単位 | 例 |
| --- | --- | --- | --- | --- | --- | --- |
| `Mcp:AccessMode` | enum | `"Disabled"` | ゲートウェイを無効化するか、公開・制限付きトークンを受け付ける | Disabled, Public, Restricted | — | `"Disabled"` |
| `Mcp:ExposeConnectionInfo` | bool | `true` | 公開モードで匿名ユーザーに接続情報を表示 | true, false | — | `false` |
| `Mcp:AllowAnonymousKeyDisclosure` | bool | `false` | 公開モードで公開トークンを匿名で取得可能にする | true, false | — | `true` |
| `Mcp:AllowedIndexes` | string[] | `["lantern-documents"]` | 接続情報に表示するインデックス UID。公開モードでは 1 件以上必要。アクセスは上流の認証情報で制御 | ワイルドカードを含まない UID | — | `["lantern-documents"]` |
| `Mcp:AllowDocumentRead` | bool | `true` | 画面に表示する機能情報。文書アクセスは上流の認証情報で制御 | true, false | — | `false` |
| `Mcp:ExternalBaseUrl` | string | `""` | 接続例に表示する外部ベース URL | 絶対 HTTP/HTTPS URL または空文字 | — | `""` |
| `Mcp:Security:RequireHttpsForRemoteClients` | bool | `true` | ローカル以外の MCP クライアントに HTTPS を要求 | true, false | — | `false` |
| `Mcp:RateLimiting:Enabled` | bool | `true` | 管理画面に表示。ゲートウェイでの適用はなし | true, false | — | `false` |
| `Mcp:RateLimiting:RequestsPerMinute` | int | `60` | 画面に表示する毎分上限。ゲートウェイでの適用はなし | 正の値を推奨 | 件/分 | `60` |
| `Mcp:RateLimiting:MaxConcurrentRequests` | int | `4` | 画面に表示する同時実行上限。ゲートウェイでの適用はなし | 正の値を推奨 | — | `4` |
| `Mcp:Limits:MaxRequestBodyBytes` | int | `262144` | MCP リクエスト本文サイズの上限 | 正の値を推奨 | バイト | `262144` |
| `Mcp:Limits:MaxSearchResultsPerQuery` | int | `50` | 値は検証されるが、ゲートウェイによる結果件数の制限はなし | 1–1000 | — | `50` |
| `Mcp:Limits:MaxQueriesPerRequest` | int | `5` | 値は検証されるが、ゲートウェイによるクエリ数の制限はなし | 1–50 | — | `5` |
| `Mcp:Limits:RequestTimeoutSeconds` | int | `30` | MCP リクエストの制限時間 | 5–300 | 秒 | `30` |
| `Mcp:Diagnostics:EnableAuditLogging` | bool | `true` | MCP の監査イベントを記録 | true, false | — | `false` |
| `Mcp:Diagnostics:LogQueryText` | bool | `false` | クエリログの予約項目。ゲートウェイはこの値を使って検索語を記録しない | true, false | — | `true` |

### ホスティングと管理者の初期設定

| キー | 型 | 既定値 | 用途 | 値の形式・範囲 | 単位 | 例 |
| --- | --- | --- | --- | --- | --- | --- |
| `DevAdmin:Username` | string | `null` | Development 用の初回管理者名 | 1–80 文字 | — | `"local-admin"` |
| `DevAdmin:Password` | string | `null` | Development 用の初回管理者パスワード | 5–128 文字 | — | `"replace-this-dev-password"` |
| `LANTERN_ADMIN_USERNAME` | string | `null` | 非対話で作成する初回管理者の名前 | 1–80 文字 | — | `"local-admin"` |
| `LANTERN_ADMIN_PASSWORD` | string | `null` | 非対話で作成する初回管理者のパスワード | 5–128 文字 | — | `"replace-this-password"` |

### ログ

| キー | 型 | 既定値 | 用途 | 値の形式・範囲 | 単位 | 例 |
| --- | --- | --- | --- | --- | --- | --- |
| `Logging:LogLevel:Default` | string | `"Warning"` | 既定のログレベル | ログレベル | — | `"Information"` |
| `Logging:LogLevel:Microsoft.AspNetCore` | string | `"Warning"` | ASP.NET Core のログレベル | ログレベル | — | `"Warning"` |

## 配置例

以下の JSON を `config/appsettings.json` の関連するセクションにマージします。
標準構成ではテンプレートのままで動作します。例のドメインとパスは実環境に
置き換えてください。TLS プロキシの例では、プロキシとファイアウォールでアクセスを
許可したクライアントだけに公開します。ハイブリッド構成ではモデルを事前に配置します。
ファイルを移動する場合は Lantern と Meilisearch の両方を停止してください。

### 標準のスタンドアロン構成

```json
{}
```

### キーワード検索のみ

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

### ローカル埋め込みによるハイブリッド検索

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

### 大規模な文書コレクション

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

### 外部 Meilisearch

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

ホストは実環境に置き換えます。Lantern の実行アカウントで、外部サーバーと一致する
マスターキーファイルを OS に合った Lantern のシークレット形式で用意します。
Lantern が生成したマスターキーを外部サーバー側に設定する方法と、必要なロール別認証情報を
Lantern のシークレットストアに用意する方法があります。

### ローカル TLS プロキシ経由の LAN 内公開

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

### 一時的な診断ログ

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

### Windows の格納先を個別に指定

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

初回セットアップで保存先を分ける場合は、インストールルートから次のように起動できます。

```powershell
.\start-lantern.ps1 -DataRoot 'E:\Lantern データ'
```

```bash
./start-lantern.sh --data-dir '/srv/Lantern データ'
```

旧来の非対話リセットでは `--admin-reset` が `LANTERN_ADMIN_RESET_PASSWORD` を消費します。
`LANTERN_DEV_RESET_ADMIN=1` は Development 専用です。`ASPNETCORE_ENVIRONMENT` と
`DOTNET_ENVIRONMENT` はホストの環境選択に使われます。オプション型だけでは環境、
パス、サードパーティーの設定と検証規則を正確に表現できないため、スキーマの代わりに
両言語の設定表と例を自動検証します。
