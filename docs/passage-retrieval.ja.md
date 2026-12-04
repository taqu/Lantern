# 関連箇所の取得（開発者向けリファレンス）

[English](passage-retrieval.md) · 利用者向け: [matching-passages.ja.md](matching-passages.ja.md)

## 構成

```
通常の検索（変更なし）               SearchChunksPageAsync: 文章インデックス、distinct=documentId
   └─ SearchPageResponse.Context     SearchContext: クエリ、モード、フィルター、埋め込み、比率、しきい値
利用者が結果を展開
   └─ MatchingPassageList (Blazor) ─ IMatchingPassageService.GetPassagesAsync(context, item)
        1. 機能とコンテキストの確認
        2. IDocumentAccessService.AuthorizeSourceAsync と文書プレビューのテキスト条件（毎回）
        3. ハイブリッドのみ: クエリベクトルをコンテキストごとに 1 回取得（IQueryEmbeddingProvider）
        4. IDocumentPassageSearch.SearchDocumentPassagesAsync（上限付きの Meilisearch 要求 1 回）
        5. 版の確認、ハイブリッドの文章条件、PassageDeduplicator、上限
```

設計の前提となった確認結果（Meilisearch 1.57.0 で検証）:

- 文書単位の重複排除は文章インデックスへの**要求単位**の `distinct: "documentId"` で、インデックスに
  `distinctAttribute` はありません。文書内の検索は `distinct` を付けないだけで、インデックス設定には
  触れません。`documentId` は既にフィルター可能で、設定変更は不要です。
- ハイブリッド要求はそのたびにクエリを埋め込みます（エンジン側のキャッシュなし。フィルターや
  `attributesToSearchOn` でも変わりません）。`retrieveVectors` は `queryVector` を返しますが、
  .NET SDK 0.20 では取得できず、全ヒットのベクトルも返します。`vector` を渡すと埋め込みの呼び出しは
  0 回です。
- ハイブリッドの `_rankingScoreDetails` は `vectorSort` しか示さないため、キーワード一致の根拠には
  エンジンの強調表示を使います。

## 検索コンテキストとクエリベクトルの再利用

`SearchContext` は通常の検索が作成し、利用者の Blazor 回線（サーバーのメモリ）に保持されます。
ブラウザーに送ったり、ブラウザーから受け取ったりすることはないため、偽造できる識別子も利用者を
またぐアクセスもなく、上限や有効期限を管理する別のキャッシュもありません。検索またはセッションの
終了とともに消えます。関連箇所の取得はこの値だけを使い、クライアントからのフィルター、インデックス、
モード、しきい値、ベクトルは受け付けません。

コンテキストで最初のハイブリッドの展開時に、`QueryEmbeddingClient`（Lantern.Web）が Lantern の
ローカル埋め込みサーバー（Meilisearch の REST 埋め込みと同じエンドポイント、`{"text": …}` 要求、
モデル）でクエリを 1 回埋め込み、コンテキストに保存します。以降の展開では `vector` として送ります。
実際の Granite モデルで、Meilisearch がクエリを埋め込む場合と候補と順位スコア（小数 6 桁）が一致する
ことを確認しました。Production での計測では、最初の展開で埋め込み 1 回、以降は 0 回です（再利用
しなければ展開のたびに 1 回）。通常の検索は変わりません（ハイブリッドは 1 回、キーワードは 0 回）。
埋め込みの呼び出しに失敗した場合は、従来どおり Meilisearch がクエリを埋め込みます。

## 文書内の検索要求

```json
{
  "q": "<元のクエリ>",
  "filter": "documentId = \"<認可済みの ID>\" AND <元のカテゴリフィルター>",
  "attributesToSearchOn": ["content"],
  "attributesToRetrieve": ["id", "documentId", "content", "chunkIndex", "…位置フィールド…", "sourceSpans"],
  "attributesToCrop": ["content"], "attributesToHighlight": ["content"], "cropLength": 40,
  "showRankingScore": true, "limit": CandidateLimit + 1,
  "hybrid": { "embedder": "<コンテキストの埋め込み>", "semanticRatio": <コンテキストの比率> },
  "vector": [ … ],  "rankingScoreThreshold": max(設定値, コンテキストのしきい値)
}
```

- `documentId` の条件は認可済みの識別子からサーバーで組み立て、引用符とバックスラッシュを
  エスケープします。注入の試みは何にも一致しません（実際の Meilisearch で検証）。別の `documentId`
  のヒットは捨てます。
- キーワード一致は `content` だけを対象にするため、すべての文章が繰り返すタイトルの一致ですべての
  文章が該当することはありません。通常の検索の検索対象属性は変えていません。
- Meilisearch の順位スコアは文書ごとに他のヒットと独立に計算されるため、文書内の要求にも同じ
  しきい値を適用できます。代表の文章のスコアを要求間で比較することはしません。

## 文章の条件（ハイブリッド）

`MatchingPassageService.PassesHybridPolicy`: 強調表示された断片がクエリに文字どおり含まれる（NFKC、
大文字小文字を無視。"probe" に対する "proce" のような表記ゆれの一致は含めない）か、スコアが
`SemanticOnlyThreshold`（0.86）以上の候補を残します。`PassageRelevanceEvaluation`（カテゴリ
`Evaluation`。`LANTERN_EVAL_OUTPUT` を設定すると報告を出力）で選びました。3 文書、17 文章、
7 クエリで、継承した 0.6 のみでは 119 件中 104 件が無関係（適合率 0.13）、既定の条件では 14 件中
10 件が関連（適合率 0.71、再現率 0.67）でした。キーワードモードに追加の条件はありません。

## 重複の除去

`PassageDeduplicator.Select`（関連度順の貪欲法。各候補は既に残した文章とだけ比較し、連鎖的な統合や
文章の結合はしません）:

1. 同じチャンク ID
2. **検証済み**の元の座標の重なりが `OverlapThreshold` 以上: 各チャンクが再現する元の行（または
   同じワークシートの行）について `|A ∩ B| / min(|A|, |B|)`。UX-6 の `sourceSpans` を使います。離れた
   範囲は外接範囲ではなく行ごとに比較します。
3. 同じ記録位置の同一テキスト

行の対応がない行範囲は使いません。長い 1 行を分割した部分は同じ範囲を持ちながら別のテキストを含み、
旧形式のレコードは範囲しか持たないためです。ページやスライドが同じことは根拠にしません。代表の
チャンクを最初に扱うため、重なる候補に置き換えられることはありません。Lantern のチャンク分割は
チャンクを重複させない（`ChunkingOptions.OverlapTokens` は未使用）ため、実際には重なりの規則が働く
ことはまれで、重複レコードや将来の重複するチャンク分割に備えるものです。

## 版

チャンクは文書のインデックス時の更新日時を持ちます。いずれかの候補が検索結果の日時と 1 秒を超えて
異なる場合、結果は `Stale` となり、新旧を混ぜません。

## テスト

| 対象 | テスト |
|---|---|
| 設定、コンテキスト、重複除去（仕様の範囲 A～D、離れた範囲、ワークシート）、並び順 | `tests/Lantern.Core.Tests/Search/MatchingPassageTests.cs` |
| サービス: 認可（制限されたクローラー、Web の許可、取り消し、削除、偽造 ID）、上限、条件、ベクトル再利用、版の不一致、設定 | `MatchingPassages/MatchingPassageServiceTests.cs` |
| 実際の Meilisearch: フィクスチャ A（PDF の 12/28/46 ページ）、C（1 枚のスライドに 2 つの文章）、F（タイトルのみ）、G（同じタイトル）、I（旧形式）、フィルター注入、カテゴリ、同時実行、固定ベクトルでのハイブリッド | `MatchingPassages/PassageSearchIntegrationTests.cs`（`MeilisearchIntegration`） |
| 実際のモデル: ベクトル再利用の同等性、多言語、情報量の少ない文 | `MatchingPassages/PassageEmbeddingIntegrationTests.cs`（`EmbeddingIntegration`） |
| UI の描画と遅延読み込み | `MatchingPassages/MatchingPassageUiTests.cs` |

## MCP

変更ありません。このサービスは内部用で、MCP からは利用できません。
