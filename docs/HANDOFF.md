# 引き継ぎ

## 0. 始めるとき

1. このファイルと `docs/DESIGN.md` を読む。
2. 下の「現在地」はスナップショット。HEAD・テスト数は実物で確かめる。
3. push はユーザーが行う。こちらからは push しない。
4. **private で開発する**（2026-12-03 ユーザー決定）。LICENSE を置かない。Lily#（GPL）のコードを写さない。

## 1. 現在地（2026-12-03）

試作 0.2。動くもの:

- 構文（red-green、完全に戻せる、ブロック単位の再利用）、binder、組版、SVG/PNG/PDF/一覧画像
- 型 30 種、名前は `分類/名前`（DESIGN 5.3g）: deck/{cover,divider,closing}, text/{statement,plain,quote,code},
  list/{cards,stats}, process/{steps,chevron,cycle,timeline,gantt,flow,funnel}, relation/{venn,radial,matrix,compare},
  hierarchy/{tree,pyramid}, chart/{column,bar,line,pie,table}, picture/{image,figure,photo}, layout/split
- すべての型が同じ中身（point, sub, body, `- 項目` の木, 表の行, コード, edge）を読む。描けない中身はエラーにせず KW211（情報）
- layout/split: 1 枚を 2〜3 列に分け、各列に好きな型（panel）を置く
- 型名の上で Ctrl+Shift+↑/↓ で全型を順に（端で止まる）、Ctrl+Shift+PgUp/PgDn で分類の先頭へ。プレビューの「⇄ 型」ギャラリーは分類の見出しつき
- スライド単位の編集（DeckEditor、MCP の proposeDeck の `slides`）
- 編集できる PPTX の書き出し（CLI の build、VS Code の「Export to PowerPoint」）。VS Code のプレビューの見出しの「Export…」で PowerPoint・HTML・PDF を選んで書き出す
- テーマ: `theme` ブロック / `.kwt` テンプレート。色、書体、ロゴ（反転版も）、フッター、章名
- 画像: 切り抜き（fit / focus）、写真の上の文字が読める暗さの自動調整、解像度の検査
- CLI: `guide`、`story`、`check [--json]`、`build`
- 言語サーバー: 診断、補完（テーマ・色・書体・値まで）、ホバー、アウトライン、プレビュー送信
- 本番用のビューア（kakiwari-show、Windows）: 発表者ビュー、進み具合、保存で即反映。VS Code の F5 で起動
  - 画面: 発表者ツールの「⇄ 画面を入れ替え」か S で、スライドショーと発表者ツールのモニタを交換（モニタ 1 台なら前面を切り替え）。3 台以上は M か「スライドショー: ディスプレイ n」で次のモニタへ。
    配置はモニタの組み合わせごとに `%LOCALAPPDATA%\Kakiwari\show-screens.txt` に覚える。既定は発表者を主モニタ、スライドを横長の別モニタ。抜き差しすると配置し直す
  - 最後のスライドから送ると黒い画面（← で戻る）。HTML も同じ。タイマーは最初のクリックで始まる
- VS Code 拡張: 色分け、プレビュー（スライドをドラッグで並べ替え、Ctrl+Z で戻せる）。開発時はサーバーを一時フォルダへ複製して起動する（ビルドがロックされない）
- MCP サーバー（kakiwari-mcp）: readGuide / readDeck / proposeDeck / renderSlides / export（pptx・html・pdf）
- 書体の同梱（fonts/、OFL）、コードの色分け、1 ファイルの HTML 書き出し
- slide 行の CodeLens: 発表でのページ（`p. 3 / 12`、スライドに印刷される番号）。`@skip` は「skipped · not presented」
- 画面の言葉は英語が元で、表示言語が日本語なら日本語（VS Code 拡張・CodeLens・ビューア。DESIGN 7）
- 動きのテーマ: `deck` の `motion calm | lively | none`。部分の出方は型が決める（棒は軸から伸び、扇は開き、カードは浮き上がる）。ビューア・HTML・PPTX で動く（DESIGN 5.3）
- テスト 272 件
- 印（`@key`, `@muted`, `@todo(…)`, `@build`, `@build(focus)`, `@step(n)`, `@skip`）: 行の終わりに意味を書く（DESIGN 5.3i）。
  動きはビューアと HTML で → で進み、PPTX ではクリックで表示するアニメーションになる。`@skip` は発表しない予備のスライド（PPTX では非表示スライド）。
  プレビューには、段の番号（部分を点線で囲んで何回目のクリックで出るか）と `@todo` のメモを重ねる（見出しの「段・メモ」で消せる。スライドには描かれない）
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
