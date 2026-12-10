# ソース位置モデル（開発者向けリファレンス）

[English](source-location-model.md) · 利用者向け: [source-locations.ja.md](source-locations.ja.md)

## モデル

`Lantern.Core.Search.DocumentSourceLocation` は検証済みの 1 つのレコードです（多態的な
シリアル化は使いません）。`Kind` が主となる位置の種類で、その他のフィールドが詳細を補います。

| Kind | フィールド | 表示例 |
|---|---|---|
| `PdfPage` | `startPage`, `endPage`, 任意で `pageLabel`, `headingPath` | Page 12 · Printed page 7 |
| `PresentationSlide` | `startSlide`, `endSlide`, `slideTitle`, `speakerNotes` | Slide 9 · 間接光の概要 |
| `SpreadsheetRange` | `sheetName`, 任意で `startRow`/`endRow`, `startColumn`/`endColumn` | Lighting · B12:D18 |
| `TextLineRange` | `startLine`, `endLine`, 任意で `headingPath` | Rendering / Lighting · Lines 72–94 |
| `DocumentSection` | `headingPath` | Rendering / Lighting |
| `WebSection` | `headingPath`, 任意で `anchor` | Light Probes |

規約:

- 位置はすべて 1 始まりで、範囲は両端を含みます。不明な値は `null` で、`0` は使いません。
- `startPage` は物理ページ番号（`#page=N` に使用）。`pageLabel` は PDF の `/PageLabels` による
  印刷ページ番号で、物理番号と同じ場合は保持しません。
- スライドはプレゼンテーション順。行と列は元のワークシート座標（`SpreadsheetColumn` が
  1 ↔ `A`、27 ↔ `AA`、16384 ↔ `XFD` を変換）。
- 行は空白の正規化前の元の行で、LF・CRLF・単独の CR をそれぞれ 1 つの改行として数えます。
  内部で使う本文のオフセットは UTF-16 コード単位です。
- `anchor` は元の Web ページに実在する識別子（見出しの `id`、見出し内のアンカーの `id`/`name`、
  またはそれを持つ最も近い上位の見出し）です。見出しの文字列から生成することはなく、URL
  フラグメントにそのまま使える値に限ります（`DocumentSourceLocation.IsValidAnchor`）。
- `Validate()` は `Kind` を再計算した無害化済みのコピー、または `null` を返します。保存値は
  信頼しません。位置には上限（`MaxPosition` 10,000,000、`MaxColumn` 16,384）があり、文字列は
  制御文字を除いて 300 文字、見出し階層は 12 段までです。
- 表示文字列は表示層で `SourceLocationFormatter.Format(location, culture)`（英語・日本語）が
  生成し、ローカライズ済みの文字列を保存することはありません。

## 抽出とチャンク分割を通じた出典の保持

`ExtractedBlock` は `PageNumber`、`PageLabel`、`SlideNumber`、`SlideTitle`、`IsSpeakerNotes`、
`SheetName`、`StartLine`/`EndLine`、`HeadingPath`、`Anchor` と、任意の `BlockLineMap`
（ブロック本文の `'\n'` 区切りの各行の元の位置。テキスト形式では行、ワークシートでは行番号、
`[Sheet]` のような合成行は `0`。行ごとの最初と最後の入力済み列も任意で保持）を持ちます。
マップは 1 行ずつ検証できた場合にのみ作成します。

- テキストと Markdown は、改行を正規化した元のテキストの空でない行と順に照合して、正規化後の
  各行を元の行へ対応付けます（`SourceLineMapper`）。1 行でも一致しなければマップを作りません。
- ワークシートは各行の行数をシート全体と同じ正規化で計算し、合計が一致しなければマップを
  作りません（`SheetLineMapBuilder`）。
- ソースコードのブロックは元の連続した行です（`BlockLineMap.Contiguous`）。

`StructureAwareChunker` はチャンクの本文・境界・ID を従来どおりに保ちます（39 個のフィクスチャと
サンプルでバイト単位で一致を確認）。各チャンクについて、そのチャンクが含む本文のブロックから
次を記録します（`ChunkProvenance`）。

- ページ・スライド・シート（これらが変わると必ず新しいチャンクになるため、チャンクごとに 1 つ）
- 行または行番号の範囲: ブロックの対応位置の最小値と最大値
- チャンクが始まるブロックの見出し階層とアンカー
- `sourceSpans`: チャンク本文の行と元の行・行番号を対応付ける `[本文の行, 行数, 元の開始位置, …]`
  の組。対応付けた全ブロックが元の行をそのまま再現している場合のみ。離れたブロックは別々の組に
  なり、誤解を招く 1 つの範囲にはしません。最大 256 組。

チャンクの上限を超えるブロックは `TextChunkingService` で分割します。その `StartOffset` と
`EndOffset` は、含まれる最初と最後のテキストの正確な UTF-16 オフセットになり、各部分の行範囲は
このオフセットからブロックの行マップを通じて計算します。これらの部分は文を元と異なる形でつなぐ
ため `sourceSpans` を持ちません。`ChunkingOptions.OverlapTokens` はチャンク分割で使われておらず、
チャンクは重複しません。

## インデックス上の表現

チャンクのドキュメントに 3 つのフィールドを追加します。既存のフィールド（`pageNumber`、
`slideNumber`、`sheetName`、`startLine`、`endLine` を含む）は変わらず書き込みます。

```json
{
  "sourceLocation": { "kind": "SpreadsheetRange", "sheetName": "Lighting Data", "startRow": 12, "endRow": 18, "startColumn": 2, "endColumn": 4 },
  "sourceLocationVersion": 1,
  "sourceSpans": [1, 7, 12]
}
```

- 検索対象ではありません（検索対象属性は `title`、`fileName`、`sectionTitle`、`content` の明示
  リスト）。フィルター対象でもありません。表示属性は全フィールド（`*`）です。
- 埋め込み対象ではありません。埋め込みテンプレートは
  `{{doc.title}}\n{{doc.sectionTitle}}\n{{doc.content}}` で、`sectionTitle` と `content` は
  UX-6 で変わりません。
- `sourceLocationVersion` がないものは旧形式のレコードです。`DocumentSourceLocation.Resolve` は
  バージョン 1 以上では構造化値を使い、それ以外は `FromLegacy` で旧フィールドを変換します
  （旧形式のワークシートの `startLine`/`endLine` は行番号だったため行番号に変換し、終了のない
  開始値は捨てます）。
- 検索結果一覧では `sourceSpans` を含まない明示的な `attributesToRetrieve` を指定します。
- 検証用コーパスでの増加量: チャンクの平均サイズ 3,691 → 4,088 バイト（+10.8%）。

## 埋め込みを再生成しないチャンクの置き換え

`MeilisearchChunkIndexingService.ReplaceDocumentChunksAsync` は文書の既存のチャンク ID を取得し、
文書が生成しなくなった ID だけを削除してから新しいチャンクを upsert します。以前のリリースは
最初に文書の全チャンクを削除していたため、全ベクトルが失われていました。Meilisearch 1.57 は
upsert 時に埋め込みテンプレートを再描画し、描画結果が変わった場合にのみ埋め込みを呼び出します
（呼び出しを数える REST 埋め込みで計測: 部分更新 5 件中 0、同一テキストの upsert 5 件中 0、
削除して追加 5 件中 5、1 チャンクだけ変更で 1）。そのため本文が変わらない文章は、ソース位置の
更新を含むすべての再インデックスでベクトルを保持します。

## 移行と情報の付与

- `CrawledFileStates.SourceLocationVersion` と `CrawledUrlStates.SourceLocationVersion`
  （移行 `20261204000000_AddSourceLocationVersion`、既定値 0）に、各ソースをインデックスした
  スキーマを記録します。クローラーはインデックス成功後に設定します。
- 移行はデータを変更せず、処理も開始しません。
- 管理画面の操作は `CrawlerManagementService.GetSourceLocationScopeAsync` /
  `RefreshSourceLocationsAsync` によります。クローラー単位で、ジョブ実行中は拒否し、旧バージョンの
  `Indexed` のソースだけを `PendingRetry` にして（Web ページは `ETag`/`Last-Modified` も消去）
  手動のクロールジョブを登録します。冪等で、通常のジョブのライフサイクルで再開できます。

## プレビューと移動

`GET /documents/{id}/preview` は位置のパラメーターを受け付けません。各セクションの位置は、
認可と所有確認を済ませたチャンク（`chunkId` はその文書のチャンクでなければならない）から導き、
未知のクエリパラメーターは無視します。応答にはセクションごとの `sourceLocation` と
`lineNumbers`（検証済みの組から求めた、表示する各行の元の行・行番号）を含めます。改ざんされた
組や位置は捨てます。PDF のネイティブ表示は `/documents/{id}/open#page={startPage}` を使います。

## MCP

Meilisearch のネイティブ MCP ゲートウェイは表示属性のフィールドを返すため、許可された MCP
クライアントは上流の Meilisearch 認証情報で許可されたインデックスについて `sourceLocation`、
`sourceLocationVersion`、`sourceSpans` を、既に公開されていた `content`、`uri`、旧形式の位置
フィールドと共に受け取ります。これらのフィールドにファイルシステムのパスは含まれません。
Lantern は MCP の応答を加工しない（独自の MCP ツールなし）ため、`sourceSpans` をプレビュー用の
取得から隠さずに MCP からだけ隠すことはできません。

## テスト

| 対象 | テスト |
|---|---|
| モデル、フォーマッター（英語・日本語）、列名、組、リンク | `tests/Lantern.Core.Tests/Search/SourceLocationTests.cs` |
| フィクスチャ（ページラベルと空ページのある PDF、パーツを並べ替えた 80 枚の PPTX、DOCX、XLSX、HLSL LF/CRLF+BOM、TXT、Markdown、HTML、ODT、ODS） | `tests/Lantern.IntegrationTests/SourceLocations/SourceLocationFixtures.cs` |
| 抽出、チャンクの出典、`.ppt` の永続化順 | `SourceLocationExtractionTests`、`ChunkProvenanceTests`、`PptSlideOrderTests` |
| プレビューの移動、セキュリティ、更新、UI の描画 | `SourceLocationNavigationTests`、`SourceLocationRefreshTests`、`SourceLocationLabelRenderingTests`、`DocumentPreviewPanelRenderingTests` |
| 実際の Meilisearch（`MeilisearchIntegration`） | `ChunkIndexingIntegrationTests`（不要チャンクの置き換え、構造化フィールドが検索対象外、一覧の取得で組を省略） |
