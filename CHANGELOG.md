# Changelog

Notable changes to Kakiwari are recorded here, newest first. Release notes are taken from
this file: the topmost section is the version being tagged, and the release workflow
attaches that section to the GitHub Release as it is.

## 0.1.2

- `[editor]` **Asks once whether to add Kakiwari's MCP server to Claude Code**, shortly after the
  extension is installed (Add / Not Now / Don't Ask Again). The server is started once before it is
  registered, and one that does not start is not registered: the message says what it said. The
  commands "Add the MCP Server to Claude Code" and "Remove the MCP Server from Claude Code" do it
  by hand. The extension checks Claude Code's list each time it starts: a server taken off it in a
  terminal (`claude mcp remove`) is forgotten and asked about once again, unless the question was
  turned down for good or for this version. Once it is added, the message says to start a Claude
  Code that is already open again (one open before it was added does not list it, even in /mcp).
- `[editor]` **Uninstalling the extension cleans up after the MCP server**: its copy in
  `%LOCALAPPDATA%\Kakiwari\mcp` is deleted, and its registration with Claude Code is removed if it
  points at that copy (a registration of anything else is left alone).
- `[editor]` The MCP server's copy is renewed whenever it was copied from another server (another
  folder, size or time of its program), not only when the extension's program is newer than the copy.
- `[editor]` Full-width spaces and other Japanese and Chinese characters are no longer boxed in
  yellow in a deck.
- `[editor]` The language server starts when a deck is opened, not with VS Code; two VS Code
  windows no longer race for its copy, and an installed extension runs it where it is.
- `[layout]` **Japanese lines break between phrases BudouX's model finds** as well as those the
  rules find: a phrase that starts with kana (誰が / どう / 気づくか) is a place to break, and so is
  a Latin word's phrase in a headline (自分のデータで / λ を変え). BudouX's Japanese model (Apache-2.0) is built in.
- `[layout]` **A flow edge that skips layers runs between the boxes it passes**, not under them,
  and edges that meet in one gap take tracks of their own.
- `[layout]` **KW307 in a venn of three**: a name wider than its set's own part of the circle is
  pointed out, never shrunk.

## 0.1.1

- `[layout]` **KW404 counts by the deck's language.** A slide is warned about past about 260
  characters in a Japanese deck and 400 in any other `lang`; English decks were warned far too
  early. The warning now says the limit.
- `[editor]` **A CodeLens over each `section` line**: its number, its pages, how many slides are
  presented, and its share of the brief's `time`.
- `[editor]` Named "Kakiwari Slide Typesetter" on the Marketplace.

## 0.1.0

The first release.

- `[lang]` **A slide language written for AI authors.** A deck is a brief (`audience`, `goal`,
  `time`, `lang`, `theme`) and slides, each one `point` said in one of 35 layout idioms
  (`category/name`: `list/cards`, `process/steps`, `chart/line`, `relation/venn`, `picture/photo`,
  `layout/split`, …). Every idiom reads the same content, so changing the idiom never means
  rewriting the slide.
- `[layout]` **Measured, not estimated.** Text is laid out in the real fonts (Noto Sans JP and
  Cascadia Mono, shipped with it); what does not fit is reported with its line, by how much, and
  what to do. Nothing is shrunk to fit. Japanese line breaking follows kinsoku rules.
- `[look]` **One way to write a look: `theme <base>`**, a preset or a `.kwt` theme file, with
  colors, fonts, logo, footer, frame, headline, backdrop and motion written under it.
- `[editor]` **VS Code: a preview beside the editor** that lays out again only the slide you
  changed; completion, hovers, quick fixes, color stepping (Ctrl+Shift+↑/↓, PgUp/PgDn), slides
  reordered by dragging, `@todo` notes, and an outline.
- `[present]` **Presenting from the editor** (F5 or the preview's button): the deck's HTML player
  full screen on one display and the presenter's view on another, from the slide at the cursor.
- `[export]` **PowerPoint you can edit, one HTML file, PDF**: from the preview's Export button,
  the command line, or the MCP server.
- `[ai]` **An MCP server** (Claude Code, VS Code's chat, any MCP client): the guide, writing and
  checking decks, seeing the slides, palettes, and export. A deck it creates opens in VS Code.
- `[cli]` **`kakiwari guide | story | check | build`.**