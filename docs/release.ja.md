# Lantern のリリース作成

リリースの利用者向け手順は [インストールと運用](deployment.ja.md) を参照してください。

[English](release.md)

`vMAJOR.MINOR.PATCH` 形式のタグを push すると Release ワークフローが起動します。
既存のタグを再ビルドする場合は、最新のリリース手順を含むブランチから手動実行し、
対象のタグを入力してください。いずれの場合もタグが指すコミットを検証して
ビルドします。アーカイブ名、同梱の `VERSION`、GitHub の下書きにはタグのバージョンを使います。

Windows のビルド、フォーマット検証、単体・コンポーネントテストと、
Linux の Meilisearch 結合テストがすべて成功すると、パッケージ作成が始まります。
タグを作成する前に [リリース判定手順](release-qualification.md) の残りの確認も行ってください。

## パッケージ名とローカルでの作成

| 対象 | アーカイブ | ワークフローの成果物 |
|---|---|---|
| Windows x64 | `Lantern-<version>-win-x64.zip` | `release-win-x64` |
| Linux x64 | `Lantern-<version>-linux-x64.tar.gz` | `release-linux-x64` |

各成果物にはアーカイブと対応する `.sha256` ファイルが含まれます。
対象コミットをチェックアウトして実行してください。各スクリプトは
`Lantern.Web` を Release 構成で発行し、対象 OS の .NET 10 ランタイム、
Meilisearch、設定テンプレート、起動スクリプト、インストール手順をまとめます。
CI のパッケージではオプションの GGUF モデルは別途入手してください。

Windows x64 では .NET 10、PowerShell と Python 3.11 以降を用意し、リリース判定の
完了後にリポジトリのルートから実行します。

```powershell
.\scripts\Build-Release.ps1 -Version 0.1.0 -SkipModel -SkipTests
python scripts/validate_release.py --version 0.1.0 --runtime win-x64
```

Linux x64 では .NET 10、Bash、Python 3.11 以降、`curl`、`jq`、`patchelf`、
`dpkg-deb` を用意し、リポジトリのルートから実行します。

```bash
bash scripts/Build-Release.sh 0.1.0
python3 scripts/validate_release.py --version 0.1.0 --runtime linux-x64
```

出力先は `artifacts/release/` です。検証には Python 3.11 以降が必要です。
両方の成果物を同じ出力先にそろえ、`--runtime` を省略すると全体を検証できます。

Linux パッケージの対象は glibc を使用する x64 環境です。同梱の .NET ランタイムも
ICU や OpenSSL などのシステムライブラリを使用します。
[Microsoft の Linux 依存関係一覧](https://learn.microsoft.com/en-us/dotnet/core/install/linux-scripted-manual#dependencies)
を参照してください。

## ワークフローの成果物と GitHub Release

各プラットフォームのジョブは最終アーカイブを検証し、展開したパッケージで
本番環境の起動と隔離環境でのバックアップ・復旧を確認してからアップロードします。
リリースジョブは両方をダウンロードして再検証し、対象タグの下書きに 4 ファイルを
添付します。続けて GitHub API で添付ファイルの名前とサイズを確認します。
組み込みトークンの権限はビルドジョブが `contents: read`、
下書きを作成するジョブが `contents: write` です。検証済みの下書きは管理者が公開します。

ファイルが見当たらない場合は
[Release ワークフローの実行一覧](https://github.com/taqu/Lantern/actions/workflows/release.yml)
で失敗またはスキップされたジョブを確認してください。リリース判定、結合テスト、
対象 OS のパッケージ検証、成果物のアップロードの順に確認します。両 OS の成果物が
そろっている場合は、リリースジョブのダウンロード、対象タグ、添付処理、最終検証を
確認してください。GitHub Releases の下書きは権限のあるアカウントで確認できます。
