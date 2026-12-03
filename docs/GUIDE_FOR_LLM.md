# Writing a deck in Kakiwari

Kakiwari (`.kwr`) is a slide language written mainly by an AI. You decide what each slide
says and which layout idiom says it; Kakiwari owns every pixel. It measures the real text
in the real font, and tells you what does not fit: you never estimate widths or line counts,
and nothing is ever shrunk to fit.

Work in this order. Each step has a command that checks it.

## 1. The brief: who, what for, how long

```kakiwari
deck Kakiwari: slides an AI can typeset
  audience Platform team, 8 engineers
  goal Decide to keep building the prototype
  time 10m
  look paper
```

`goal` is what every slide is judged against. `time` sets the budget: about one slide a
minute (KW402 warns past two). `look` is `paper`, `ink` or `field`; `accent #RRGGBB`
overrides its accent and is checked for contrast.

If the deck has to wear an organization's look, it comes from a theme, never from the
slides. `template acme.kwt` in the brief loads a theme file; a `theme` block in the deck
does the same inline. They apply in this order: `look`, the template, the inline theme,
`accent`.

```kakiwari
theme ACME
  base paper
  colors
    accent #1B3A6B
    bg2 #E8ECF2
  fonts
    head Noto Serif JP
  logo logo.png
  logo-inverse logo-inverse.png
  footer ACME Inc.  Confidential
  section-label on
```

Every color pair is checked for contrast (KW205); a font that is not installed is
reported (KW210), because line breaks depend on it.

## 2. The story: sections, then one point per slide

Write the skeleton before any content: each `section` with its `story` sentence, each slide
with its kind and its `point`, the one sentence the slide says. Then run:

```
kakiwari story deck.kwr
```

It prints the brief, the sections and the points in order. Read it as a text: if the points
alone do not make the argument, fix the story now, before writing any content.

A point is a claim, not a topic: "Overflow comes from guessing", not "About overflow". Keep
all points in one grammar. A point fits in two lines (KW311).

## 3. Pick the kind that makes the point

A kind is `category/name`. First decide what the slide says (the category), then how to draw it
(the name). Within a category every kind says the same thing another way, so trying another is
changing one word.

| The point is…                                   | Kinds                                                    |
|-------------------------------------------------|----------------------------------------------------------|
| the frame of the talk                           | `deck/cover`, `deck/divider`, `deck/closing`             |
| one claim, a quotation, a few paragraphs, code  | `text/statement`, `text/quote`, `text/plain`, `text/code` |
| parallel ideas, a few figures                   | `list/cards`, `list/stats`                               |
| things in order                                 | `process/steps`, `process/chevron`, `process/cycle`, `process/timeline`, `process/gantt`, `process/flow`, `process/funnel` |
| how things stand to each other                  | `relation/venn`, `relation/radial`, `relation/matrix`, `relation/compare` |
| what rests on or comes under what               | `hierarchy/tree`, `hierarchy/pyramid`                    |
| numbers                                         | `chart/column`, `chart/bar`, `chart/line`, `chart/pie`, `chart/table` |
| a picture                                       | `picture/image`, `picture/figure`, `picture/photo`       |
| a diagram and the words about it                | `layout/split`                                           |

`text/plain` is the last resort: parallel, ordered or related items are a diagram.

## 4. Fill in the content

Every kind reads the same content: `point`, `sub` (a smaller line), `body` (paragraphs), and the
outline: a `- bullet` is an item, the lines indented under it are its text, the bullets under it
its children. A kind draws what it can of it; what it does not draw is kept and reported as not
shown (KW211, an info), so changing the kind never breaks the slide and changing it back loses
nothing. Item counts are advice (KW204): a kind draws what it holds and reports the rest.

```kakiwari
section The problem
  story Slides break, and their author cannot tell

slide list/cards
  point Three things set it apart
  - Measures
    Real fonts, real widths
  - Explains
    Every finding says what to do
  - Remembers
    One slide relaid per edit
  note Spend most of the time on the first card.
```

Write `process/steps`, `process/chevron` or `relation/venn` in place of `list/cards` and the same
items are drawn as steps, arrows or overlapping sets.

Two small lines frame a headline: `kicker` over it (parts split by ` | `: the slide's place in a
series, dates, a size) and `tags` under it (labels split by ` | `, each in a rounded box; one
marked `@key` is filled with the accent).

```kakiwari
slide layout/split
  kicker 4 / 8 | 2021 – | 166MB | Windows
  point The migration tool to use when official support is required
  tags Official, supported | Web API | Active @key
  ...
```

Marks go at the end of a line, `@name` or `@name(note)`, and say what the line means; the kind
decides how it is drawn:

- `@key` on an item, a row or a tag: the one the point is about. A card is filled with the accent,
  a step's number, a bar, a row, a slice or a level takes the accent and the others go quiet.
- `@muted` on an item, a row or a tag: a side note, drawn quiet (what has ended, what is for reference).
- `@todo(what is left)` on any line: unfinished. Reported (KW212) until it is removed, so a draft can
  be written and finished later.
- `@build` on the `slide` line: when presenting, the headline comes first and then the parts one by
  one (each item, table row or panel). `@build(focus)` shows everything at once and moves the accent
  from part to part. `@step(n)` on a part sets its step (same number: together; `@step(0)`: from the
  start). The slide is laid out once, at its last step, and a PDF shows that.
  How a part comes in is the kind's: columns grow from their axis, bars, rows and steps appear in
  reading order, slices open round the pie, cards rise into place; the part marked `@key` comes in
  more slowly, so the point lands. How it all feels is the deck's motion theme, `motion` in the brief:
  `calm` (the default), `lively` (parts follow one another and settle with a small bounce) or `none`.
  Choose it once; every page then moves alike. In PowerPoint the steps become "on click" animations.
  Build only where the order of telling matters: a conclusion held back, a sequence walked through.
- `@skip` on the `slide` line: a spare slide, kept in the file but not presented (left out of HTML and
  PDF, a hidden slide in PowerPoint, faint in the sheet). Pages are numbered without it. Use it for
  backup material you may show if asked, instead of deleting it.

```kakiwari
slide list/cards
  point Three things set it apart
  - Measures @key
    Real fonts, real widths
  - Explains
    Every finding says what to do
  - Remembers @todo(a concrete example)
```

Fields are `keyword value`; a line you break is a break the layout keeps. Inline: `**words**` in
the accent color (the words the audience should catch; one or two per slide), `` `code` `` in
monospace. Indent with two spaces. Comments are `// …` lines.

Diagrams are written as structure, never as positions. In a `hierarchy/tree` the bullets under an
item are its children; in a `process/timeline` an item is a date with what happened on the first
line under it. Kakiwari places the boxes, draws the lines and measures every label; a tree too
wide or too deep to read is reported (KW307). A `process/flow` joins its items in order; for
branches, name items (`- API server #api`, a one-word label is its own name) and join them with
`edge api -> db writes`. The boxes are placed in layers along the arrows, an edge that runs back
goes round the outside, and a word too wide for its box is reported (KW315). A `process/gantt` puts
periods on one axis: the first line under an item is its period (`2018 – 2021.9`; `2023.11 –` for
one still running, drawn in the accent; `2018 – 2021.9 – 2026.6` adds a thin tail for the time it
lingered), the lines after it a note under the label.

```kakiwari
slide hierarchy/tree
  point Decisions flow down three levels
  - Board
    - Engineering
      - Platform
      - Product
    - Sales
```

Charts read the items as data: `- <label> <value>`, one per point. For several series, an item is
a series and its points are bullets under it. `unit` names the unit; the point marked `@key` is in
the accent color and the rest are muted, which is usually what the point is about.
`chart/table` shows the same data as a table; it also takes `| a | b |` rows (the first is the
header), or makes items that are not data into two columns.

```kakiwari
slide chart/column
  point Sales doubled in three years
  unit $M
  - 2024 6.1
  - 2025 8.4
  - 2026 12.4 @key
```

Code goes in a ``` fence with its language (```csharp, ```python, ```ts, ```powershell,
```json, ```sql, ```bash, ```kakiwari): `text/code` for one listing, or a fence under an item
of `list/cards` or `relation/compare` to show before and after. Code does not wrap; a line too
wide is KW302.

To put two things on one slide (a diagram and its explanation, a chart beside a table), use
`layout/split` with two or three `panel <kind>` items: each panel is written exactly as a slide of
that kind would be, indented under its `panel` line. `widths 60 40` shares the width (equal if
left out); a `point` inside a panel is its heading. Every panel is measured in its own column.

```kakiwari
slide layout/split
  point A good slide is all three at once
  widths 55 45
  panel relation/venn
    center Kakiwari
    - Clear
    - Measured
    - Editable
  panel text/plain
    body Miss one and the slide fails.
    - Unclear: not read
    - Broken: not trusted
```
Pictures: `src` is relative to the deck. `fit cover` fills the space and crops (`focus top`
keeps the top); the default shows all of it. A line `![alt](path)` under an item
puts a picture there, filling its width. On a `picture/photo` slide the point is written over the
photo and the scrim under it is made just dark enough to read; you do not pick it. A picture
enlarged enough to blur is reported (KW306) with the size it needs.

Keep a slide to what can be taken in at a glance; detail goes in `note` (KW404 warns past
about 260 characters).

## Changing a deck

With the MCP tools, change a deck by whole slides: `kakiwari_proposeDeck` with `slides`
(`replace`, `insert`, `delete`, `move`, by the numbers the story shows), or `order` to put all
slides in a new order at once (`[1, 4, 2, 3]`, every number once). Use `edits` only for a small
change inside one slide. When a proposal is refused (an error), it is kept: fix it with `edits` or
`slides`, which then apply to the refused proposal; there is no need to send the whole text again.
Each error names its slide and quotes its line.

## 5. Check, and fix what it measured

```
kakiwari check deck.kwr          # or --json
```

Every finding has a line, a code and a hint. The ones that matter most:

- **KW301 overflow**: the slide runs N px past the bottom. Cut text, drop an item, or split
  the slide. There is no smaller font to fall back on.
- **KW311 / KW312**: a headline or a statement is too long to read at a glance.
- **KW302**: a code line or a source line is too wide.
- **KW313**: a last line holds only a word or two that the layout could not fix by itself.
- **KW2xx**: unknown words, a missing `point`, item counts; each hint names what fits.

Fix errors first, then warnings. Infos (KW401, KW403, KW313) are advice.

## 6. Look at it once

```
kakiwari build deck.kwr
```

writes `deck.pptx` (editable in PowerPoint: native shapes, one text box per block,
speaker notes from `note`), `deck.html` (one file for any browser), `deck.pdf`, and `sheet.png`,
every slide on one image with any slide that has a finding framed in
red or amber. Look at it once for rhythm (repeated kinds, a long run of the same layout,
a section with no divider). You do not need to inspect slides one by one for overflow:
`check` already measured them.

## What you do not decide

Margins, type sizes, line breaks, colors, where the headline sits, the page number. Kakiwari
fixes them so that every slide of a deck agrees with every other. Japanese text breaks by
kinsoku rules, headlines are balanced across their lines, and a last line of one or two
characters is pulled up or down automatically.
