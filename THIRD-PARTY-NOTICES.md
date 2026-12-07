# Third-party notices

Kakiwari is Apache-2.0. The works below are used by it. Each entry says how, because the
obligations differ: a file included in this repository keeps its license beside it; a library
referenced as a package keeps its own license in the package; a library bundled into the
VS Code extension's script keeps its notice here.

## Fonts (included)

Kakiwari measures and draws text with these faces, so that a line breaks in the same place on
every machine. They are in `fonts/` and are copied next to the compiler, the language server
and the MCP server.

### Noto Sans JP — SIL Open Font License 1.1

`fonts/NotoSansJP-Regular.otf`, `fonts/NotoSansJP-Bold.otf`.
Copyright 2014, 2015 Adobe Systems Incorporated (http://www.adobe.com/). Noto is a trademark
of Google Inc. License: `fonts/LICENSE-NotoSansJP.txt`.

### Cascadia Mono — SIL Open Font License 1.1

`fonts/CascadiaMono-Regular.ttf`.
Copyright (c) 2019 - Present, Microsoft Corporation, with Reserved Font Name Cascadia Code.
License: `fonts/LICENSE-CascadiaMono.txt`.

## BudouX (included, ported) — Apache License 2.0

Japanese text is divided into phrases with BudouX's Japanese model. `Kakiwari.Core/Layout/budoux-ja.json`
is the `ja` model of BudouX 0.10.5, unchanged, and `Kakiwari.Core/Layout/Phrases.cs` is a C# port of
its parser. Copyright 2021 Google LLC. https://github.com/google/budoux. Licensed under the
Apache License, Version 2.0, the same license as Kakiwari (`LICENSE`).

## .NET packages (referenced)

The compiler, the language server and the MCP server reference these NuGet packages and the
packages they depend on (49 in all, each with its license in the package):

| Package | License | Used for |
|---|---|---|
| SkiaSharp, SkiaSharp.NativeAssets.* | MIT (its native library includes Skia, BSD-3-Clause; see the package's THIRD-PARTY-NOTICES.txt) | Measuring text, drawing PNG and PDF |
| DocumentFormat.OpenXml | MIT | Writing PowerPoint files |
| StreamJsonRpc | MIT | The language server's JSON-RPC |
| ModelContextProtocol, ModelContextProtocol.Core | Apache-2.0 | The MCP server |
| Microsoft.Extensions.Hosting and its dependencies | MIT | Hosting the MCP server |

The tests also use xunit (Apache-2.0) and Microsoft.NET.Test.Sdk (MIT); they are not shipped.

## npm packages (bundled into the VS Code extension)

`editors/vscode/out/extension.js` is bundled with esbuild and includes:

| Package | Version | License | Copyright |
|---|---|---|---|
| vscode-languageclient | 9.0.1 | MIT | Copyright (c) Microsoft Corporation |
| vscode-languageserver-protocol | 3.17.5 | MIT | Copyright (c) Microsoft Corporation |
| vscode-languageserver-types | 3.17.5 | MIT | Copyright (c) Microsoft Corporation |
| vscode-jsonrpc | 8.2.0 | MIT | Copyright (c) Microsoft Corporation |
| minimatch | 5.1.9 | ISC | Copyright (c) 2011-2023 Isaac Z. Schlueter and Contributors |
| semver | 7.8.6 | ISC | Copyright (c) Isaac Z. Schlueter and Contributors |
| brace-expansion | 2.1.8 | MIT | Copyright (c) 2013 Julian Gruber |
| balanced-match | 1.0.2 | MIT | Copyright (c) 2013 Julian Gruber |

The MIT License: Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal in the Software
without restriction, including without limitation the rights to use, copy, modify, merge,
publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to
whom the Software is furnished to do so, subject to the following conditions: The above
copyright notice and this permission notice shall be included in all copies or substantial
portions of the Software. THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND,
EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR
A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE
LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR
OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS
IN THE SOFTWARE.

The ISC License: Permission to use, copy, modify, and/or distribute this software for any
purpose with or without fee is hereby granted, provided that the above copyright notice and
this permission notice appear in all copies. THE SOFTWARE IS PROVIDED "AS IS" AND THE AUTHOR
DISCLAIMS ALL WARRANTIES WITH REGARD TO THIS SOFTWARE INCLUDING ALL IMPLIED WARRANTIES OF
MERCHANTABILITY AND FITNESS. IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR ANY SPECIAL, DIRECT,
INDIRECT, OR CONSEQUENTIAL DAMAGES OR ANY DAMAGES WHATSOEVER RESULTING FROM LOSS OF USE, DATA OR
PROFITS, WHETHER IN AN ACTION OF CONTRACT, NEGLIGENCE OR OTHER TORTIOUS ACTION, ARISING OUT OF
OR IN CONNECTION WITH THE USE OR PERFORMANCE OF THIS SOFTWARE.

## Sample pictures

The pictures under `samples/` (the landscapes in `samples/images/assets/` and the ACME logo in
`samples/acme/`) were drawn for this project and are under its license. ACME is a made-up name.