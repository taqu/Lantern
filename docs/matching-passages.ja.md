# 関連する箇所（複数の一致箇所）

[English](matching-passages.md) · 開発者向け: [passage-retrieval.ja.md](passage-retrieval.ja.md)

検索結果は引き続き文書ごとに 1 件で、最も上位になった文章（*代表の文章*）を表示します。文書の中に
ほかにも関連する文章がある場合（たとえばスライド 12、28、46 で Light Probe を扱うプレゼンテーション）、
結果の下の **Show matching passages（関連箇所を表示）** で、文書を開かずに確認できます。

## 使い方

- **Show matching passages** で展開し、**Hide matching passages（関連箇所を閉じる）** で閉じます。
  ボタンは状態を支援技術に伝え（`aria-expanded`）、Tab と Enter で操作できます。
- 展開するまで何も読み込みません。検索結果ページがすべての結果について関連箇所を要求することは
  ありません。
- 結果カードには代表の文章が残り、展開した一覧には**それ以外**の重複しない文章を、ページ・スライド・
  ワークシート範囲・行（[ソース位置](source-locations.ja.md)）、検索語が文字どおり現れる箇所の
  強調表示、**Preview this passage（この箇所をプレビュー）** とともに表示します。プレビューは
  [文書プレビュー](document-preview.ja.md)をその文章で開きます（PDF はそのページで開きます）。
- **Relevance（関連度順）**（既定）は文書内での検索エンジンの順位で並べ、先頭に **Best match（最も
  関連する箇所）** と表示します。**Source order（文書内の出現順）** は文書内の順序（ページ、スライド、
  行の順）で並べます。並べ替えで再検索は行いません。
- 最初の数件を表示し、**Show more（さらに表示）** で残りを表示します。
- 展開しても検索結果の一覧、順序、代表の文章は変わりません。新しい検索、モード、カテゴリ、ページに
  切り替えると、展開はすべて閉じます。

一覧は上限のあるもので、網羅的ではありません。Lantern は文書ごとに限られた数の候補（既定 30）を
調べ、最大 10 件の重複しない文章を返します。「Showing the best matches found; the list is
limited」は上限に達したことを示すだけで、さらに関連する文章があることを意味しません。文書全体を
読むにはプレビューを使ってください。

## 表示される文章

- **キーワードモード:** 本文が検索語に一致する文章（検索エンジンの通常の前方一致と表記ゆれ許容を
  含む）。すべての文章が繰り返し持つ文書タイトルだけの一致では、文章は一致とみなしません。
- **ハイブリッドモード:** 検索と同じ意味比率としきい値によるハイブリッドの順位に、文章用の条件を
  加えます。本文に検索語が文字どおり含まれるか、意味的なスコアが `SemanticOnlyThreshold`（0.86）
  以上の文章を表示します。他言語の関連する文章（英語の検索語に対する日本語の文章。強調表示なし）を
  残しつつ、締めのスライドのような短い無関係な文を除きます。
- 一覧を埋めるために無関係な文章を加えたり、件数が少ないときにしきい値を下げたりはしません。
- **重複**は慎重に取り除きます。同じインデックス済みの文章、同じ元の行やワークシート行を対象とする
  文章（検証済みの行対応で、小さい方の 70 % が重なるもの）、同じ記録位置の同一テキストです。同じ
  ページやスライドにある別々の文章は両方残し、異なる場所にある同一テキストも残します。

### ハイブリッドで条件を厳しくしている理由

文書単位のしきい値（0.6）は関連する*文書*を決めるものです。1 つの文書の中では、文書タイトルが
各文章の埋め込みに含まれ、短い文のスコアが狭い範囲に集まるため、関連する文書のほぼすべての文章が
このしきい値を超えます。評価用データ（英語と日本語の 3 文書、17 文章、7 クエリ、0–3 の評価、実際の
Granite モデル）での計測結果:

| 条件 | 表示数 | 関連 | 無関係 | 適合率 | 再現率 |
|---|---|---|---|---|---|
| 継承したしきい値 0.6 のみ | 119 | 15 | 104 | 0.13 | 1.00 |
| スコア 0.84 以上 | 12 | 9 | 3 | 0.75 | 0.60 |
| 最上位からの相対値（−0.10） | 99 | 14 | 85 | 0.14 | 0.93 |
| 検索語を含む、またはスコア 0.82 以上 | 25 | 12 | 13 | 0.48 | 0.80 |
| **検索語を含む、またはスコア 0.86 以上（既定）** | **14** | **10** | **4** | **0.71** | **0.67** |

データは小規模です。一般的な品質の主張ではなく、条件を選んだ根拠として扱ってください。
`SemanticOnlyThreshold` を下げる（例: 0.82）と意味的な文章が増える代わりにノイズも増え、`null` に
すると継承したしきい値を超えるものをすべて表示します。

## アクセス

関連する箇所は検索スニペットを超えるインデックス済みテキストのため、[文書プレビュー](document-preview.ja.md)
と同じ条件を展開のたびに確認します。`DocumentAccess:Enabled`、クローラーの **Allow document access**、
ファイルがクローラーのルート内に現存すること、`DocumentPreview:Enabled` と
`AllowExtractedTextPreview`、Web ページでは `AllowWebContentPreview` です。アクセスの取り消しや
ファイルの削除は次の展開から反映されます。テキストを追加表示できない結果には展開ボタンを表示しません。
検索後に文書が再インデックスされた場合は、新旧の文章を混ぜずに再検索を促します。

MCP クライアントは変わりません。ネイティブ MCP の検索は既に個々の文章を返し、この機能は提供しません。

## 設定

```json
"MatchingPassages": {
  "Enabled": true,
  "InitialPassageCount": 3,
  "MaxPassagesPerDocument": 10,
  "CandidateLimit": 30,
  "RankingScoreThreshold": null,
  "SemanticOnlyThreshold": 0.86,
  "OverlapThreshold": 0.7,
  "MaxSnippetCharacters": 600,
  "MaxResponseCharacters": 10000
}
```

| 設定 | 既定値 | 意味 |
|---|---|---|
| `Enabled` | `true` | 全体のスイッチ。Hybrid Search（文章インデックス）とプレビューのテキスト条件が必要 |
| `InitialPassageCount` | `3` | **Show more** の前に表示する件数（1～`MaxPassagesPerDocument`） |
| `MaxPassagesPerDocument` | `10` | 文書ごとに返す重複しない文章の数（1～50） |
| `CandidateLimit` | `30` | 1 回の展開で 1 回の検索要求により調べる候補数（`MaxPassagesPerDocument`～200） |
| `RankingScoreThreshold` | `null` | ハイブリッドのしきい値。`null` で `HybridSearch:RankingScoreThreshold` を継承。値は条件を厳しくする方向にのみ働きます |
| `SemanticOnlyThreshold` | `0.86` | 検索語を文字どおり含まないハイブリッドの文章に必要なスコア（0～1、または `null`） |
| `OverlapThreshold` | `0.7` | 重複とみなす、小さい方の文章の検証済みの元の行が重なる割合（0 より大きく 1 以下） |
| `MaxSnippetCharacters` | `600` | 文章ごとのスニペットの文字数（100～5000） |
| `MaxResponseCharacters` | `10000` | 1 回の展開の文字数（`MaxSnippetCharacters`～200000） |

不正な値の場合は起動時にエラーになります。優先順位は Lantern の通常の順序（同梱の
`appsettings.json`、`config/appsettings.json`、`MatchingPassages__Enabled=false` などの環境変数）
です。変更の反映には再起動が必要です。既存の文章インデックスを使うため、インデックスの変更、
再クロール、埋め込みの再生成は不要です。

## トラブルシューティング

| 症状 | 原因 |
|---|---|
| **Show matching passages** ボタンが表示されない | 機能が無効、Hybrid Search が無効（文章インデックスなし）、そのソースで文書アクセスやテキストのプレビューが許可されていない、または `AllowWebContentPreview` が無効な Web ページ |
| 「No additional matching passages.」 | 条件を満たすほかの文章がない、または文書全体が 1 つの文章としてインデックスされている |
| 「Matching passages are not available for this document.」 | アクセスが取り消された、または許可されていない |
| 「This document changed after you searched.」 | 再インデックスされた。再検索してください |
| 「Matching passages are temporarily unavailable.」 | Meilisearch に接続できない。Retry を使用 |
| 旧形式の文書で重複が残る | 構造化されたソース位置より前にインデックスされた文書には検証済みの行対応がなく、テキストと位置が同一の場合だけ重複を除きます（[更新方法](source-locations.ja.md#既存のインストールのアップグレード)） |
