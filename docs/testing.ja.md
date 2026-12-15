# テストの実行

[English](testing.md)

.NET 10 SDK、Git LFS、PowerShell 7 を用意し、リポジトリのルートで実行します。

```shell
git lfs pull --include="tests/Lantern.IntegrationTests/data/**,samples/documents/**" --exclude=""
pwsh -File ./scripts/Test-Standard.ps1
```

| プロジェクト | 対象 |
|---|---|
| `Lantern.Core.Tests` | ドメインモデル、入力検証、検索用 ID、パス処理 |
| `Lantern.DesktopHelper.Tests` | デスクトップ起動、パス変換、設定 |
| `Lantern.Embedding.Tests` | 埋め込みの設定、推論キュー、固定ベクトルを使った HTTP 処理 |
| `Lantern.IntegrationTests` | インフラ層の単体・コンポーネントテスト、実サービスとの結合テスト、E2E |

xUnit の `Category` は一つのテストに複数指定できます。`dotnet test` の既定値は
`tests/default.runsettings` の標準 Unit・Component フィルターです。`--filter` で上書きできます。
共通スクリプトは標準テストを含む三つのプロジェクトを指定して実行します。
コンポーネントテストは一時 SQLite データベース、テスト用ファイル、インプロセス HTTP、
またはテストダブルを使用します。既定の実行に認証情報、管理者アカウント、モデル、
手動起動したサービスは不要です。OS やファイルシステム固有のケースを実行できない場合は
理由付きでスキップします。

| カテゴリ | 前提条件 |
|---|---|
| `Unit` | 決定論的な入力とテストダブル |
| `Component` | インプロセス HTTP、一時ファイル、独立した SQLite、フェイクの外部クライアント |
| `MeilisearchIntegration` | 独立した Meilisearch インスタンス |
| `Embedding` | 埋め込み推論、設定、HTTP 契約、埋め込みに依存する検索やインデックス処理 |
| `HybridIndexing` | ハイブリッドクロールの準備状態、ベクトルのインデックス処理、復旧。`Embedding` と併用可能。 |
| `Browser` | Playwright Chromium。プレビュー系テストは Meilisearch も必要。埋め込みランタイムやモデルは不要。 |
| `ExternalEmbedding` | LlamaPure ランタイム、Granite GGUF モデル、独立した Meilisearch インスタンス。標準 CI・リリースでは実行しない。`native-embedding.yml` を使用。 |
| `EmbeddingIntegration` | `ExternalEmbedding` のサブセット。独立した Meilisearch と実際の Granite REST エンベッダー。 |
| `EndToEnd` | `ExternalEmbedding` のサブセット。独立した Meilisearch、LlamaPure、Granite GGUF。 |
| `Evaluation` | `ExternalEmbedding` のサブセット。独立した Meilisearch、LlamaPure、Granite GGUF、パッセージ関連性フィクスチャ。 |

SQLite テストは個別の一時データベースにマイグレーションを適用します。
文書抽出テストはテストの出力先にコピーされたリポジトリ内の検証ファイルを使用します。
ファイルが不足している場合は、上記の Git LFS コマンドを再実行してください。

## 実サービスとの結合テスト

空の一時データベースとテスト専用のマスターキーで、独立した Meilisearch を起動します。
起動手順とヘルスチェックの例は英語版の手順を参照してください。
テスト実行シェルの `LANTERN_TEST_MEILI_API_KEY` と `LANTERN_TEST_MEILI_URL` を設定します。

```powershell
$env:LANTERN_TEST_MEILI_URL = 'http://127.0.0.1:17700'
$env:LANTERN_TEST_MEILI_API_KEY = [guid]::NewGuid().ToString('N')
dotnet test tests/Lantern.IntegrationTests -c Release --filter 'Category=MeilisearchIntegration&Category!=Embedding&Category!=HybridIndexing'
```

選択した結合テストは、必要な設定やサービスが揃っていない場合に失敗として記録されます。

## ローカルでの実行範囲

文書フィクスチャを取得してから、リポジトリのルートで実行します。

```shell
# 標準 Unit・Component。テストダブルとローカルフィクスチャを使用。
dotnet test Lantern.slnx --configuration Release --filter "(Category=Unit|Category=Component)&Category!=Embedding&Category!=HybridIndexing"

# 標準 Meilisearch 結合テスト。上記の独立した Meilisearch 1.57.0 を使用。
dotnet test tests/Lantern.IntegrationTests/Lantern.IntegrationTests.csproj --configuration Release --filter "Category=MeilisearchIntegration&Category!=Embedding&Category!=HybridIndexing"

# 埋め込み Unit・Component。サービスや GGUF は不要。
dotnet test Lantern.slnx --configuration Release --filter "(Category=Unit|Category=Component)&(Category=Embedding|Category=HybridIndexing)"

# 埋め込み Meilisearch 結合テスト。ループバックへの接続を許可した独立インスタンスを使用。
dotnet test tests/Lantern.IntegrationTests/Lantern.IntegrationTests.csproj --configuration Release --filter "Category=MeilisearchIntegration&(Category=Embedding|Category=HybridIndexing)"

# 埋め込み関連の全テスト。Meilisearch、ランタイム、モデル、Chromium を準備。
dotnet test Lantern.slnx --configuration Release --filter "Category=Embedding|Category=HybridIndexing"
```

ソリューション全体をフィルター指定で実行すると、対象テストを持たない
アセンブリについてメッセージが表示されることがあります。
ハイブリッドクロールのフィクスチャはループバック上にテスト用 REST プロバイダーを
起動し、Meilisearch のタスクの後処理が終わるまで維持します。この範囲に GGUF は不要です。
Meilisearch 起動シェルで `MEILI_EXPERIMENTAL_ALLOWED_IP_NETWORKS=127.0.0.1/32` を設定します。

`ExternalEmbedding` を実行する場合は、LlamaPure ランタイム、Git LFS の
Granite GGUF、Playwright Chromium を用意します。モデルの絶対パスを `MODEL_PATH` に設定し、
テスト用の `127.0.0.1:17703` を確保します。`LANTERN_TEST_EMBEDDING_PORT` でポートを変更できます。
Linux では、バージョン付き ggml ライブラリを読み込めるよう、自己完結型パッケージの
`app/` を `LD_LIBRARY_PATH` に追加します。コマンド例は英語版を参照してください。

## CI とリリース

- `ci.yml` は Windows と Linux で標準 Unit・Component を実行し、
  `meilisearch-integration.yml` で Linux の標準 Meilisearch 結合テストを実行します。
- `release.yml` は同じテスト範囲を使用し、Windows と Linux のパッケージを生成、
  検証し、展開後のスモークテストを実行します。埋め込みとハイブリッド検索の
  本番用コンポーネントは従来のパッケージおよびモデルの配布方針に従って提供されます。
- `browser-tests.yml` は埋め込みを除く Playwright テストを別途実行します。
- **Embedding Validation**（`embedding-validation.yml`）は手動で起動します。
  範囲は `unit-component`、`integration`、`all` から選択できます。結合テストは
  Windows と Linux の独立した Meilisearch を使用し、実モデルの検証は既存の
  `native-embedding.yml` を Windows で呼び出します。標準 CI・リリースから独立しています。

標準 CI とリリース検証は、埋め込みやハイブリッドインデックス処理の正しさを保証しません。
TRX では成功、失敗、スキップを区別します。フィルターの対象外は未実行です。
標準テストと埋め込みテストのカバレッジは別々に保存されます。

## 既知の失敗履歴

`EmbedderConfigurationHttpTests` の分布設定を検証する二つのテストで、
`MeilisearchCrawlTaskMonitor.PollAsync` の `NullReferenceException` が報告されました。
原因は、新しい一覧取得リクエスト `GET /tasks?uids=…` に対し、古いモックが空のオブジェクトを
返していたことです。モックを `results` 配列を持つ応答に修正し、分布設定の検証は維持しています。

ハイブリッドクロールでは、キューの競合、タイムアウト、キャンセル、後処理の失敗も
報告されています。該当する回帰テストは専用の結合テストで実行できます。

Windows の実モデルテスト `NativeEmbeddingTests.GraniteProducesStoredVectorsAndSemanticHits` では、
クロールで新規にインデックス登録されるはずの 2 ファイルに対し、結果が 0 件となる失敗が
報告されています。この失敗は未解決で、実モデルの検証ジョブで報告されます。
