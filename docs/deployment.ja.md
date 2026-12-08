# Lantern のインストールと運用

## クイックスタート

1. Windows x64 の ZIP または Linux x64 の tar.gz を展開します。
2. 展開先に書き込めるユーザーで、Windows では `.\start-lantern.ps1`、Linux では `./start-lantern.sh` を実行します。Linux の起動スクリプトには Bash、Python 3、curl が必要です。
3. 初回起動時に、配布テンプレートの `config/appsettings.example.json` から `config/appsettings.json` が自動生成されます。案内に従って管理者を作成します。
4. ブラウザーで `http://127.0.0.1:5000/account/login` を開き、作成した管理者でログインします。設定画面は `/admin/settings` にあります。

リリースの標準実行環境は `Production` です。本番環境で障害を回避するために `Development` へ変更する運用はサポートされません。既定のループバック HTTP はローカル利用向けです。HTTP を使う場合はローカルまたは隔離された信頼できる環境に限定し、ネットワークからアクセスできる場合は HTTPS を強く推奨します。 [インストールの詳細（英語）](INSTALL.md)

## 設定と管理

ハイブリッド検索を使うには、別途配布される Granite GGUF モデルをインストールディレクトリの `models/` に置き、`config/appsettings.json` の `Embedding:Enabled` と `HybridSearch:Enabled` を `true` に設定します。Linux ではシステムの OpenMP ランタイム（Debian・Ubuntu では `libgomp1`）も必要です。

設定を変更するには、インストールディレクトリ内の `config/appsettings.json` を編集してサービスを再起動します。2 回目以降の起動では既存の設定が保持され、配布テンプレートが更新されても自動で上書きされません。旧バージョンの設定（Windows では `%ProgramData%\Lantern\config\appsettings.json`、Linux では `/etc/lantern/appsettings.json`）は自動的に検出され、移行するまでそのまま使われます。

| 設定 | 既定値 | 動作 |
| --- | --- | --- |
| `Security:RequireHttps` | `false` | HTTP と HTTPS を許可し、HTTPS のクッキーに `Secure` を設定します。`true` では HTTPS を必須とし、HTTP を 400 で拒否します。 |
| `Security:TrustedProxies` | `""` | TLS を終端する直前のプロキシの IP アドレスをカンマ区切りで指定します。 |
| `Urls` | `http://127.0.0.1:5000` | Kestrel の明示的なエンドポイントがない場合の待受 URL です。 |

HTTPS の必須化は実行環境名から独立しています。必須化した場合は認証・偽造防止クッキーに `Secure` が付き、通常のホスト名への HTTPS 応答で HSTS が有効になります。モードを切り替えた後は、ログインし直してください。管理者認証とフォームの偽造防止はどちらのモードでも有効です。 [管理者リファレンス（英語）](administration.md)

## HTTPS とリバースプロキシ

Kestrel で直接 TLS を使う場合は `Security:RequireHttps` を `true` にして、`Kestrel:Endpoints` に HTTPS の URL と、クライアントが信頼する証明書を設定します。PFX のパスワードは `Kestrel__Endpoints__Https__Certificate__Password` 環境変数で渡せます。プロキシを指定しない場合、HTTPS の待受が確立できなければ Lantern の起動は失敗します。

同一ホストでプロキシが TLS を終端する場合は、Lantern の待受を `http://127.0.0.1:5000` にし、次の設定を追加します。

```json
{
  "AllowedHosts": "search.example.org",
  "Security": {
    "RequireHttps": true,
    "TrustedProxies": "127.0.0.1"
  }
}
```

プロキシは公開ホスト名を検証して upstream に渡し、クライアントから受け取った `X-Forwarded-For` と `X-Forwarded-Proto` を実際の接続情報で上書きします。Lantern は指定された直前の IP からの 1 ホップ分を受け付けます。別ホストのプロキシを利用する場合はファイアウォールでバックエンドへのアクセスを制限します。ASP.NET Core の自動転送ヘッダー設定は無効にし、公開 HTTP から HTTPS へのリダイレクトはプロキシで設定します。Blazor の接続には WebSocket の転送と適切なタイムアウトが必要です。 [Kestrel と nginx の設定例（英語）](security.md#https-deployment)

## トラブルシューティング

- ログインページが HTTP 400 を返す場合は `Security:RequireHttps` とアクセス先の URL を確認します。プロキシ構成では両方の転送ヘッダーと直前のプロキシ IP を確認します。
- Meilisearch が起動しない場合は Lantern のログと管理画面の **System Status** を確認します。実行ファイルの OS とアーキテクチャ、ポート競合、データディレクトリとマスターキーファイルの権限、Meilisearch のバージョンと既存 DB の互換性を調べます。再起動上限に達した場合は原因を修正して Lantern を再起動します。既存 DB は保持し、移行手順に従ってください。
- ハイブリッド検索が利用できない場合は `Embedding:ModelPath`、モデルの読み込み状態、Meilisearch から埋め込みサーバーへの接続を確認します。キーワード検索は埋め込みサーバーと独立して確認できます。

[運用と障害対応の詳細（英語）](operations.md)
