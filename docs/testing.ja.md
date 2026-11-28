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

xUnit の `Category` で実行範囲を指定します。既定の `dotnet test` は
`Unit` と `Component` を実行します。`--filter` を指定すると既定の条件を上書きできます。
コンポーネントテストは一時 SQLite データベース、テスト用ファイル、インプロセス HTTP、
またはテストダブルを使用します。既定の実行に認証情報、管理者アカウント、モデル、
手動起動したサービスは不要です。OS やファイルシステム固有のケースを実行できない場合は
理由付きでスキップします。

SQLite テストは個別の一時データベースにマイグレーションを適用します。
文書抽出テストはテストの出力先にコピーされたリポジトリ内の検証ファイルを使用します。
ファイルが不足している場合は、上記の Git LFS コマンドを再実行してください。

## 実サービスとの結合テスト

空の一時データベースとテスト専用のマスターキーで、独立した Meilisearch を起動します。
起動手順とヘルスチェックの例は英語版の手順を参照してください。
テスト実行シェルの `MEILI_MASTER_KEY` にはそのキーを設定します。
`MEILI_HOST` の既定値は `http://127.0.0.1:7700` です。専用ポートを使う例を示します。

```powershell
$env:MEILI_HOST = 'http://127.0.0.1:17700'
dotnet test tests/Lantern.IntegrationTests -c Release --filter 'Category=Integration'
```

`Integration` はテスト固有のインデックスを作成し、非同期タスクの結果を確認して削除します。
選択した結合テストは、必要な設定やサービスが揃っていない場合に失敗として記録されます。

## 埋め込みと E2E

独立した Meilisearch を起動した状態で、ループバックへの REST 接続を許可します
（Meilisearch を起動するシェルで `MEILI_EXPERIMENTAL_ALLOWED_IP_NETWORKS=127.0.0.1/32` を設定）。
LlamaPure のネイティブ実行環境と Granite 97M multilingual R2 の GGUF が必要です。
テストが埋め込みサーバーを起動するため、`127.0.0.1:17703` を空けておきます。

```powershell
$env:MODEL_PATH = (Resolve-Path 'resources/granite-embedding-97M-multilingual-r2.gguf').Path
dotnet test tests/Lantern.IntegrationTests -c Release --filter 'Category=EmbeddingIntegration|Category=EndToEnd'
```

`EmbeddingIntegration` だけを実行する場合は、`MEILI_EMBED_URL` に
Meilisearch から到達できる互換の Granite エンドポイントを指定できます。
`EndToEnd` は実際の推論、クロール、インデックス登録、タスクの突き合わせ、公開検索を検証します。
`MEILI_API_KEY` の読み込み自体を検証するテストは、テスト値の設定と復元を行います。

## CI

- `ci.yml` は通常の push と PR で Windows と Linux の既定テストを実行します。
  Meilisearch は専用ジョブで準備し、`Integration` を実行します。
- `release.yml` は既定テストと実 Meilisearch テストを別ジョブで実行します。
- `native-embedding.yml` は手動実行で実モデルを使い、`EmbeddingIntegration` と
  `EndToEnd` を実行します。通常のテストでは大きなモデルの取得や推論は不要です。

各ジョブは TRX 結果を保存します。フィルターで対象外のテストは未実行です。
