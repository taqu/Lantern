# テストの実行

[English](testing.md)

.NET 10 SDK と Git LFS を用意し、リポジトリのルートで実行します。

```shell
git lfs pull --include="tests/Lantern.IntegrationTests/data/**,samples/documents/**" --exclude=""
dotnet test Lantern.slnx --configuration Release
```

| プロジェクト | 対象 |
|---|---|
| `Lantern.Core.Tests` | ドメインモデル、入力検証、検索用 ID、パス処理 |
| `Lantern.Embedding.Tests` | 埋め込みの設定、推論キュー、固定ベクトルを使った HTTP 処理 |
| `Lantern.IntegrationTests` | インフラ層の単体・コンポーネントテスト、実サービスとの結合テスト、E2E |

xUnit の `Category` で実行範囲を指定します。標準 CI とリリースは
`ExternalEmbedding` を除くすべての必須テストを実行します。
`--filter` を指定すると対象を絞り込むことができます。
コンポーネントテストは一時 SQLite データベース、テスト用ファイル、インプロセス HTTP、
またはテストダブルを使用します。既定の実行に認証情報、管理者アカウント、モデル、
手動起動したサービスは不要です。OS やファイルシステム固有のケースを実行できない場合は
理由付きでスキップします。

| カテゴリ | 前提条件 |
|---|---|
| `Unit` | 決定論的な入力とテストダブル |
| `Component` | インプロセス HTTP、一時ファイル、独立した SQLite、フェイクの外部クライアント |
| `MeilisearchIntegration` | 独立した Meilisearch インスタンス |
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
dotnet test tests/Lantern.IntegrationTests -c Release --filter 'Category=MeilisearchIntegration'
```

選択した結合テストは、必要な設定やサービスが揃っていない場合に失敗として記録されます。

## 外部埋め込みテスト（ExternalEmbedding）

`ExternalEmbedding` カテゴリのテストは LlamaPure ランタイムと Granite GGUF モデルが必要です。
標準 CI・リリースワークフローでは実行しません。
GGUF モデルが利用できる環境で `native-embedding.yml` を `workflow_dispatch` で起動します。

```powershell
$env:MODEL_PATH = (Resolve-Path 'resources/granite-embedding-97M-multilingual-r2.gguf').Path
dotnet test tests/Lantern.IntegrationTests -c Release --filter 'Category=ExternalEmbedding'
```

テストが埋め込みサーバーを起動するため、`127.0.0.1:17703` を空けておきます。
Meilisearch 起動シェルで `MEILI_EXPERIMENTAL_ALLOWED_IP_NETWORKS=127.0.0.1/32` を設定してください。

## CI

- `ci.yml` は通常の push と PR で Unit・Component・MeilisearchIntegration・Browser テストを実行します。
  外部埋め込みランタイムやモデルは不要です。
- `browser-tests.yml` は Playwright Browser テストを Linux の Meilisearch Docker サービスで実行します。
  `ci.yml` と `release.yml` から呼び出されます。
- `native-embedding.yml` は `ExternalEmbedding` テストを実際の Granite モデルで実行します。
  手動実行専用で、標準リリースの依存ジョブではありません。
- `release.yml` は Unit・Component・Meilisearch・Browser ジョブが完了後にパッケージを生成します。

各ジョブは TRX 結果を保存します。フィルターで対象外のテストは未実行です。
