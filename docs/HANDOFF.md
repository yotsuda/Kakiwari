# 引き継ぎ

## 0. 始めるとき

1. このファイルと `docs/DESIGN.md` を読む。
2. 下の「現在地」はスナップショット。HEAD・テスト数は実物で確かめる。
3. push はユーザーが行う。こちらからは push しない。

## 1. 現在地（2026-12-03）

試作 0.1。動くもの:

- 構文（red-green、完全に戻せる、ブロック単位の再利用）、binder、組版、SVG/PNG/PDF/一覧画像
- CLI: `guide`、`story`、`check [--json]`、`build`
- 言語サーバー: 診断、補完、ホバー、アウトライン、プレビュー送信（変わったスライドだけ）
- VS Code 拡張: 構文の色分け、プレビュー（カーソルのスライドに追従、クリックでソースへ、1/2/3 列）
- テスト 26 件（構文、意味、組版、キャッシュ、LSP を往復させる E2E）
- サンプル `samples/kakiwari.kwr`（12 枚、診断なし）

## 2. コマンド

```powershell
dotnet build Kakiwari.slnx
dotnet test Kakiwari.Tests
dotnet Kakiwari.Cli\bin\Debug\net10.0\kakiwari.dll build samples\kakiwari.kwr   # → samples\out\kakiwari\
# 拡張（開発時）
cd editors\vscode; npm install; npm run build
code --extensionDevelopmentPath=C:\MyProj\Kakiwari\editors\vscode C:\MyProj\Kakiwari
```

拡張は `editors/vscode/../../Kakiwari.Lsp/bin/Debug/net10.0/kakiwari-lsp.exe` を自動で見つける。
サーバーを作り直したら、開発用ウィンドウで「Developer: Reload Window」。

## 3. 次の一手の候補

DESIGN.md §7。ユーザーに決めてもらうこと: ライセンス、PPTX と MCP ツールのどちらを先にするか。
