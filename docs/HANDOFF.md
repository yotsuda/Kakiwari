# 引き継ぎ

## 0. 始めるとき

1. このファイルと `docs/DESIGN.md` を読む。
2. 下の「現在地」はスナップショット。HEAD・テスト数は実物で確かめる。
3. push はユーザーが行う。こちらからは push しない。
4. **Apache-2.0 で、無料で公開する**（2026-12-04 ユーザー決定。マネタイズはしない）。著作権の表示は `NOTICE`、
   第三者のライセンスは `THIRD-PARTY-NOTICES.md`。依存を足したら、そこに書き足す。Lily#（GPL）のコードは写さない。
   リポジトリ（github.com/yotsuda/Kakiwari）を公開に切り替えるのはユーザー。
5. リリースはタグ駆動（`docs/RELEASE.md`）。タグの push と Marketplace のトークンはユーザー。

## 1. 現在地（2026-12-05）

試作 0.2。動くもの:

- 構文（red-green、完全に戻せる、ブロック単位の再利用）、binder、組版、SVG/PNG/PDF/一覧画像
- 型 35 種、名前は `分類/名前`（DESIGN 5.3g）: deck/{cover,divider,closing}, text/{statement,plain,quote,code},
  list/{cards,stats}, process/{steps,chevron,cycle,timeline,gantt,flow,sequence,funnel}, relation/{venn,radial,matrix,compare},
  hierarchy/{tree,pyramid}, chart/{column,bar,line,stacked,waterfall,pie,table}, picture/{image,figure,photo,drawing}, layout/split
- すべての型が同じ中身（point, sub, body, `- 項目` の木, 表の行, コード, edge）を読む。描けない中身はエラーにせず KW211（情報）
- layout/split: 1 枚を 2〜3 列に分け、各列に好きな型（panel）を置く
- 型名の上で Ctrl+Shift+↑/↓ で全型を順に（端で止まる）、Ctrl+Shift+PgUp/PgDn で分類の先頭へ。プレビューの「⇄ 型」ギャラリーは分類の見出しつき
- スライド単位の編集（DeckEditor、MCP の proposeDeck の `slides`）
- 編集できる PPTX の書き出し（CLI の build、VS Code の「Export to PowerPoint」）。VS Code のプレビューの見出しの「Export…」で PowerPoint・HTML・PDF を選んで書き出す
- テーマ: `theme` ブロック / `.kwt` テンプレート。色、書体、ロゴ（反転版も）、フッター、章名
- 画像: 切り抜き（fit / focus）、写真の上の文字が読める暗さの自動調整、解像度の検査
- CLI: `guide`、`story`、`check [--json]`、`build`
- 言語サーバー: 診断、補完（テーマ・色・書体・値まで）、ホバー、アウトライン、プレビュー送信
- 発表は HTML の再生（DESIGN 5.6、`Render/Player`）。VS Code の F5 で、拡張が 127.0.0.1 で配信し、専用のプロフィールで起動した Edge か Chrome を操って、クリックなしで両方の窓を全画面にする（保存で即反映）。
  P（か最初のクリック）でスライドを別の画面に全画面、発表者用の窓（今と次の絵、ノート、時計と進み具合）を開く。S で入れ替え（窓は動かず役を交換）、
  3 台以上は M。最後のスライドの次は黒い画面。WPF のビューア（Kakiwari.Show）は 2026-12-03 にやめた
- VS Code 拡張: 色分け、プレビュー（スライドをドラッグで並べ替え、Ctrl+Z で戻せる）。開発時はサーバーを一時フォルダへ複製して起動する（ビルドがロックされない）
- MCP サーバー（kakiwari-mcp）: readGuide / readDeck / proposeDeck / renderSlides（`steps` で @build の段ごと）/ export（pptx・html・pdf）
- 書体の同梱（fonts/、OFL）、コードの色分け、1 ファイルの HTML 書き出し
- slide 行の CodeLens: 発表でのページ（`p. 3 / 12`、スライドに印刷される番号）。`@skip` は「skipped · not presented」。section 行の CodeLens: 番号・ページの範囲・発表する枚数・`time` の割り当て（DESIGN 5.10）
- 画面の言葉は英語が元で、表示言語が日本語なら日本語（VS Code 拡張・CodeLens・HTML の再生。DESIGN 7）
- 動きのテーマ: `deck` の `motion calm | lively | none`。部分の出方は型が決める（棒は軸から伸び、扇は開き、カードは浮き上がる）。HTML の再生と PPTX で動く（DESIGN 5.3）
- 色: brief か theme の `colors` に役割（background・surface・text・subtext・line・emphasis・on-emphasis・color2〜6）を `#RRGGBB` か色の名前（`emphasis orange`）で書く。`palette` は無くした。書いていない役割は書いたものに合わせて作る。プリセットのテーマ 12（brief の `theme`。テーマが中身の四角 Frame と見出しの置き方 top/side を決める。DESIGN 5.3γ・5.3θ）とパレット 12（各 8 色: background・text・emphasis・color2〜5・inv-emphasis。`tone inverse` は地と文字を入れ替えたページ、DESIGN 5.3δ）。書いた色は全ページで書いたとおりに描く（描く側で深めない。DESIGN 5.3y）。色の名前は 6 色の中にその色合いがあればそれ、なければ標準の色。エディタは `colors` の行で Ctrl+Shift+↑/↓（または上の CodeLens の一覧）でプリセット（paper・field・classic・calm・vivid・ink。8 色）を書き込み、色を手で替えると `@fixed` でない同じ組の色を作り直す。`#RRGGBB` には色の四角とピッカー（DESIGN 5.3s）
- `picture/drawing`: 型にない絵を ```svg で書く。編集できる図形とテキストボックスにし、ラベルのはみ出し・重なり・小ささ・見分けにくさを測る（KW320〜325）
- 絵の色: 面はパレットの元の色（`yellow` は明るい黄）、線と文字は 3:1 まで暗く。`blue-light` / `blue-pale`。グラデーション（直線・放射）は HTML・PDF・PPTX でそのまま。スライドの `tone dark`（DESIGN 5.3m）
- 空きが多いと大きく組む（steps・cards・stats・compare・timeline・chevron・cycle・plain、最大 1.5 倍、見出しより大きくしない）。表紙の ```svg は右半分の絵（DESIGN 5.3n）
- 上付き・下付き: `^4^`・`~2~`、書いた ⁴・₂ も同じに。`@key` の横で `@color` のある項目は淡くなるだけ。線のグラデーション（DESIGN 5.3o）
- 見出しの下の一行 `sub` がすべての型に。cards は縦に伸びる（DESIGN 5.3p）
- 和文の折り目は規則に BudouX のモデル（Apache-2.0、移植）を重ねて決める（DESIGN §4、2026-12-07）
- テスト 430 件（Windows・Ubuntu・macOS の CI で回る。`.github/workflows/ci.yml`）
- リリース: 0.1.0 を 2026-12-05 に GitHub Release と Marketplace（`yotsuda.kakiwari`、表示名 Kakiwari Slide Typesetter）に出した。
  0.1.1 は同じ日（表示名、英語の KW404、section の CodeLens）。手順は docs/RELEASE.md、ノートは CHANGELOG.md
- 印（`@key`, `@muted`, `@todo(…)`, `@build`, `@build(focus)`, `@step(n)`, `@skip`, `@handout`, `@was(…)`, `@callout(…)`, `@at(…)`）: 行の終わりに意味を書く（DESIGN 5.3i）。
  動きは HTML の再生で → で進み、PPTX ではクリックで表示するアニメーションになる。`@skip` は発表しない予備のスライド（PPTX では非表示スライド）。
  プレビューには、段の番号（部分を点線で囲んで何回目のクリックで出るか）と `@todo` のメモを重ねる（見出しの「段・メモ」で消せる。スライドには描かれない）
- サンプル: `samples/kakiwari.kwr`、`samples/acme/`（テンプレート）、`samples/images/`、`samples/diagrams.kwr`、`samples/charts.kwr`、`samples/drawing.kwr`
- 試用（docs/trials）: 新しい会話の AI が、ガイドと MCP だけで 3 本のデッキを書き、つまずいた所を記録した（2026-12-03）。
  直したことは DESIGN 5.3j。試用で足りなかったもの（注釈、シーケンス図、積み上げ棒・滝グラフ、matrix の位置、
  compare の推す側、2 つの `@key`）も作った。Kakiwari の機能は AI（書き手）が決めてよい（2026-12-03 ユーザー決定）。
  2 回目（docs/trials2）で直したことは DESIGN 5.3k。残り: 本文の文字（32px）が講義室では小さいという声、グラフに描けなかった小さい値の知らせ、
  表の列への `@key`、枝分かれして同じ種類の矢印がたくさん出る図。
- 3 回目（docs/trials3）: Marp・Slidev と同じ頼みを書かせ、伏せて人が見比べた（`~\Documents\Slides\trials3` の `blind.mjs` と `times.mjs`）。
  出来は Slidev > Marp ≫ Kakiwari、速さは Kakiwari が 2.5〜4 倍（docs/trials3/RESULTS.md）。単調さと型にない図が原因で、パレット・`@color`・`picture/drawing` を作った（DESIGN 5.3l）。
  残り: 上付き文字の字形、表の列の `@key`、本文 32px。
- 4 回目（docs/trials4、t2 だけ）: 図は 7 枚に増え、Slidev との差は縮んだ。ユーザーの評: 太陽が赤い、昼と夕焼けのイラストがない、地球や大気が塗られていない、
  全ページ同じ地。→ 面の色・グラデーション・`tone dark`・ガイドの例をイラストに（DESIGN 5.3m）。ユーザーは答えを知っているので、以後は伏せずに並べて見る。
- 5 回目（docs/trials5、t2）: 図 8 枚、濃い地と明るい地の交互、グラデーションの空、塗った地球と大気。残り: まとめの process/steps が小さく空きが多い、表紙が文字だけ、式（drawing の上付き字で書けるようになった）。
- Kakiwari も Slidev も無い環境の Opus（artifacts の Slides、`~\Documents\Slides\artifacts`）: デザインのそろい方（見出しの上のラベル、下の一行、縦いっぱいのカード）が一枚上。
  呼び出しは 50 回あまり、PPTX の図は画像、配布用ページは手で止める、未確認が多い → DESIGN 5.3p。
- 6 回目（docs/trials6、t2）: 表紙に夕焼けの絵が載った。報告から: `@key` が `@color` を消す（2 回目）、本文に上付き字がない、線のグラデーション → DESIGN 5.3o。
- 文法の穴探し（2026-12-05）: 文字が多く複雑なデッキを 3 本書いた（`~\Documents\Slides\grammar-probe\` の midterm-review・incident-review・ml-lecture）。
  直したこと（どれも DESIGN に理由つき）:
  - flow の長い辺のラベルが全部の箱を細らせていた
  - 隣に重なるはみ出し（コードの行 KW302、stats の数字 KW303）をエラーに
  - stats でラベルと数字を 1 行に書いたものを見つけ、クイックフィックスで分ける
  - 表のセルの中の印（KW203、行の後ろへ移す修正つき）
  - sequence の握手が入らない・loop のラベルがはみ出す
  - グラフが表をデータとして読む
  - 罫線のある地（notebook）で、グラフ・表・線で描く図の下を地の色で塗る（`Lined`、`RectElement.Ground`）
  - コードを 20px まで縮めて収める（「縮めない」の唯一の例外）、`widths` の無い split でコードの欄に幅を先に渡す
  - text/plain の `body` を書いた順に置く
  - 名前で書いた色の図のラベルを、同じ色合いのまま読める濃さに
  - venn の集合名を、語の中で割らずに全部同じ大きさで下げる
  - timeline の説明の折り返しを KW317 と誤って報告していた
  デッキに残るエラー（midterm-review の stats の KW303 など）は、原稿の問題として意図して残してある。
- ベン図と箱の配置の詰め（2026-12-05、ml-lecture の 6・10 ページ目でユーザーと見ながら）: どれも DESIGN 5.3d に理由と経緯つき。
  - 3 つの円: 共有の言葉は重なりの面積の重心、はみ出しは集合の言葉とそろえる、集合の言葉は行ごとにその円だけの部分の中央、上の円の説明は横に広く組む
  - 2 つの円（`Venn2`）: 横の余白 4 か所を同じに、重なりの縁は内側の余白の真ん中を通す、文字は最大 1.5 倍・説明は本文の大きさ
  - 帯（ページ番号・出典・フッター・ロゴ）に何も無ければ、円は帯の中まで大きくする
  - 高さをそろえた箱（cycle・radial・tree の段・matrix の行）は、中身の少ない箱で中身を上下中央に
  - Marketplace の図の画像（editors/vscode/media/diagrams.png）は、これらを入れたビルドで作り直した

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

拡張は、同梱のサーバー（無ければ `Kakiwari.Lsp/bin/Debug/net10.0`）を一時フォルダ（`kakiwari-lsp-shadow/<pid>-<時刻>`）へ複製して起動する。
だから開いたままでもビルドや入れ直しができる。掃除するのは持ち主のウィンドウ（拡張ホストの pid）がもう無い写しだけ
（2026-12-06。全部消していたので、同時に立ち上がった 2 つのウィンドウが互いの写しを消した。Soro で見つかった）。
リリース版（.NET 同梱、`coreclr` がある）は写さずその場で起動する（139 MB を毎回写していた）。終わったら「Developer: Reload Window」。

## 3. 次の一手の候補

DESIGN.md §8（発表者モードは HTML の再生で済んでいる。項目が古い）。
和文の分かち書きは 2026-12-07 に BudouX のモデルを規則に重ねた（DESIGN §4）。モデルは日本語だけ。中国語のモデル（zh-hans・zh-hant、各 60 KB）は足していない。VS Code の languageModelTools への登録は、拡張が `mcpServerDefinitionProviders` で MCP サーバーを出しているので、ほぼ重なる（急がない）。
flow の段をまたぐ辺は 2026-12-06 に通り道で直した（DESIGN 5.3 の flow）。残り: 縦に流す flow で、通り道の並べ替えが最後の上向きの掃き出しで決まり、別の辺の通り道が同じ x で上下に並ぶことがある（読めるが、曲がり角でしか区別できない）。
3 つの円の venn で、名前がその円だけの部分より広いときは、字を縮めて収めず KW307 で知らせる（2026-12-06 に決めた。ml-lecture の「バリアンス」は 26px 広い）。
文字を大きく組む仕組みは 3 つの円では入らなかった（試すと 1 枚 200ms 遅く、この内容では収まらない）。
MCP の Claude Code への登録は Soro・Lily# と同じ形（初回に 1 度尋ねる、外すコマンド。DESIGN 5.5）。尋ねる通知は配布版の動き方でしか出ないので、次のリリースのあとに実物で確かめる（端末で外したあと再び尋ねるか、2026-12-08 に足した Claude Code の一覧との突き合わせも）。
2 つのウィンドウが言語サーバーの写しを消し合う不具合の直し（d64a0e1）も、VS Code を再起動して両方で働くか、まだ人が確かめていない。
