# Changelog

Notable changes to Kakiwari are recorded here, newest first. Release notes are taken from
this file: the topmost section is the version being tagged, and the release workflow
attaches that section to the GitHub Release as it is.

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