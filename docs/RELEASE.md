# リリースの手順

タグ `v<版>` を push すると、`.github/workflows/release.yml` が次をする。

1. テスト（Windows）。落ちたら何も出さない。
2. VS Code 拡張を 8 つのプラットフォーム（win32-x64/arm64、linux-x64/arm64/armhf、alpine-x64、
   darwin-x64/arm64）ごとに作る。言語サーバーと MCP サーバーを .NET ごと `server/` に入れる
   （self-contained、ReadyToRun、単一ファイルにはしない）。使う人は何も入れなくてよい。
3. CLI（`kakiwari`）と MCP サーバー（`kakiwari-mcp`）を 6 つのプラットフォームごとに zip / tar.gz にする。
   VS Code を使わない人（Claude Code だけ、ほかの MCP クライアント）向け。
4. どれも GitHub Release に添付する。リリースノートは `CHANGELOG.md` のいちばん上の節。
5. シークレット `VSCE_PAT` があれば、Marketplace に公開する（なければ添付だけ）。

## 初めてのリリースの前に（一度だけ）

- リポジトリを公開にする（拡張の README の画像は GitHub の raw URL から読まれる）。
- Marketplace のトークンをリポジトリのシークレット `VSCE_PAT` に入れる。
  Marketplace → Manage で、パブリッシャー `yotsuda` を持つ Microsoft アカウントの PAT を作る
  （Organization: All accessible organizations、Scopes: Marketplace の Manage）。Lily# と同じパブリッシャー。

## 毎回

1. `CHANGELOG.md` のいちばん上に `## <版>` の節を書く（`[lang]` `[editor]` などの印をつけた箇条）。
2. `editors/vscode/package.json` の `version` は、タグから自動で合わせるので直さなくてよい。
3. コミットして push し、タグを打って push する:

   ```
   git tag v0.1.0
   git push origin main v0.1.0
   ```

4. Actions の Release を見る。vsix の 8 つは 1 つずつ順に走る（初回に同時に走ると、Marketplace に
   拡張を作る競争で 1 つ以外が落ちる。Lily# 0.4.0 の教訓）。

## 気をつけること

- **Marketplace は同じ版を二度受け付けない。** 途中で落ちたら、版を上げて出し直す。
- 失敗したプラットフォームがあっても、ほかは止めない（fail-fast: false）。落ちた理由をログで見る。
- テストは CI（`ci.yml`）で Windows・Ubuntu・macOS の 3 つで走る。macOS は手元に機械がないので、CI だけが確かめる。
- 手元で入れて試すのは `tools/Package-And-Install.ps1`（このマシン向け、.NET が要る版）。