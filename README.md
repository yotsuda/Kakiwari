<p align="center"><img src="editors/vscode/icon.png" width="128" alt=""></p>

<h1 align="center">Kakiwari</h1>

<p align="center"><b>Slides an AI can typeset — in about half the tokens and half the time.</b></p>

You write what each slide says and which layout idiom says it;
Kakiwari measures the real text in the real font, lays it out, and reports what does not
fit — with the line, the amount, and what to do. Nothing is shrunk to fit.

![One cover, written once, in six of Kakiwari's twelve themes](docs/images/covers.png)

```kakiwari
deck Kakiwari: slides an AI can typeset
  audience Platform team
  goal Decide to keep building it
  time 10m
  theme horizon

slide list/cards
  point Three things set it apart
  - Measures
    Real fonts, real widths
  - Explains
    Every finding says what to do
  - Remembers
    One slide relaid per edit
```

A deck is a plain text file (`.kwr`). It exports to an editable PowerPoint file, one HTML
file that plays in any browser, or a PDF.

## Why

Kakiwari is written for AI authors first. An AI that writes a deck in Kakiwari says *what*
each slide argues and picks a layout idiom; Kakiwari does the typesetting and tells it
exactly what does not fit. **An AI spends about half the tokens and half the time on a deck.**
In our measurements, the same deck written by Claude took 3.3 minutes and 266k tokens with
Kakiwari, against 5.9–6.6 minutes and 490k–563k tokens with Marp, Slidev or hand-written HTML
([docs/trials12/measure.md](docs/trials12/measure.md), in Japanese; tokens weighed by price).

## What is here

- **The compiler** (C#, .NET 10): a red-green syntax tree parsed again only round an edit, a
  layout engine that measures with SkiaSharp, and writers for SVG, PNG, PDF, PowerPoint and HTML.
- **The language server** (`Kakiwari.Lsp`, `kakiwari-lsp`): findings as you type, completion,
  hovers, quick fixes, the outline, and the slides for the preview — over the Language Server
  Protocol, so any editor that speaks it can use it.
- **The VS Code extension** (`editors/vscode`): carries the language server and the MCP server,
  and adds a preview beside the editor that lays out again only the slide you changed, color
  tools, presenting, and export.
- **The MCP server** (`Kakiwari.Mcp`): lets an AI read the guide, write and check decks, see
  the slides, and export them — from Claude Code, VS Code's chat, or any MCP client.
- **The command line** (`Kakiwari.Cli`):
  - `kakiwari guide` — how to write a deck, in the order a deck gets written
  - `kakiwari story deck.kwr` — the argument: one point per slide, read on its own
  - `kakiwari check deck.kwr [--json]` — every finding, measured
  - `kakiwari build deck.kwr [--out dir]` — SVG and PNG per slide, PDF, PowerPoint, HTML

## Installing

Install **Kakiwari** from the VS Code Marketplace (publisher `yotsuda`); it carries everything
it needs. For the command line and the MCP server without VS Code, download the archive for
your system from [Releases](https://github.com/yotsuda/Kakiwari/releases) and register
`kakiwari-mcp` with your MCP client, e.g. `claude mcp add --scope user kakiwari -- /path/to/kakiwari-mcp`.

## Building

Needs the .NET 10 SDK, Node.js and PowerShell 7. It is developed and tested on Windows.

```powershell
dotnet test                          # the compiler's tests
pwsh tools/Package-And-Install.ps1   # build the VS Code extension and install it
pwsh tools/Deploy-Mcp.ps1            # place the MCP server and print the command to register it
```

In VS Code, **File > New File… > Kakiwari Deck** starts a deck. Where Claude Code is installed, the
extension asks once whether to add the MCP server to it; **Add the MCP Server to Claude Code** adds it
at any time, **Remove the MCP Server from Claude Code** takes it off again. Uninstalling the extension
takes the server's copy away, and its registration with Claude Code if it points there.

## Documents

- [docs/GUIDE_FOR_LLM.md](docs/GUIDE_FOR_LLM.md) — the guide for AI authors: how to write a deck
- [docs/DESIGN.md](docs/DESIGN.md) — design notes and the reasons for each decision (Japanese)
- [samples/](samples/) — decks that show each kind of slide

## License

Apache License 2.0 — see [LICENSE](LICENSE) and [NOTICE](NOTICE). The fonts in `fonts/` are
under the SIL Open Font License 1.1; third-party works are listed in
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).