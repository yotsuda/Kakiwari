# Kakiwari Slide Typesetter

Slides an AI can typeset. You write what each slide says and which layout idiom says it;
Kakiwari measures the real text in the real font, lays it out, and reports what does not
fit — with the line, the amount, and what to do. Nothing is shrunk to fit.

![A deck written in Kakiwari](media/deck.png)

## Write a deck

```kakiwari
deck Why the sky is blue
  audience High school students
  goal Explain scattering with one picture
  time 15m
  theme horizon

slide text/statement
  point Sunlight is every color at once

slide list/cards
  point Air scatters each color differently
  - Blue
    Scattered in every direction
  - Green
    Scattered a little
  - Red
    Goes almost straight on
```

Start one with **File > New File… > Kakiwari Deck**, blank or written for you by an AI.

- **The preview** sits beside the editor and lays out again only the slide you changed. Click a
  slide to go to its line; drag slides to reorder them; switch to two or three columns.
- **Findings come with the fix.** A line too long, a slide too full, a color too faint to read:
  each says where, by how much, and what to do, many with a quick fix.
- **35 layout idioms** in nine categories — cards, steps, timelines, flows, trees, Venn diagrams,
  charts, tables, photos, split layouts — and every one reads the same content, so you change
  the idiom without rewriting the slide (Ctrl+Shift+↑/↓ on a slide line).
- **Themes**: `theme <preset>` or your own `.kwt` file, with colors, fonts, logo and footer.
- **Present** with F5: the slides full screen, the presenter's view with notes and a clock on
  another display.
- **Export** an editable PowerPoint file, one HTML file that plays in any browser, or a PDF.

![Diagrams laid out by Kakiwari](media/diagrams.png)

## Let an AI write it

Kakiwari is written for AI authors first: an AI says what each slide argues and picks an
idiom; Kakiwari does the typesetting and tells it exactly what does not fit. In our trials a
deck took Claude about half the time and half the tokens it took with Marp, Slidev or hand-written
HTML.

- In **VS Code's chat**, Kakiwari's MCP server is offered as a tool as soon as the extension is
  installed (VS Code 1.101 or later).
- **Claude Code**: where it is installed, Kakiwari asks once whether to add the server to it; nothing is added
  without your saying so. **Kakiwari: Add the MCP Server to Claude Code** in the Command Palette adds it
  at any time, **Kakiwari: Remove the MCP Server from Claude Code** takes it off again. A deck Claude
  creates opens here with its preview. Uninstalling the extension takes the server's copy away, and its
  registration with Claude Code if it points there.
- The preview's ✨ button (Ctrl+I) asks the AI about the deck in front of you.

## Requirements

Nothing else to install: the extension carries its own language server and MCP server. Presenting
uses Microsoft Edge or Google Chrome.

## More

- [The guide for AI authors](https://github.com/yotsuda/Kakiwari/blob/main/docs/GUIDE_FOR_LLM.md) — the whole language
- [Samples](https://github.com/yotsuda/Kakiwari/tree/main/samples)
- [Issues](https://github.com/yotsuda/Kakiwari/issues)

Apache License 2.0.