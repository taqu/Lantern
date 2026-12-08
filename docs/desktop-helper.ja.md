# Lantern Desktop Helper

[English](desktop-helper.md)

Lantern Desktop Helper は、ユーザーごとにインストールする小さなオプションのプログラムです。Helper を使うと、Lantern の検索結果から次の操作ができます。

| 操作 | コンピューター上で起きること |
|------|------------------------------|
| **元のファイルを開く** | 元のファイルを既定のアプリケーション（PDF ビューアーや Word など）で開きます。 |
| **フォルダーで表示** | エクスプローラーまたはファイル マネージャーを開き、ファイルを選択した状態で表示します。 |
| **格納フォルダーを開く** | ファイルを格納しているフォルダーを開きます。 |
| **エディターで開く** | テキスト ファイルやソース ファイルを Visual Studio Code で開き、該当行に移動します。 |

元のファイルを開く操作は**ダウンロードではありません**。Lantern がファイルをブラウザーに送ることはありません。Helper は、ネットワークまたはディスク上の元の場所にあるファイルを、あなた自身の Windows / Linux アカウントで開きます。エクスプローラーやファイル マネージャーで自分では開けないファイルは、Helper でも開けません。

ブラウザーだけで使える操作（プレビュー、ダウンロード、パスのコピー）は、Helper がなくてもこれまでどおり使えます。

## 仕組み

1. Lantern で操作をクリックすると、ブラウザーが Lantern サーバーに 1 回限りの**起動チケット**を要求します。サーバーは、そのドキュメントに対してその操作が許可されているかを確認します。
2. ブラウザーが `lantern://open?...` リンクを開きます。リンクに含まれるのはサーバー名とチケットだけで、ファイル パスは含まれません。
3. OS が Helper を起動します。Helper はサーバーを信頼しているかを確認してから、チケットをドキュメント情報と交換します。チケットは 1 回だけ有効で、約 1 分で期限切れになります。
4. Helper は、**あなたが**承認したフォルダーにドキュメントを対応付けてファイルを確認し、サーバー、操作、ファイル名、ローカル パスを示す確認ダイアログを表示します。
5. **開く**を選んだ場合にだけファイルを開きます。既定のボタンは**キャンセル**です。

Helper はその 1 回の要求のためだけに実行され、終了します。サービスのインストール、サインイン時の自動起動、ネットワーク ポートの待ち受け、サーバーへのポーリングは行いません。

## 必要条件

- Windows 10/11 x64、またはグラフィカルなデスクトップ セッション（X11 / Wayland）がある Linux x64。
- Linux では、確認ダイアログに `zenity` または `kdialog` が必要です。ファイルを開くには `gio` または `xdg-open`、フォルダーでの表示には freedesktop の `FileManager1` D-Bus インターフェイス（`gdbus`）を使います。GNOME、KDE、Xfce、Cinnamon など一般的なデスクトップには含まれています。ダイアログ ツールがない場合、Helper は確認なしで操作するのではなく、操作を拒否します。
- Lantern 管理者がデスクトップ連携を有効にしている必要があります（[desktop-integration.ja.md](desktop-integration.ja.md) を参照）。
- **エディターで開く**を使う場合は Visual Studio Code。

Helper は自己完結型の単一ファイルで、.NET ランタイムは不要です。

## インストール

リリース ページから `lantern-desktop-helper-<version>-win-x64.zip` または `...-linux-x64.tar.gz` をダウンロードし、`.sha256` ファイルで検証してから一時フォルダーに展開します。インストーラーが Helper をユーザーごとの固定の場所にコピーします。展開したフォルダーから Helper を登録しないでください。

### Windows

```powershell
Get-FileHash .\lantern-desktop-helper-1.0.0-win-x64.zip -Algorithm SHA256   # .sha256 ファイルの値と比較
Expand-Archive .\lantern-desktop-helper-1.0.0-win-x64.zip $env:TEMP\lantern-helper
cd $env:TEMP\lantern-helper\lantern-desktop-helper
powershell -NoProfile -ExecutionPolicy Bypass -File .\install.ps1 `
    -ServerId lantern -ServerUrl https://lantern.example.com -ServerName "Office Lantern"
```

`-ExecutionPolicy Bypass` はこの PowerShell プロセスだけに適用され、システムのポリシーは変更しません。管理者権限は不要です。

インストーラーは次を行います。

- `lantern-helper.exe` を `%LOCALAPPDATA%\Programs\Lantern Desktop Helper` にコピーします。
- 現在のユーザーの `HKEY_CURRENT_USER\Software\Classes\lantern` に `lantern:` スキームを登録します。
- 必要に応じて、サーバーの信頼、フォルダーの承認（`-RootId`、`-LocalRoot`）、エディターの設定（`-EditorPath`）を行います。
- `lantern-helper status` の結果を表示します。

### Linux

```bash
sha256sum -c lantern-desktop-helper-1.0.0-linux-x64.tar.gz.sha256
tar -xzf lantern-desktop-helper-1.0.0-linux-x64.tar.gz
cd lantern-desktop-helper
./install.sh --server-id lantern --server-url https://lantern.example.com --server-name "Office Lantern"
```

root ではなく、普段使っているデスクトップ ユーザーで実行してください。インストーラーは次を行います。

- Helper を `~/.local/opt/lantern-desktop-helper` にコピーし、`~/.local/bin/lantern-helper` にリンクを作成します。
- `~/.local/share/applications/lantern-desktop-helper.desktop`（メニューには表示されません）を作成します。
- `xdg-mime` で `x-scheme-handler/lantern` の既定に設定します。xdg-utils がない場合は `~/.config/mimeapps.list` を編集します。
- 必要に応じて、サーバーの信頼、フォルダーの承認（`--root-id`、`--local-root`）、エディターの設定（`--editor-path`）を行います。

## 構成

構成は、あなただけが書き込める JSON ファイルです。

| プラットフォーム | 場所 |
|------------------|------|
| Windows | `%LOCALAPPDATA%\Lantern\DesktopHelper\config.json` |
| Linux | `$XDG_CONFIG_HOME/lantern-desktop-helper/config.json`（既定は `~/.config/...`、モード 600） |

直接編集せず、コマンドで管理してください。パッケージ内の `config.example.json` に形式の例があります。

### サーバーを信頼する

```text
lantern-helper trust add --id lantern --url https://lantern.example.com --name "Office Lantern"
```

- `--id` はサーバーの **Server ID** と同じにする必要があります。Server ID は管理者に確認してください。各クローラーの詳細ページにも表示されます。
- アドレスは `https://` である必要があります。`http://` は `localhost` / ループバックに限り、`--allow-loopback-http` を指定した場合だけ使えます。
- 証明書は OS の検証機能で確認します。自己署名証明書が自動的に信頼されることはありません。組織の CA 証明書を OS の信頼ストアにインストールしてください。
- 信頼していないサーバーを指す `lantern://` リンクは拒否されます。

### フォルダーを承認する

Lantern サーバーが Helper にローカル パスを指定することはありません。サーバーが伝えるのは「ルート *R* の下のファイル `docs/a.pdf`」という情報だけです。ルート *R* がこのコンピューターのどこにあるかは、あなたが決めます。

```text
lantern-helper root add --server lantern --root-id 3f2a1c4e-... --path "D:\Shared\Projects"
```

**Root ID** と実行するコマンドは、管理者向けのクローラー詳細ページに表示されます。開けるのは承認したフォルダーの下にあるファイルだけです。ネットワーク パス（`\\server\share\...`）には `--allow-network` も必要です。Helper は、シンボリック リンク、ジャンクション、代替データ ストリーム、デバイス パス、Windows の予約名、`..` によるたどりをすべて拒否します。ファイルのサイズや更新日時がインデックス作成時と異なる場合は、確認ダイアログで変更されていることを警告します。

### エディターを設定する

```text
lantern-helper editor set --path "C:\Users\me\AppData\Local\Programs\Microsoft VS Code\Code.exe"
lantern-helper editor set --path /usr/bin/code
```

対応しているのは Visual Studio Code だけです。Windows では `code.cmd` スクリプトではなく `Code.exe` を指定してください。

### その他のコマンド

```text
lantern-helper status        # 登録状態、構成ファイルのパス、信頼済みサーバー
lantern-helper config show   # 構成を表示
lantern-helper config path
lantern-helper trust remove --id lantern
lantern-helper root remove --server lantern --root-id 3f2a1c4e-...
lantern-helper editor clear
lantern-helper log enable    # 診断ログ（最大 256 KB、config.json と同じフォルダー）
lantern-helper log disable
lantern-helper version
```

終了コード: 0 成功、1 失敗または拒否、2 使い方の誤り、3 ユーザーがキャンセル、4 別の起動を処理中。

## Helper が拒否するもの

Helper は、あなたが確認していないものを実行しません。さらに次の操作を拒否します。

- 実行ファイル、スクリプト、ショートカット、インストーラー（`.exe`、`.bat`、`.ps1`、`.sh`、`.lnk`、`.url`、`.desktop`、`.msi`、`.jar` など）を既定のアプリケーションで開くこと。これらにも**フォルダーで表示**と**格納フォルダーを開く**は使えます。
- マクロ有効の Office ファイル（`.docm`、`.xlsm`、`.pptm` など）とスライド ショー（`.ppsx`）を既定のアプリケーションで開くこと。
- 拡張子に関係なく、内容がプログラムのように始まる（`MZ`、ELF、`#!`）ファイルを開くこと。
- 1 つの起動を処理している間に次の起動を受け付けること（クリックを繰り返してもダイアログが重ならないようにするため）。
- サーバーのリダイレクトに従うこと、Cookie を送ること、16 KB を超える応答を受け取ること。

## ブラウザー

通常、ブラウザーは `lantern://` リンクを Helper に渡す前に確認を表示します。

- **Edge と Chrome** は「Lantern Desktop Helper を開きますか?」と表示します。Lantern サイトに対する選択を記憶させることもできますが、記憶させるのは自組織の Lantern サーバーの場合だけにしてください。
- **Firefox** は初回にアプリケーションの選択画面を表示します。Lantern Desktop Helper を選んでください。

Lantern はチケットを取得してからリンクを開きます。ブラウザーが 2 段階目を止めた場合、ボタンの下のメッセージに、チケットの期限まで**もう一度起動**が表示されます。何も起きない場合は、Helper がインストールまたは登録されていない可能性があります。`lantern-helper status` を実行してください。

## アップグレード

新しいパッケージのインストーラーを実行します。プログラムを置き換えて再登録し、`config.json` は残すため、信頼済みサーバー、承認済みフォルダー、エディター、ログの設定は引き継がれます。元に戻すには、古いパッケージのインストーラーを同じ方法で実行します。構成ファイルの形式にはバージョンがあり、Helper は理解できないファイルを推測で解釈せずに拒否します。

Helper が自分自身をダウンロードしたり更新したりすることはありません。

## アンインストール

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File "$env:LOCALAPPDATA\Programs\Lantern Desktop Helper\uninstall.ps1"   # config.json は残す
powershell -NoProfile -ExecutionPolicy Bypass -File "$env:LOCALAPPDATA\Programs\Lantern Desktop Helper\uninstall.ps1" -RemoveConfiguration
```

```bash
~/.local/opt/lantern-desktop-helper/uninstall.sh                         # 構成は残す
~/.local/opt/lantern-desktop-helper/uninstall.sh --remove-configuration
```

アンインストールで削除されるのは、Helper 自身が作成した登録だけです。他のプログラムが登録した `lantern:` ハンドラーや、他のプログラムを指す `mimeapps.list` のエントリには触れません。

## トラブルシューティング

| 症状 | 確認すること |
|------|--------------|
| Lantern にデスクトップ操作が表示されない | 管理者がデスクトップ連携を有効にしていない、クローラーで Desktop Helper へのアクセスが許可されていない、またはサインインしていない。 |
| クリックしても何も起きない | `lantern-helper status`。Linux では `xdg-mime query default x-scheme-handler/lantern` も確認。 |
| 「サーバー 'x' はこのコンピューターで信頼されていません」 | 管理者から聞いた Server ID で `lantern-helper trust add --id x ...` を実行。 |
| 「格納フォルダーはこのコンピューターで承認されていません」 | 管理者が示す Root ID で `lantern-helper root add ...` を実行。 |
| 「起動リンクの有効期限が切れました」/「既に使用されています」 | 操作をもう一度クリック。チケットは約 1 分間、1 回だけ有効。 |
| ファイルが変更されているという警告 | 前回のクロール後にファイルが編集された。次のクロールまで行番号がずれることがある。 |
| 「Lantern サーバーに接続できませんでした」 | `config show` の URL とサーバー証明書を確認。OS のプロキシ設定が使われる。 |
| Linux で確認ダイアログが出ない | `zenity` または `kdialog` をインストール。グラフィカル セッションが必要。 |

`lantern-helper log enable` を実行すると、起動ごとに所要時間と結果が 1 行ずつ記録されます。チケットは記録されません。問題を報告するときに添付してください。

一部の検証エラー（パスの構成要素の拒否など、通常は発生しない安全上の拒否）は英語で表示されます。

## セキュリティの要点

- Lantern は操作ごとにサーバー側で認可します。チケットは 1 回使うか 1 分たつと無効になります。
- Helper は、あなたが追加したサーバーだけを信頼し、承認したフォルダーの下のファイルだけを開き、毎回確認します。
- OS のアクセス許可はそのまま適用されます。Helper はあなたの権限で実行され、昇格することはありません。
- パッケージにはコード署名がありません。リリースごとに公開される SHA-256 チェックサムで検証してください。

管理者向けの説明とプロトコルは [desktop-integration.ja.md](desktop-integration.ja.md)、セキュリティ モデルは [security.md](security.md) を参照してください。
