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
  theme studio
```

`goal` is what every slide is judged against. `time` sets the budget: about one slide a
minute (KW402 warns past two). It counts every slide presented, the cover and dividers too
(they take seconds, so a few over is fine); slides marked `@skip` or `@handout` are not
counted. `lang` may be left out: it is `ja` when the deck has Japanese in it, else `en`.

With no project folder to put it in, give the deck a folder of its own named after it
(`Documents/Slides/<name>/<name>.kwr`); `kakiwari_proposeDeck` creates the folder, and
exported files go beside the deck.

### Themes: the backgrounds the slides are drawn on

`theme` in the brief is the deck's look: `theme <base>`, the base a preset theme (the backdrops its
slides are drawn on, content slides, the cover, a section's divider, the closing slide, and the palette
that comes with it) or a theme file (`theme acme.kwt`). Everything about the look is written under
it, one level in: `colors`, `fonts`, `logo`, `footer`, `frame`, `headline`, `backdrop`,
`section-label`, `motion`; nothing of the look stands beside it in the brief. Choose one
for the audience and the occasion, as a person picks a PowerPoint theme before the first slide:
a class or an explainer `horizon` or `notebook`, a report or a proposal `studio` or `band`, a talk or
an event `ribbon`, `stage` or `bold`;
`plain` only when nothing should stand beside the content (a dense technical review, a brand
template of its own).

| theme | design | palette | headline | for |
|---|---|---|---|---|
| `arc` | a great circle in a corner, its quarter on the cover | `field` | top | ideas, science, plans |
| `band` | a band of the emphasis down the left | `classic` | side, on the band | reports, lessons, one clear point a slide |
| `bold` | a great slanted plane on the cover and dividers, dark | `ember` | top | keynotes, launches, pitches |
| `column` | a thin column of color at the left, dark | `night` | side | dim rooms, tech, night skies |
| `frame` | a fine frame round the slide, squares at its corners | `paper` | top | formal talks, history, culture |
| `horizon` | a soft horizon along the bottom, a sun on the cover | `ocean` | top | lectures, science, explaining |
| `notebook` | ruled lines, a margin line, punched holes | `sakura` | top | classes, study notes, children |
| `panel` | a pale panel down the left | `calm` | side, on the panel | explaining, comparing, reading slides |
| `plain` (the default) | none | `paper` | top | anything |
| `ribbon` | slanted ribbons in the corners | `dusk` | top | talks, events, stories |
| `stage` | a slanted bar across the top, a deep one on the cover | `vivid` | top | events, products, announcements |
| `studio` | a bar down the left edge, small squares at the right | `slate` | top | reports, proposals, business |

A backdrop is drawn in the deck's colors by role, so a `colors` block repaints it: choose the
theme for its shapes and the colors for the subject. A theme also frames the content: the larger
its design (`band`, `panel`, `arc`, `bold`), the narrower the room it leaves, and a `side` headline
stands in a column at the left, up to four lines, with the content beside it; a slide whose content
does not fit beside the column (long code lines, a wide chart) is laid out again with its headline at
the top across the slide, the theme's design made thin (`wide`), so a theme never makes a slide
overflow that `plain` holds. A dense deck (four cards in a row, wide tables, long headlines) still
reads most evenly in `plain`, `studio`, `frame` or `stage`.
Kakiwari lays every slide out in its theme's frame and measures it there, so nothing is left to
fit by hand. Under the brief's `theme`, `backdrop` draws one's own
(`base`, `cover`, `divider`, `closing`, and `wide` for the slides laid out wide under a headline
column) and a ```svg fence (viewBox 0 0 1920 1080, colors as
roles), or none with `backdrop cover` and nothing under it; `frame base 640 128 1792 920` gives a
role its content's rectangle, and `headline side 520` (`on emphasis` over a band of it) its
headline column. In PowerPoint each backdrop is a
layout of the theme, and the deck's colors are the theme's colors: changing them in PowerPoint
(Design, Variants) repaints the slides.

### Colors: roles that color everything on their own

A deck's colors are a `colors` block under the brief's `theme`, one role a line. Every role
colors its things by itself: you do not color anything, the roles do.

To choose them, ask `kakiwari_palette`. With nothing given it lists the presets (their ground,
their eight colors, the themes that use them). Given the colors that must stay (a brand color as
`emphasis`, a dark `background` for a dim room), it makes the rest go with them and returns the
whole block, the contrast of every pair that must read, what to do when a given color does not
carry words (the same hue deep enough), and a picture of sample slides. Give `path` and it writes
the block into the deck in place of its colors, checked as kakiwari_proposeDeck checks. The colors
are apart from the theme: any palette goes with any theme, so to recolor a deck ("make it sakura")
change its colors and leave `theme` as it is. A deck without a `colors` block takes its theme's palette.

| role | what takes it |
|---|---|
| `background` | the slide |
| `surface` | cards, table headers, code boxes, a `tone surface` slide |
| `text` | body text, headlines, what a drawing writes without a color |
| `subtext` | notes, captions, labels, axes, the `sub` line |
| `line` | rules and gridlines |
| `emphasis` | a `@key`, a `**strong**` word, a kicker, a closing slide, the first series |
| `inv-emphasis` | the emphasis on a `tone inverse` page |
| `on-emphasis` | words set on the emphasis |
| `color2` … `color5` | the next series, slices, cards, steps |

A `tone inverse` slide is the page the other way round: the `text` color is its ground and the
`background` color its words (a dark page in a light deck: light, a night sky, a drawing that
glows; a light page in a dark deck), with `inv-emphasis` for its emphasis. On such a page the roles
mean what they mean there: `fill="background"` in a drawing is that page's ground. A named color
does not turn round: the palette's deep `blue` stays deep on an inverse page's dark ground. For words
there write `**strong**` (the page's `inv-emphasis`), or name a color that reads on it (`#7CC0FF`).

Without a `colors` block a deck has its theme's palette (`paper` for `plain`). A role's value is
`#RRGGBB`, or a color name in its standard tone (`emphasis orange`: red, blue, green, orange,
purple, teal, yellow, pink, brown, gray). Write only what you need, and what is not written is made
to go with what is: one corporate color as `emphasis`, and the other four are made around the color
wheel (its complement first), and `inv-emphasis` from it; any of the grounds and text (`background`,
`surface`, `text`, …), and the others are made so that the text and subtext read on both grounds (a
dark surface makes a dark deck with light text). Written colors are drawn as written, on every
slide: Kakiwari never changes them where it draws. Colors that cannot read together are reported
(KW205); the fix goes into `colors` itself. In the editor, changing one color rewrites the other
lines to go with it; `@fixed` at the end of a line keeps that line as it is when the editor does so.

```kakiwari
deck Quarterly review
  theme studio
    colors
      emphasis #1B3A6B
```

For a whole look, write a preset out (the editor's CodeLens over `colors` does the same, and
Ctrl+Shift+↑/↓ on the `colors` line steps through them). A preset is eight colors, as a PowerPoint
theme shows its colors: the background, the text, the five and `inv-emphasis`; the surface, the
subtext, the line and the text on the emphasis are made from them.

| preset | background | text | emphasis | inv-emphasis | color2 … color5 |
|---|---|---|---|---|---|
| `paper` (the default) | #F5F2EA | #1F1D1A | #C0502A (red) | #CB6D4E | #3E6E9E (blue), #5F8A3E (green), #E8B33F (yellow), #E07B2E (orange) |
| `field` | #EEF1EC | #16231C | #2A7A5E (green) | #599882 | #3B78A8 (blue), #E08A35 (orange), #C9503F (red), #EBC43F (yellow) |
| `classic` | #FAFAF8 | #1C1C1C | #3976CB (blue) | #5086D1 | #F58C2B (orange), #3E9C54 (green), #E04A3F (red), #F7C631 (yellow) |
| `calm` | #F4F3EF | #2A2A28 | #597795 (blue) | #7D95AC | #D9A06A (orange), #7BA582 (green), #C97570 (red), #6AAAA5 (teal) |
| `vivid` | #FFFFFF | #111418 | #2270F0 (blue) | #2F79F1 | #FF7A1A (orange), #19A84B (green), #FF3B2F (red), #FFD21F (yellow) |
| `ocean` | #F1F5F8 | #102230 | #1F5F8B (blue) | #618FAE | #2A9D8F (teal), #E9C46A (yellow), #F4A261 (orange), #E06548 (red) |
| `slate` | #F6F7F9 | #1B2430 | #2B4C7E (blue) | #7E91B1 | #3E8E8A (teal), #D08C3E (orange), #6E8B3D (green), #A8473F (red) |
| `dusk` | #F7F1EC | #2B1F24 | #8E3B66 (pink) | #B47D99 | #E0742C (orange), #D9A93A (yellow), #4A6FA5 (blue), #C2453B (red) |
| `sakura` | #FBF6F7 | #2E2328 | #B3446C (pink) | #C87996 | #7FA7D9 (blue), #9CC5A1 (green), #F2C46D (yellow), #B79AD6 (purple) |
| `ember` (dark) | #1A1412 | #F1E8E2 | #F28C38 (orange) | #A76027 | #F5C451 (yellow), #E25F4F (red), #7FB3D5 (blue), #9ACD7E (green) |
| `night` (dark) | #0F1726 | #E6ECF5 | #4FC3F7 (blue) | #337C9C | #F7B955 (orange), #7EE0B5 (green), #FF7A85 (red), #FFE066 (yellow) |
| `ink` (dark) | #15181D | #ECE9E2 | #F0A43A (orange) | #986825 | #5B9BE6 (blue), #5CC08A (green), #EF6B5B (red), #F2D04A (yellow) |
```kakiwari
deck Night sky
  theme plain
    colors
      background #15181D
      text #ECE9E2
      emphasis #F0A43A
      inv-emphasis #986825
      color2 #5B9BE6
      color3 #5CC08A
      color4 #EF6B5B
      color5 #F2D04A
```

`@key` puts the key in the emphasis and quiets the rest. Five colors keep a deck of a piece:
choose five that cover the meanings you need (a lesson on blue and red light wants both).

Only where a role's color is not what you mean, because the color itself means something (blue
light and red light, the red team, the green path), name another: `@color(blue)` on an item, a
data point, a series or a table row, and `**words**{blue}` for strong words in a line (words read in
red, blue or green; yellow and orange, and a pale palette's colors, are for areas: words in a color
that does not stand out on their slide are KW215, an inverse page's ground too). Name one of
the five (`blue`, or its role, `color2`), another role (`subtext`), a tint for an area
(`blue-light`, `blue-pale`, and `blue-dark` for a deeper one: the deep sea, an outline, a shadow), or
`#RRGGBB` for the one color that must stand apart (a wavelength, a
logo). A color name is one of the five that is that color by its hue (`green` in a deck of greens is
the greenest). A name none of the five is (`blue` in that deck) is drawn in its standard tone and
reported (KW206): the deck steps outside its palette. To mean a color of the five whatever it is,
write its role (`color3`); for a color outside the palette on purpose, write `#RRGGBB`, which is
not reported.

If the deck has to wear an organization's look, it comes from a theme file, never from the slides.
A theme file (`acme.kwt`) is one `theme <base>` at the left edge, its lines under it, just as the
brief's `theme` has them; the deck takes it as its base, `theme acme.kwt`, and what it writes under
its own `theme` goes over the file's. A theme file may itself have a theme file as its base.

```kakiwari
// acme.kwt
theme plain
  colors
    emphasis #1B3A6B
  fonts
    head Noto Serif JP
  logo logo.png
  logo-inverse logo-inverse.png
  footer ACME Inc.  Confidential
  section-label on
```

```kakiwari
deck Quarterly review
  theme acme.kwt
    footer ACME Inc.  Internal
```

Every color pair is checked for contrast (KW205); a font that is not installed is reported
(KW210), because line breaks depend on it.

A slide's ground is its `tone`: `base` (the background), `surface`, `emphasis`, or `dark` (a dark
ground in a light deck, the text turned light). A deck where every slide stands on the same ground
looks flat; set the slides that carry the turn of the story, or light itself, apart. `@key` paints in the accent and quiets the rest; where the colors themselves mean
something, give the items their `@color`: the key keeps its own color, and the others keep theirs,
faded, instead of going grey (the violet bar stays violet, only paler).

A power or an index is written `^4^` and `~2~` (1/λ^4^, H~2~O), anywhere text is: set smaller,
raised or lowered. A written ⁴ or ₂ is set the same way (the faces rarely have them).

```kakiwari
slide list/cards
  point **Blue**{blue} scatters, **red**{red} goes on
  - Blue light @color(blue)
    Short waves, scattered all over the sky
  - Red light @color(red)
    Long waves, straight through the air
```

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

A `deck/divider` shows its section's story as a slide of its own. A short talk may leave the
dividers out: the sections still group the story (and become PowerPoint's sections). Do not
number section titles: Kakiwari numbers them (KW214). `deck/cover` takes `by` and `date`; leave
either out when you do not know it, rather than invent a name or a day. A cover can carry a
picture: a ```` ```svg ```` fence under it is drawn on the right half, the title on the left
(draw it as on `picture/drawing`, square or a little tall). The first slide sets the tone of
the talk; a picture of what it is about says more than a title alone.

## 3. Pick the kind that makes the point

A kind is `category/name`. First decide what the slide says (the category), then how to draw it
(the name). Within a category every kind says the same thing another way, so trying another is
changing one word.

| The point is…                                   | Kinds                                                    |
|-------------------------------------------------|----------------------------------------------------------|
| the frame of the talk                           | `deck/cover`, `deck/divider`, `deck/closing`             |
| one claim, a quotation, a few paragraphs, code  | `text/statement`, `text/quote`, `text/plain`, `text/code` |
| parallel ideas, a few figures                   | `list/cards`, `list/stats`                               |
| things in order                                 | `process/steps`, `process/chevron`, `process/cycle`, `process/timeline`, `process/gantt`, `process/flow`, `process/sequence`, `process/funnel` |
| how things stand to each other                  | `relation/venn`, `relation/radial`, `relation/matrix`, `relation/compare` |
| what rests on or comes under what               | `hierarchy/tree`, `hierarchy/pyramid`                    |
| numbers                                         | `chart/column`, `chart/bar`, `chart/line`, `chart/stacked`, `chart/waterfall`, `chart/pie`, `chart/table` |
| a picture, or a drawing no kind makes           | `picture/image`, `picture/figure`, `picture/photo`, `picture/drawing` |
| a diagram and the words about it                | `layout/split`                                           |

`text/plain` is the last resort: parallel, ordered or related items are a diagram.

When no kind draws what the point needs (light through the air, the sky at noon and at dusk, the
parts of a machine, a fan of many arrows of one kind), draw it: `picture/drawing` takes SVG in a
```` ```svg ```` fence. Do not give up on the picture for a bar chart or a statement standing in
for it; that loses the audience where a teacher would draw on the board.

Draw a picture, not a wiring diagram. Fill the areas: the sky, the sea, the earth, a band of air,
the inside of a machine. Paint a sky with a gradient, give the sun a glow. A thin outline on an
empty ground is what makes a drawn slide look poor beside a designer's; a filled scene is what
the audience remembers. Put light on a dark ground (`tone inverse` on the slide, in a light deck) when the point is
light itself.

````kakiwari
slide picture/drawing
  point The same sun: the sky is **blue**{blue} at noon, **red**{red} at dusk
  ```svg
  <svg viewBox="0 0 1000 420">
    <defs>
      <linearGradient id="noon" x1="0" y1="0" x2="0" y2="1">
        <stop offset="0" stop-color="#2F6FD0"/>
        <stop offset="1" stop-color="#BFE0FF"/>
      </linearGradient>
      <linearGradient id="dusk" x1="0" y1="0" x2="0" y2="1">
        <stop offset="0" stop-color="#3A3F7A"/>
        <stop offset="0.55" stop-color="#E8704A"/>
        <stop offset="1" stop-color="#FFD27A"/>
      </linearGradient>
      <radialGradient id="glow">
        <stop offset="0" stop-color="yellow"/>
        <stop offset="1" stop-color="yellow" stop-opacity="0"/>
      </radialGradient>
    </defs>
    <rect x="0" y="0" width="490" height="380" rx="16" fill="url(#noon)"/>
    <circle cx="380" cy="90" r="80" fill="url(#glow)"/>
    <circle cx="380" cy="90" r="34" fill="yellow"/>
    <rect x="0" y="300" width="490" height="80" fill="green-light"/>
    <rect x="510" y="0" width="490" height="380" rx="16" fill="url(#dusk)"/>
    <circle cx="760" cy="300" r="46" fill="orange"/>
    <rect x="510" y="300" width="490" height="80" fill="#3B3352"/>
    <text x="245" y="412" text-anchor="middle" font-size="26">Noon</text>
    <text x="755" y="412" text-anchor="middle" font-size="26">Dusk</text>
  </svg>
  ```
````

- What it reads: `rect` (with `rx`), `circle`, `ellipse`, `line`, `polyline`, `polygon`,
  `path` (every command, arcs too), `text` (with `tspan` lines, and `<tspan baseline-shift="super">4</tspan>`
  for a power, `"sub"` for an index), `g`; `transform`, `opacity`,
  `stroke-dasharray`, `text-anchor`, `font-size`, `font-weight`; `linearGradient` and
  `radialGradient` (in `<defs>`, used as `fill="url(#id)"`, or `stroke="url(#id)"` for a line
  that fades as it goes). Any `marker-end` (or
  `marker-start`) is an arrowhead: no marker needs defining. A `line` or `polyline` without a
  stroke is drawn in the text color.
- Colors as on slides: the five's names, the roles (`text`, `subtext`, `emphasis`, `color2` …
  `color5`, `inv-emphasis`, `background`, `surface`), `-light`, `-pale` and `-dark` tints (`color2-dark` too), `#RRGGBB`. A shape with no fill and
  a word with no color take `text`, as text on a slide does. The five are drawn as defined everywhere, area, line or word, on
  every slide, a `tone inverse` one too. Text is set in the deck's faces; `**bold**{red}` works inside it.
- The viewBox is fitted under the headline. Under a one-line headline the room is about
  1660 × 660 px (wider than 5:2): a viewBox of 1000 × 420 is drawn at about 1.57×, so
  `font-size="13"` just makes the 20 px floor, and 24 to 30 reads well. Draw at that shape;
  a taller viewBox leaves the sides empty.
- Kakiwari checks the drawing as it checks slides, and names the line: a label past the
  viewBox, or a shape past it (KW320: a browser would cut it off there, Kakiwari does not), labels on each other, a line through a label or a label across the edge of a
  filled shape (KW321), a label under
  20 px on the slide (KW322), a label that does not stand out from what it sits on (KW323), a polygon whose corners are out of order and cross (KW326).
  Words in a color named (`color4`, `blue`, `emphasis`, `text`) are drawn readable on what they sit on, in the same hue
  (pale yellow words become ochre, while the line beside them keeps the pale yellow); a `#RRGGBB` is drawn as written and reported.
  It does not check that shapes are where you meant: look at it once (`renderSlides`).
- Under `@build`, each top-level `<g>` is a step, in the order written, or `data-step="n"`.
- Every shape becomes a shape in PowerPoint, and every label a text box: the drawing stays
  editable.

A `chart/table` takes `widths 20 40 40` when the columns should not share the width by
their text. A `process/flow` that fans out (one box to many) runs `down` on its own.

## 4. Fill in the content

Every kind reads the same content: `point`, `sub` (a smaller line), `body` (paragraphs), and the
outline: a `- bullet` is an item, the lines indented under it are its text, the bullets under it
its children. A kind draws what it can of it; what it does not draw is kept and reported as not
shown (KW211, an info), so changing the kind never breaks the slide and changing it back loses
nothing. Item counts are advice (KW204): a kind draws what it holds and reports the rest. When a
few short items would leave most of the slide empty (steps, cards, stats, compare, timeline,
chevron, cycle, plain), Kakiwari sets their text larger, up to half again, so they fill the
room; headings stay under the headline. You do not size anything.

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

Small lines frame a headline: `kicker` over it (parts split by ` | `: the slide's place in a
series, dates, a size), `sub` under it (one line of lead: what to look at, or the claim in other
words), and `tags` under that (labels split by ` | `, each in a rounded box; one marked `@key` is
filled with the accent).

Use them as a designer would, the same way on every slide of a run: in a lesson or an argument
told in steps, a `kicker` names the step (`① The sunlight`, `② The air`, `Summary`) so the audience
always knows where it is, and a `sub` says in a plain line what the drawing or the chart shows.
A deck where every slide has a kicker and a lead reads as one design. Every slide with a headline
at the top draws them, and a `text/statement` its kicker over it (`Think about it` over a question);
the cover, dividers, quotes and photos do not.

```kakiwari
slide layout/split
  kicker 4 / 8 | 2021 – | 166MB | Windows
  point The migration tool to use when official support is required
  tags Official, supported | Web API | Active @key
  ...
```

Marks go at the end of a line, `@name` or `@name(note)`, and say what the line means; the kind
decides how it is drawn. A mark follows a space, or comes straight after Japanese (`例を足す@todo`); right after a
letter or digit it is text, as an address is (`word@todo`, reported: KW217). A line may end in several marks: `- Q4 6.4 @key @callout(…)`. A mark belongs to the line it marks: `@key` goes on the item's own
`- label` line, not on the text under it (there it is reported, KW203).

- `@key` on an item, a row or a tag: the one the point is about (a table row's marks go after its last `|`: `| Q4 | 6.4 | @key`; inside a cell they are its text). A card is filled with the accent,
  a step's number, a figure of `list/stats`, a bar, a row, a slice or a level takes the accent and the
  others go quiet.
  Use one per slide: in a `layout/split`, a key in each panel paints both in the same color, which
  reads as "the same thing" (KW216).
- `@was(107%)` on a `list/stats` figure: the value before, set small above it (`107% →`), so the
  audience reads the change and not only where it stands.
- `@callout(what happened)` on a data point of a column, bar, line or waterfall chart: a few words
  set beside it on the chart, on the point where it happened (a change from Q2 on goes on Q2). One or
  two per chart; the rest goes in `note`.
- `@at(tr)` on a `relation/matrix` item: its quadrant, `tl`, `tr`, `bl` or `br` (top = high on the
  y-axis, right = high on the x-axis), so you place it by meaning instead of by order.
- On `relation/compare`, `@key` on a side makes it the favored one; without it the second side is.
  Keep the sides in their natural order (before, then after) and mark the one the point is for.
  Mark both sides `@key` when neither is better (two names for the same thing): both get the accent.
- `@muted` on an item, a row or a tag: a side note, drawn quiet (what has ended, what is for reference).
- `@todo(what is left)` on any line: unfinished. Reported (KW212) until it is removed, so a draft can
  be written and finished later.
- `@build` on the `slide` line: when presenting, the headline comes first and then the parts one by
  one (each item, table row or panel). `@build(focus)` shows everything at once and moves the accent
  from part to part. `@step(n)` on a part sets its step (same number: together; `@step(0)`: from the
  start). The slide is laid out once, at its last step, and a PDF shows that.
  What a part is depends on the kind: an item (a card, a step, a figure, a bar, a point of a line
  chart, a slice), a table row, or a whole panel of a `layout/split` (what is inside a panel comes in
  with it). A chart with several series steps by series: each click brings in a whole series.
  How a part comes in is the kind's: columns grow from their axis; bars, line points, rows, steps
  and flows uncover in reading order; slices open round the pie; a funnel fills downwards and a
  pyramid builds up; venn, radial, matrix, cycle and tree parts fade in; cards, figures and the rest
  rise into place. The part marked `@key` comes in more slowly, so the point lands.
  The story lists what each step shows, by the number `@step(n)` gives it (`steps (reveal): 0 headline · 1 Q1 · 2 Q2 (key)`):
  0 is what is there from the start, and a note line marked `@step(2)` is said when the step listed as 2 comes in. And
  `kakiwari_renderSlides` with `steps` draws every click, to check the order you will tell it in. How it all feels is the deck's motion theme, `motion` under the brief's `theme`:
  `calm` (the default), `lively` (parts follow one another and settle with a small bounce) or `none`.
  Choose it once; every page then moves alike. In PowerPoint the steps become "on click" animations.
  Build only where the order of telling matters: a conclusion held back, a sequence walked through.
- `@skip` on the `slide` line: a spare slide, kept in the file but not presented (left out of HTML and
  PDF, a hidden slide in PowerPoint, faint in the sheet). Pages are numbered without it. Use it for
  backup material you may show if asked, instead of deleting it.
- `@handout` on the `slide` line: for the printed handout only. Not presented (left out of the HTML
  talk, a hidden slide in PowerPoint) but kept in the PDF, numbered as a page. Use it for supplements
  the audience reads afterwards; put such slides after the closing slide.

```kakiwari
slide list/cards
  point Three things set it apart
  - Measures @key
    Real fonts, real widths
  - Explains
    Every finding says what to do
  - Remembers @todo(a concrete example)
```

Fields are `keyword value`; a line you break is a break the layout keeps. To break a `point` (or
any field), go on with the next line indented under it:

```kakiwari
  point その一瞬に、
    **4つの仕事**が順に動いている
```

Under an item, lines written one under the other are one paragraph, broken where you broke them;
leave a blank line between them to start a new paragraph. Inline: `**words**` in the accent color
(the words the audience should catch; one or two per slide), `` `code` `` in monospace. Indent
with two spaces. Comments are `// …` lines.

Japanese needs no spaces around numbers or Latin words: write `投資を**8億円**増やす`. A space you
write is kept, and shows, most at headline size. Either way a number keeps its counter (`10 社`),
a Latin word its particle (`CSS から`), and a short `**accent**` stays on one line.

Diagrams are written as structure, never as positions. In a `hierarchy/tree` the bullets under an
item are its children; in a `process/timeline` an item is a date with what happened on the first
line under it, set large; the lines after it are small notes, so the fact that matters goes on the
first line (and its item gets `@key`). Kakiwari places the boxes, draws the lines and measures every label; a tree too
wide or too deep to read is reported (KW307). A `process/flow` joins its items in order; for
branches, name items (`- API server #api`, a one-word label is its own name) and join them with
`edge api -> db writes`. The boxes are placed in layers along the arrows, an edge that runs back
goes round the outside, and a word too wide for its box is reported (KW315). For an exchange
(a handshake, a request and its response, who tells whom what), use `process/sequence`: the items
are the participants, side by side, and each `edge a -> b what is said` is a message, an arrow
between their lifelines, top to bottom in the order written (`edge a -> a` is a loop: it works
something out). Under `@build` the messages come one by one. A `process/gantt` puts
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
a series and its points are bullets under it. A table does as well: its first row names the columns,
and each row after it is a category and its values (`| month | customers | tickets |`, then
`| Jan | 100 | 100 |`), a series per column; a row's marks (`| Q4 | 6.4 | @key`) go to its points. `unit` names the unit; the point marked `@key` is in
the accent color and the rest are muted, which is usually what the point is about.
`chart/stacked` cuts columns into parts (a series per part, its points under it, the total written
over each column). `chart/waterfall` builds a total step by step: each item a part added (below
zero, taken away), floating from where the last one ended, then the total (`total <label>`, or
`total none`); the first item can be the starting amount. Use it for how an amount splits up,
or how last year's figure became this year's.
Which chart is decided by what the point says about the numbers: a trend over time is a line; a
comparison of a few values, columns (bars for long labels or a ranking); what a whole is made of,
a pie (shares) or stacked columns (amounts, over time); **how one figure became another, or how a
change splits up, a waterfall**. If the point is about a difference ("two thirds of the growth"),
draw the difference, not the two totals.

`chart/table` shows the same data as a table; an empty top-left cell (`| | DNS | TCP |`) makes
the first column the rows' headings; it also takes `| a | b |` rows (the first is the
header), or makes items that are not data into two columns. A value is shown as written (`2.0`
stays `2.0`). A `chart/pie` always shows each slice's share of the total, as a percentage, whatever
the values are: for amounts whose total matters, use `chart/waterfall`, which shows the parts and the total.
`source` is set small under the slide: the source of the data, how a measure is defined, or a short
note on figures the chart does not draw. In a waterfall, `@muted` on the starting amount keeps it quiet.

```kakiwari
slide chart/column
  point Sales doubled in three years
  unit $M
  - 2024 6.1
  - 2025 8.4
  - 2026 12.4 @key
```

Code goes in a ``` fence with its language (```csharp, ```python, ```ts, ```powershell,
```json, ```sql, ```bash, ```kakiwari, ```http, ```diff); a fence with no language is shown plain.
`text/code` for one listing, or a fence under an item of `list/cards` or `relation/compare` to show
before and after. To show what a change removed and added, one ```diff block says it best: lines
starting with `-` are tinted red, `+` green. Code does not wrap: a listing a little too wide is set
smaller as a whole (down to 20 px), and a line wider still is an error (KW302). A comment at a line's
end is the usual culprit: put it on its own line above.

A ```svg fence under an item is a small drawing, not code: the short wave and the long one on a
`relation/compare`, a picture on each `list/cards` card or `process/steps` step. It sits under the
item's heading, over its words, in a frame of one size for every item (fitted to the item's width
and 200 px high), so the drawings side by side line up. `currentColor` in it is the item's color
(its `@color`, the key's emphasis, the card's hue), so one drawing can be written once and colored
by its item. It is checked as a drawing slide is (KW320 – KW326).

````kakiwari
slide relation/compare
  point Blue and red light differ in the length of their waves
  - Blue light @color(blue)
    Short waves, scattered by the air
    ```svg
    <svg viewBox="0 0 300 100"><path d="M0 50 Q 15 10 30 50 T 60 50 T 90 50 T 120 50 T 150 50 T 180 50 T 210 50 T 240 50 T 270 50 T 300 50" stroke="currentColor" stroke-width="5" fill="none"/></svg>
    ```
  - Red light @color(red)
    Long waves, going straight on
    ```svg
    <svg viewBox="0 0 300 100"><path d="M0 50 Q 37 10 75 50 T 150 50 T 225 50 T 300 50" stroke="currentColor" stroke-width="5" fill="none"/></svg>
    ```
````

To put two things on one slide (a diagram and its explanation, a chart beside a table), use
`layout/split` with two or three `panel <kind>` items: each panel is written exactly as a slide of
that kind would be, indented under its `panel` line. `widths 60 40` shares the width (left out:
equal, except that a `text/code` panel first gets what its widest line needs); a `point` inside a
panel is its heading. Every panel is measured in its own column. In `text/plain`, `body` and the
bullets stand in the order written: a `body` after the bullets sums them up.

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

Keep a slide to what can be taken in at a glance; detail goes in `note`. On a built slide, a note
line may end in `@step(n)`: it is what to say when the parts of step n come in, and the
presenter's view lights it at that click (lines without a step are always shown):

```kakiwari
  note Sales grew every quarter.
    Q1 was the floor. @step(1)
    Q4: the first large APAC order. @step(4)
```

Lines you break yourself are kept, but a box may still wrap a long one again: KW317 says so and
how many characters fit. Emoji and rare symbols are not in the slide fonts (KW318). KW404 warns when the
text of a slide's items and table rows passes about 260 characters in Japanese, 400 in any other
`lang` (an English word takes several letters to say what a Japanese character or two does); the note
does not count. A note has
no limit; it goes to PowerPoint's speaker notes and the presenter's view, not into the PDF.

## Changing a deck

With the MCP tools, change a deck by whole slides: `kakiwari_proposeDeck` with `slides`
(`replace`, `insert`, `delete`, `move`, by the numbers the story shows), or `order` to put all
slides in a new order at once (`[1, 4, 2, 3]`, every number once). Use `edits` only for a small
change inside one slide. When a proposal is refused (an error), it is kept: fix it with `edits` or
`slides`, which then apply to the refused proposal; there is no need to send the whole text again.
Every finding names its slide and quotes its line.

A deck with no findings can still look wrong where nothing is measured: look at the sheet
`kakiwari_proposeDeck` returns, and at a slide or two with `kakiwari_renderSlides`, before you
hand it on.

## 5. Check, and fix what it measured

```
kakiwari check deck.kwr          # or --json
```

Every finding has a line, a code and a hint. The ones that matter most:

- **KW301 overflow**: the slide runs N px past the bottom. Cut text, drop an item, or split
  the slide. There is no smaller font to fall back on.
- **KW311 / KW312**: a headline or a statement is too long to read at a glance.
- **KW302 / KW303**: a code line wider than its box, or a figure of `list/stats` wider than its column, is an
  error, like an overflow: it would run over what stands beside it. A kicker or a source line too long is a warning.
- **KW313**: a last line holds only a word or two that the layout could not fix by itself.
- **KW315**: a word or phrase did not fit on one line of its box and was broken inside a word; the
  finding quotes it and shows how it was set. In Japanese, break the line yourself between phrases.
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