using System.Globalization;
using Lantern.DesktopProtocol;

namespace Lantern.DesktopHelper;

/// <summary>English and Japanese strings for the confirmation dialog and top-level messages.</summary>
public static class Text
{
    public static bool Japanese(CultureInfo? culture = null) =>
        (culture ?? CultureInfo.CurrentUICulture).TwoLetterISOLanguageName == "ja";

    /// <summary>Inline English/Japanese pair for messages shown in error dialogs.</summary>
    public static string L(string en, string ja) => Japanese() ? ja : en;

    private static readonly Dictionary<string, (string En, string Ja)> Strings = new()
    {
        ["product"] = ("Lantern Desktop Helper", "Lantern Desktop Helper"),
        ["q.OpenOriginal"] = ("Open the original document?", "元のドキュメントを開きますか？"),
        ["q.RevealFile"] = ("Show the file in its folder?", "ファイルをフォルダーで表示しますか？"),
        ["q.OpenDirectory"] = ("Open the containing folder?", "格納フォルダーを開きますか？"),
        ["q.OpenInEditor"] = ("Open the file in the editor?", "エディターでファイルを開きますか？"),
        ["btn.OpenOriginal"] = ("Open", "開く"),
        ["btn.RevealFile"] = ("Show in folder", "フォルダーで表示"),
        ["btn.OpenDirectory"] = ("Open folder", "フォルダーを開く"),
        ["btn.OpenInEditor"] = ("Open in editor", "エディターで開く"),
        ["btn.cancel"] = ("Cancel", "キャンセル"),
        ["label.server"] = ("Server", "サーバー"),
        ["label.document"] = ("Document", "ドキュメント"),
        ["label.file"] = ("File", "ファイル"),
        ["label.folder"] = ("Folder", "フォルダー"),
        ["label.location"] = ("Location", "位置"),
        ["label.application"] = ("Application", "アプリケーション"),
        ["app.OpenOriginal"] = ("Default application for {0} files", "{0} ファイルの既定のアプリケーション"),
        ["app.RevealFile.win"] = ("File Explorer", "エクスプローラー"),
        ["app.RevealFile.linux"] = ("File manager", "ファイルマネージャー"),
        ["app.OpenInEditor"] = ("Visual Studio Code", "Visual Studio Code"),
        ["loc.lines"] = ("Lines {0}–{1}", "{0}～{1} 行"),
        ["loc.line"] = ("Line {0}", "{0} 行"),
        ["loc.page"] = ("Page {0}", "{0} ページ"),
        ["loc.slide"] = ("Slide {0}", "スライド {0}"),
        ["warn.navigation"] = ("The application opens the file; Lantern cannot move to {0} automatically.", "ファイルは開きますが、{0} への自動移動はできません。"),
        ["warn.changed"] = ("The file has changed since Lantern indexed it. The location may differ.", "このファイルは Lantern のインデックス作成後に変更されています。位置が異なる場合があります。"),
        ["warn.network"] = ("This file is on a network share. Your Windows account is used to access it.", "このファイルはネットワーク共有上にあります。アクセスには Windows アカウントが使用されます。"),
        ["warn.folder"] = ("The folder may contain other files you can access with your account.", "フォルダーには、あなたのアカウントでアクセスできる他のファイルが含まれている場合があります。"),
        ["error.title"] = ("Lantern Desktop Helper", "Lantern Desktop Helper"),
        ["error.prefix"] = ("The action could not be completed.", "操作を完了できませんでした。"),
    };

    public static string Get(string key, CultureInfo? culture = null) =>
        Strings.TryGetValue(key, out var value) ? (Japanese(culture) ? value.Ja : value.En) : key;

    public static string Format(string key, params object[] args) =>
        string.Format(CultureInfo.CurrentCulture, Get(key), args);

    public static string? Location(LaunchLocation? location)
    {
        if (location == null) return null;
        if (location.StartLine is int s && location.EndLine is int e)
            return s == e ? Format("loc.line", s) : Format("loc.lines", s, e);
        if (location.Page is int p) return Format("loc.page", p);
        if (location.Slide is int sl) return Format("loc.slide", sl);
        return null;
    }
}
