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

| The point is…                        | Kind        |
|--------------------------------------|-------------|
| one claim to remember                | `statement` |
| a few figures                        | `number`    |
| figures to compare, or a trend       | `chart`     |
| two to four parallel ideas           | `cards`     |
| a sequence                           | `steps`     |
| dated events: a history, a plan      | `timeline`  |
| a hierarchy: an organization, a breakdown | `tree` |
| boxes joined by arrows: a system     | `flow`      |
| steps as arrows pointing on          | `chevron`   |
| sets that overlap                    | `venn`      |
| one idea and what surrounds it       | `radial`    |
| a diagram and the words about it     | `split`     |
| stages that repeat                   | `cycle`     |
| where things stand on two questions  | `matrix`    |
| layers that build on each other      | `pyramid`   |
| stages that narrow: many in, few out | `funnel`    |
| before / after, theirs / ours        | `compare`   |
| a comparison over several attributes | `table`     |
| someone else's words                 | `quote`     |
| code                                 | `code`      |
| a picture, as large as it can be     | `image`     |
| a picture, and what to see in it     | `figure`    |
| a mood, a place, a moment            | `photo`     |

Plus `cover`, `divider` (opens the current section) and `closing` (the ask, on the accent).
`list` exists, but it is the last resort: a list is usually cards, steps or a table.

## 4. Fill in the content

Diagrams (cards, steps, chevron, cycle, radial, venn, pyramid, funnel, tree, matrix, timeline,
compare, number) all take the same outline: a `- bullet` is an item, the lines indented under it
are its text, and in a tree the bullets under it are its children. So trying another kind is
changing one word on the `slide` line; the content stays as it is.

```kakiwari
slide chevron
  point Three moves, in order
  - Write
    the point first
  - Measure
    with the real fonts
  - Fix
    what it finds
```


Fields are `keyword value`. Items (`card`, `stat`, `step`, `side`) carry their text on the
lines indented under them; a line you break is a break the layout keeps, and `- ` makes a
bullet. Inline: `**words**` in the accent color (the words the audience should catch; one or
two per slide), `` `code` `` in monospace. Indent with two spaces. Comments are `// …` lines.

```kakiwari
section The problem
  story Slides break, and their author cannot tell

slide cards
  point Three things set it apart
  card Measures
    Real fonts, real widths
  card Explains
    Every finding says what to do
  card Remembers
    One slide relaid per edit
  note Spend most of the time on the first card.
```

Diagrams are written as structure, never as positions. A `tree` nests `node` lines by
indentation (lines under a node that do not start with `node` are its text); a `timeline`
takes `event <when>` items with what happened on the first line under each. Kakiwari places
the boxes, draws the lines and measures every label; a tree too wide or too deep to read is
reported (KW307): split it into one slide per branch. A `flow` names its nodes
(`node api API server`) and joins them with `edge api -> db writes`; the nodes are placed in
layers along the arrows, an edge that runs back goes round the outside, and a word too wide
for its box is reported (KW315) instead of being silently broken.

```kakiwari
slide tree
  point Decisions flow down three levels
  node Board
    node Engineering
      node Platform
      node Product
    node Sales
```

Code goes in a ``` fence with its language (```csharp, ```python, ```ts, ```powershell,
```json, ```sql, ```bash, ```kakiwari): `slide code` for one listing, or a fence inside a card or a
`side` of a compare to show before and after. Code does not wrap; a line too wide is KW302.

To put two things on one slide (a diagram and its explanation, a chart beside a table), use
`slide split` with two or three `panel <kind>` items: each panel is written exactly as a slide of
that kind would be, indented under its `panel` line. `widths 60 40` shares the width (equal if
left out); a `point` inside a panel is its heading; `panel text` holds `body` lines and bullets.
Every panel is measured in its own column.

```kakiwari
slide split
  point A good slide is all three at once
  widths 55 45
  panel venn
    center Kakiwari
    - Clear
    - Measured
    - Editable
  panel text
    body Miss one and the slide fails.
    - Unclear: not read
    - Broken: not trusted
```

A `chart` takes `series <name>` items with one `<label> <value>` line per point. `type` is
`column` (default), `bar` (long labels, rankings) or `line` (a trend); `unit` names the unit;
`highlight <label>` puts that one category in the accent color and mutes the rest, which is
usually what the point is about. Values are written on the marks; gridlines fall on round numbers.

Pictures: `src` is relative to the deck. `fit cover` fills the space and crops (`focus top`
keeps the top); the default shows all of it. A line `![alt](path)` in a card, step or side
puts a picture there, filling its width. On a `photo` slide the point is written over the
photo and the scrim under it is made just dark enough to read; you do not pick it. A picture
enlarged enough to blur is reported (KW306) with the size it needs.

Keep a slide to what can be taken in at a glance; detail goes in `note` (KW404 warns past
about 260 characters).

## Changing a deck

With the MCP tools, change a deck by whole slides: `kakiwari_proposeDeck` with `slides`
(`replace`, `insert`, `delete`, `move`, by the numbers the story shows), or `order` to put all
slides in a new order at once (`[1, 4, 2, 3]`, every number once). Use `edits` only for a small
change inside one slide.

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
- **KW2xx**: unknown words, missing `point`, wrong item counts; each hint names what fits.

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
