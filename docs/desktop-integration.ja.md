# デスクトップ連携（管理者向け説明とプロトコル リファレンス）

[English](desktop-integration.md)

デスクトップ連携を使うと、許可されたユーザーが、オプションの [Lantern Desktop Helper](desktop-helper.ja.md) を通じて、インデックス済みのファイルをローカル アプリケーションで開けます。操作は「元のファイルを開く」「フォルダーで表示」「格納フォルダーを開く」「エディターで開く」（VS Code で該当行に移動）の 4 つです。このページでは、管理者が有効にする設定、認可の仕組み、ブラウザー・サーバー・Helper 間のプロトコルを説明します。

デスクトップ連携は**既定で無効**です。無効のままのサーバーの動作は、これまでとまったく変わりません。

## 有効にする

1. `config/appsettings.json` に次を追加します。

   ```json
   "DesktopIntegration": {
     "Enabled": true,
     "ServerId": "office"
   }
   ```

2. **管理 → クローラー → 編集** で、ユーザーのコンピューターでファイルを開いてよいファイル クローラーごとに **Allow Desktop Helper Access** をオンにします。これは **Allow Document Access**（プレビューとダウンロード）とは別の設定です。Web クローラーではデスクトップ操作は提供されません。
3. ユーザーに **Server ID**、サーバーの URL、クローラーごとの **Root ID** を伝えます。3 つともクローラーの詳細ページに表示され、そのままコピーできる `lantern-helper root add` コマンドも表示されます。

`appsettings.json` を変更したら Lantern を再起動してください。無効な値（たとえば 10～300 秒の範囲外のチケット有効期間）を指定すると、わかりやすいエラーで起動が停止します。

### オプション

| 設定 | 既定値 | 意味 |
|------|--------|------|
| `Enabled` | `false` | 全体のスイッチ。false の場合、エンドポイントは `404 {"error":"disabled"}` を返し、デスクトップ用の UI は表示されません。 |
| `ServerId` | `lantern` | `lantern://` リンクに含まれる識別子。ユーザーはこの ID でサーバーを信頼します。英小文字、数字、`-`、`_` を使い、変更しないでください。 |
| `AllowAnonymousLaunchTickets` | `false` | 既定では、サインインした管理者だけがデスクトップ操作を使えます。true にすると、信頼できる社内環境で匿名ユーザーにも提供します。クローラーと操作の規則は引き続き適用されます。 |
| `AllowOpenOriginal` / `AllowRevealFile` / `AllowOpenDirectory` / `AllowOpenInEditor` | `true` | 個々の操作をサーバー全体で無効にします。 |
| `LaunchTicketLifetimeSeconds` | `60` | チケットの有効期間（10～300 秒）。 |
| `MaxOutstandingTickets` | `1024` | メモリに保持する未使用チケットの上限。 |
| `RateLimiting.Enabled` / `RequestsPerMinute` | `true` / `30` | クライアント アドレスごとの 1 分間の固定ウィンドウ。発行と引き換えで共有します。 |

## 認可

サーバーはすべての操作を 2 回認可します。ブラウザーや Helper が権限を広げることはできません。

**チケットの発行時**（検索ページから `POST /api/desktop/launch-tickets`）:

- デスクトップ連携が有効で、その操作が許可されている。
- 呼び出し元が管理者（Cookie セッション）であるか、匿名チケットが許可されている。
- 要求に偽造防止トークンが含まれ、本文が 4 KB 未満の JSON で、未知のフィールドを含まない。
- ドキュメントが存在し、**Allow Desktop Helper Access** が有効なファイル クローラーに属し、ファイルがクローラーのルートの下に今も存在する。
- パッセージ単位の操作では、パッセージがそのドキュメントに属している。行、ページ、スライドはインデックスから取得します。

**Helper が引き換えるとき**（`POST /api/desktop/launch-tickets/redeem`）:

- チケットが既知で、期限内で、未使用である。引き換え時にチケットはアトミックに削除されるため、1 回しか使えません。
- 操作が引き続き許可され、クローラーが引き続きデスクトップ アクセスを許可し、ファイルが今も存在する。
- 管理者のチケットの場合、要求した管理者セッションが現在も有効である。再サインイン、セッションの失効、パスワードのリセットでセッション スタンプが変わり、未使用のチケットは失効します。

サーバーが保持するのは、各チケットの SHA-256 検証値だけで、メモリ上にのみ保存します。サーバーを再起動すると未使用のチケットはすべて無効になります。応答には `Cache-Control: no-store` が付きます。監査ログには、結果、ドキュメント ID、操作、要求者の種類、所要時間、8 文字のチケット参照値を記録します。チケットそのものや絶対パスは記録しません。

Lantern が操作を認可し、ユーザー自身の OS アカウントがファイルへのアクセスを認可します。Helper はユーザーとして実行されるため、エクスプローラーで `\\fileserver\projects` を読めないユーザーは、Lantern 経由でも開けません。

## プロトコル

### 起動 URI

```text
lantern://open?version=1&server=<server-id>&ticket=<43 文字の base64url>
```

URI は完全に一致する必要があります。ほかのパラメーター、重複、パーセント エンコード、フラグメントは使えず、長さは 512 文字以内です。パス、ドキュメント ID、サーバーの URL は含みません。サーバーの URL は、Helper が自分の信頼済みサーバー一覧から取得します。

### チケットの発行

```http
POST /api/desktop/launch-tickets
Content-Type: application/json
RequestVerificationToken: <偽造防止トークン>

{"documentId":"...","operation":"OpenInEditor","chunkId":"..."}
```

成功すると `200 {"activationUri":"lantern://open?...","expiresAt":"..."}` を返します。エラーは `{"error":"<code>"}` の形式です:
`invalid_request`、`antiforgery`、`unsupported_operation`（400）、`passage_mismatch`（400）、`forbidden`（403）、`operation_disabled`（403）、`not_found`（404）、`unsupported_source`（422）、`too_many_outstanding_tickets`（429）、`rate_limited`（429）、`disabled`（404）。

### 引き換え

```http
POST /api/desktop/launch-tickets/redeem
Content-Type: application/json

{"ticket":"<43 文字>","protocolVersion":1}
```

1 回限りのチケット自体が資格情報になるため、引き換えのエンドポイントには Cookie も偽造防止トークンも不要です。成功時の応答は起動情報（launch descriptor）です。

```json
{
  "protocolVersion": 1,
  "documentId": "425a1b20...",
  "operation": "OpenInEditor",
  "source": {
    "kind": "Filesystem",
    "platform": "Windows",
    "rootId": "cb8fbeb8-0bb3-4d26-9e5a-8883d4e32036",
    "relativePath": "src/lighting.hlsl",
    "revision": { "lastWriteTimeUtc": "2026-12-04T07:46:30Z", "size": 243 }
  },
  "location": { "startLine": 42, "endLine": 57, "page": null, "slide": null },
  "displayName": "lighting.hlsl"
}
```

エラー: `invalid_request`、`unsupported_version`、`invalid_ticket`（400、未知または使用済み）、`expired`（410）、`revoked`（403）、`not_found`（404）、`rate_limited`（429）、`disabled`（404）。

起動情報は厳密に解析されます。未知のメンバー、大文字・小文字が異なる操作名はエラーです。相対パスに、空の要素、`.`、`..`、バックスラッシュ、制御文字、双方向テキストの制御文字を含む要素がある場合もエラーです。`rootId` はクローラーの ID で、Helper はそのサーバーに対してユーザーが承認したフォルダーにだけ対応付けます。`platform` はサーバー側のプラットフォームで、Helper は自分が動作しているプラットフォームの規則でパスの各要素を検証します。

### ルート識別子

クローラーの ID は変わらないため、安定したルート識別子として使います。クローラーのルート パスを変更しても Root ID は変わらず、ユーザーの承認も同じクローラーを指したままです。新しいルートが別の共有の場合は、ユーザーに `lantern-helper root remove` と `root add` で対応付けを更新してもらってください。Lantern は、サーバーのパスの接頭辞をローカルの接頭辞に自動で対応付けることはしません。

## ネットワークと TLS

- Helper は、ユーザーのコンピューターに構成されたサーバー URL に、OS の証明書検証と OS のプロキシ設定を使って接続します。リダイレクトには従わないため、公開 URL を正確に構成してください。
- リバース プロキシの背後でも、引き換えのエンドポイントに特別な設定は不要です（Cookie を使わない通常の JSON POST です）。ただし、プロキシは `Security:TrustedProxies` に登録してください。レート制限はクライアント アドレスごとに数えるため、転送元のアドレスがわからないと、全ユーザーがプロキシ 1 台分の上限を共有することになります。
- Helper が `http://` を受け付けるのは、明示的に許可したループバック アドレスだけです。本番環境では HTTPS を使用してください（[security.md](security.md) を参照）。

## Helper を使わない場合

Lantern は、ユーザーが Helper を持っているかどうかを検出できず、検出しようともしません。Helper のないユーザーにもデスクトップ操作は表示されますが、クリックしても何も起きないか、ブラウザーが `lantern:` を扱うアプリケーションがないと表示します。クリック後に表示されるメッセージで、何も起きない場合は Helper が必要であることを伝え、**パスのコピー**を案内します。プレビュー、ダウンロード、パスのコピーはデスクトップ連携に依存しません。

## サーバーのアップグレード

移行 `AddFileCrawlerDesktopAccess` で、クローラーごとのフラグが値 `false` で追加されます。そのため、既存のクローラーは、管理者が有効にするまでデスクトップ アクセスを持ちません。`protocolVersion` が 1 のままである限り、古い Helper も動作します。将来、互換性のないバージョンになった場合は、誤って解釈せずに `unsupported_version` で拒否します。
