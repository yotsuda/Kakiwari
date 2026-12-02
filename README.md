# Kakiwari

Slides an AI can typeset. You write what each slide says and which layout idiom says it;
Kakiwari measures the real text in the real font, lays it out, and reports what does not
fit — with the line, the amount, and what to do. Nothing is shrunk to fit.

```kakiwari
deck Kakiwari: slides an AI can typeset
  audience Platform team
  goal Decide to keep building it
  time 10m

slide cards
  point Three things set it apart
  card Measures
    Real fonts, real widths
  card Explains
    Every finding says what to do
  card Remembers
    One slide relaid per edit
```

- `kakiwari guide` — how to write a deck, in the order a deck gets written
- `kakiwari story deck.kwr` — the argument: one point per slide, read on its own
- `kakiwari check deck.kwr [--json]` — every finding, measured
- `kakiwari build deck.kwr` — SVG and PNG per slide, a PDF, and one image of the whole deck

The compiler is C# (.NET 10): a Roslyn-style red-green syntax tree, a layout engine that
measures with SkiaSharp, and a language server. The VS Code extension previews the deck as
you type and lays out again only the slide you changed.

Design notes: [docs/DESIGN.md](docs/DESIGN.md) (Japanese). Guide for AI authors:
[docs/GUIDE_FOR_LLM.md](docs/GUIDE_FOR_LLM.md).
