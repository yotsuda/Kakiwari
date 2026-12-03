# 引き継ぎ

## 0. 始めるとき

1. このファイルと `docs/DESIGN.md` を読む。
2. 下の「現在地」はスナップショット。HEAD・テスト数は実物で確かめる。
3. push はユーザーが行う。こちらからは push しない。
4. **private で開発する**（2026-12-03 ユーザー決定）。LICENSE を置かない。Lily#（GPL）のコードを写さない。

## 1. 現在地（2026-12-03）

試作 0.2。動くもの:

- 構文（red-green、完全に戻せる、ブロック単位の再利用）、binder、組版、SVG/PNG/PDF/一覧画像
- 型 28 種: cover, divider, statement, number, chart, cards, steps, chevron, compare, list, table, quote, code,
  image, figure, photo, timeline, tree, flow, cycle, radial, venn, matrix, pyramid, funnel, text, split, closing
- split: 1 枚を 2〜3 列に分け、各列に好きな型（panel）を置く
- 図の型は共通の箇条書きで書け、1 語で型を変えられる（プレビューの「⇄ 型」ギャラリー）
- スライド単位の編集（DeckEditor、MCP の proposeDeck の `slides`）
- 編集できる PPTX の書き出し（CLI の build、VS Code の「Export to PowerPoint」）
- テーマ: `theme` ブロック / `.kwt` テンプレート。色、書体、ロゴ（反転版も）、フッター、章名
- 画像: 切り抜き（fit / focus）、写真の上の文字が読める暗さの自動調整、解像度の検査
- CLI: `guide`、`story`、`check [--json]`、`build`
- 言語サーバー: 診断、補完（テーマ・色・書体・値まで）、ホバー、アウトライン、プレビュー送信
- 本番用のビューア（kakiwari-show、Windows）: 発表者ビュー、進み具合、保存で即反映。VS Code の F5 で起動
- VS Code 拡張: 色分け、プレビュー（スライドをドラッグで並べ替え、Ctrl+Z で戻せる）。開発時はサーバーを一時フォルダへ複製して起動する（ビルドがロックされない）
- MCP サーバー（kakiwari-mcp）: readGuide / readDeck / proposeDeck / renderSlides / export（pptx・html・pdf）
- 書体の同梱（fonts/、OFL）、コードの色分け、1 ファイルの HTML 書き出し
- テスト 137 件（PPTX は Open XML の検証器にかける）
- サンプル: `samples/kakiwari.kwr`、`samples/acme/`（テンプレート）、`samples/images/`、`samples/diagrams.kwr`、`samples/charts.kwr`

## 2. コマンド

```powershell
dotnet build Kakiwari.slnx
dotnet test Kakiwari.Tests
dotnet Kakiwari.Cli\bin\Debug\net10.0\kakiwari.dll build samples\kakiwari.kwr   # → samples\out\kakiwari\
# 拡張を普段の VS Code に入れる（サーバーを同梱した VSIX を作ってインストール）
pwsh tools\Package-And-Install.ps1        # 初回は先に editors\vscode で npm install
# MCP サーバーを %LOCALAPPDATA%\Kakiwari\mcp に配置（登録コマンドを表示する）。動いていても配置できる:
# 使用中のファイルは *.old-<時刻> に退かす。新しい版は /mcp で再接続すると動く
pwsh tools\Deploy-Mcp.ps1
# 開発用ウィンドウで試すだけなら
code --extensionDevelopmentPath=C:\MyProj\Kakiwari\editors\vscode C:\MyProj\Kakiwari
```

拡張は、同梱のサーバー（無ければ `Kakiwari.Lsp/bin/Debug/net10.0`）を一時フォルダへ複製して起動する。
だから開いたままでもビルドや入れ直しができる。終わったら「Developer: Reload Window」。

## 3. 次の一手の候補

DESIGN.md §8。和文の分かち書き、VS Code の languageModelTools への登録、flow の長い辺が途中の箱を横切る問題。ライセンスは保留（private）。
