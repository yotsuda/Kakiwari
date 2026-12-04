import * as fs from 'fs';
import * as path from 'path';
import * as vscode from 'vscode';

export interface PreviewSlide {
    index: number;
    kind: string;
    svg?: string;
    startLine: number;
    endLine: number;
    errors: number;
    warnings: number;
    /** The slide's errors and warnings, in the order they stand, where they are: a click on a count goes to them. */
    problems?: { severity: 'error' | 'warning'; line: number; character: number }[];
    switchable?: boolean;
    /** Marked `@skip`: kept in the deck, out of the talk; drawn faint. */
    skipped?: boolean;
    /** Marked `@handout`: out of the talk, in the PDF; drawn faint too. */
    handout?: boolean;
    /** A built slide's parts, in fractions of the slide, with the click each comes at (0: from the start). */
    parts?: { step: number; x: number; y: number; w: number; h: number }[];
    /** The slide's `@todo` notes, pinned to the block before each. */
    todos?: { text: string; x: number; y: number; line: number; character: number }[];
}

/** One kind a slide could become, drawn, as the layout gallery shows it. */
export interface Alternative {
    kind: string;
    category: string;
    current: boolean;
    svg: string;
    errors: number;
    warnings: number;
}

export interface PreviewMessage {
    uri: string;
    version: number;
    slides: PreviewSlide[];
    laidOut: number;
    ms: number;
    title: string;
}

/**
 * The preview: every slide, in order, drawn from the SVG the language server sends. The slide under the
 * cursor is framed and kept in view; clicking a slide puts the cursor on its first line.
 */
export class Preview {
    private readonly panel: vscode.WebviewPanel;
    private uri = '';

    constructor(context: vscode.ExtensionContext,
        onReveal: (line: number, character: number | undefined, uri: string) => void,
        onHit: (slide: number, x: number, y: number, line: number, uri: string) => void,
        onReorder: (order: number[], uri: string) => void,
        onAlternatives: (slide: number, uri: string) => Promise<Alternative[]>,
        onSetKind: (slide: number, kind: string, uri: string) => void,
        onExport: (uri: string) => void,
        onPresent: (uri: string, slide: number) => void,
        onAi: (uri: string, slides: number[]) => void,
        fontsDir?: string) {
        this.panel = vscode.window.createWebviewPanel('kakiwari.preview', 'Kakiwari', {
            viewColumn: vscode.ViewColumn.Beside,
            preserveFocus: true,
        }, {
            enableScripts: true,
            retainContextWhenHidden: true,
            localResourceRoots: fontsDir ? [vscode.Uri.file(fontsDir)] : [],
        });
        this.panel.webview.html = html(nonce(), this.panel.webview.cspSource, fontFaces(this.panel.webview, fontsDir));
        this.panel.webview.onDidReceiveMessage(async (m: { type: string; line: number; character?: number; x: number; y: number; order: number[]; slide: number; kind: string }) => {
            if (m.type === 'reveal' && this.uri) onReveal(m.line, m.character, this.uri);
            if (m.type === 'hit' && this.uri) onHit(m.slide, m.x, m.y, m.line, this.uri);
            if (m.type === 'reorder' && this.uri) onReorder(m.order, this.uri);
            if (m.type === 'alternatives' && this.uri) {
                const items = await onAlternatives(m.slide, this.uri);
                void this.panel.webview.postMessage({ type: 'alternatives', slide: m.slide, items });
            }
            if (m.type === 'setKind' && this.uri) onSetKind(m.slide, m.kind, this.uri);
            if (m.type === 'export' && this.uri) onExport(this.uri);
            if (m.type === 'present' && this.uri) onPresent(this.uri, m.slide);
            if (m.type === 'ai' && this.uri) onAi(this.uri, m.order);
        }, undefined, context.subscriptions);
    }

    onDispose(handler: () => void): void {
        this.panel.onDidDispose(handler);
    }

    show(uri: string, message: PreviewMessage | undefined): void {
        this.panel.reveal(undefined, true);
        // The deck shown already (its editor came to the front, as a click here brings it): kept as it is, scrolled where it was.
        if (uri === this.uri) return;
        this.uri = uri;
        void this.panel.webview.postMessage({ type: 'reset' });
        if (message) this.update(message);
    }

    update(message: PreviewMessage): void {
        if (message.uri !== this.uri) return;
        this.panel.title = `Kakiwari: ${message.title || 'deck'}`;
        void this.panel.webview.postMessage({ type: 'preview', message });
    }

    follow(uri: string, line: number): void {
        if (uri === this.uri) void this.panel.webview.postMessage({ type: 'cursor', line });
    }
}

function nonce(): string {
    const chars = 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789';
    return Array.from({ length: 32 }, () => chars[Math.floor(Math.random() * chars.length)]).join('');
}

/**
 * The faces shipped with Kakiwari, loaded into the preview under the family names the SVG asks for:
 * the preview then draws with the very files the layout measured with, installed on this machine or not.
 */
function fontFaces(webview: vscode.Webview, dir: string | undefined): string {
    if (!dir || !fs.existsSync(dir)) return '';
    const faces: [string, string, number][] = [
        ['NotoSansJP-Regular.otf', 'Noto Sans JP', 400],
        ['NotoSansJP-Bold.otf', 'Noto Sans JP', 700],
        ['CascadiaMono-Regular.ttf', 'Cascadia Mono', 400],
    ];
    return faces
        .filter(([file]) => fs.existsSync(path.join(dir, file)))
        .map(([file, family, weight]) => {
            const url = webview.asWebviewUri(vscode.Uri.file(path.join(dir, file)));
            return `@font-face { font-family: '${family}'; font-weight: ${weight}; src: url('${url}'); }`;
        })
        .join('\n');
}

/** The words of the preview, in VS Code's display language (English unless a translation is bundled in l10n/). */
function texts(): Record<string, string> {
    const t = vscode.l10n.t;
    return {
        waiting: t('Waiting for the language server…'),
        overlays: t('Steps · @todo'),
        overlaysTitle: t('Show the click each part comes at and the @todo notes (they are not drawn on the slides)'),
        galleryHelp: t('The same content laid out as other kinds. Choosing one changes one word of the slide line (Ctrl+Z undoes it).'),
        close: t('Close (Esc)'),
        export: t('Export…'),
        present: t('Present'),
        aiTitle: t('Ask AI in Chat about this deck, or the slides chosen (Ctrl+I)'),
        dragCount: t('{0} slides', '{0}'),
        presentTitle: t('Present from the slide at the cursor, or the first one in view (F5)'),
        exportTitle: t('Export the deck: PowerPoint, HTML or PDF, written beside it'),
        galleryTitle: t('Kinds for slide {0}', '{0}'),
        current: t(' (current)'),
        switchTitle: t('Change the kind'),
        switchLabel: t('⇄ Kind'),
        skipped: t('@skip · not presented'),
        handout: t('@handout · PDF only, not presented'),
        slidesCount: t('{0} slides', '{0}'),
        timing: t('laid out {0} in {1} ms', '{0}', '{1}'),
        columns1: t('One slide per row'),
        columns2: t('Two slides per row'),
        columns3: t('Three slides per row'),
        clean: t('No errors or warnings'),
        nextProblem: t('click: the next one in the editor'),
        errors: t('{0} errors', '{0}'),
        warnings: t('{0} warnings', '{0}'),
    };
}

function html(nonce: string, cspSource: string, faces: string): string {
    const words = texts();
    const say = (key: string) => words[key].replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/"/g, '&quot;');
    return /* html */ `<!DOCTYPE html>
<html lang="${vscode.env.language}">
<head>
<meta charset="UTF-8">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src data:; font-src ${cspSource}; style-src 'unsafe-inline'; script-src 'nonce-${nonce}';">
<style>
${faces}
  body { margin: 0; padding: 0; background: var(--vscode-editor-background); color: var(--vscode-foreground);
         font-family: var(--vscode-font-family); font-size: 12px; }
  /* The header, after Lily#'s: tools in groups with a rule between, drawn icons on keys of one height, a key
     that is on pressed in; a narrow preview wraps it onto a second row. Colors from the editor's theme. */
  header { position: sticky; top: 0; z-index: 2; display: flex; flex-wrap: wrap; align-items: center; gap: 8px; row-gap: 6px;
           padding: 7px 12px; background: var(--vscode-sideBarSectionHeader-background, var(--vscode-editorWidget-background));
           border-bottom: 1px solid var(--vscode-panel-border); box-shadow: 0 1px 4px rgba(0, 0, 0, .18); }
  header > * { flex-shrink: 0; }
  header .group { display: flex; align-items: center; gap: 6px; }
  header .sep { width: 1px; height: 20px; background: var(--vscode-panel-border); }
  header .spacer { flex: 1 1 0; }
  header button { display: inline-flex; align-items: center; justify-content: center; gap: 6px; height: 28px; padding: 0 11px;
                  border: 1px solid color-mix(in srgb, var(--vscode-foreground) 24%, transparent); border-radius: 4px; line-height: 1; font: inherit; cursor: pointer;
                  background: var(--vscode-button-secondaryBackground, transparent); color: var(--vscode-button-secondaryForeground, inherit); }
  header button:hover { background: var(--vscode-button-secondaryHoverBackground, var(--vscode-toolbar-hoverBackground)); }
  header button svg { display: block; width: 15px; height: 15px; flex-shrink: 0; }
  header button.icon { width: 36px; padding: 0; }
  /* On: sunk, edged and tinted in the focus color. */
  header button[aria-pressed="true"] { background: color-mix(in srgb, var(--vscode-focusBorder) 24%, transparent);
                  border-color: var(--vscode-focusBorder); box-shadow: inset 0 1px 3px rgba(0, 0, 0, .3); }
  /* The columns: one key of three parts. */
  header .segmented { display: flex; gap: 0; }
  header .segmented button { border-radius: 0; margin-left: -1px; }
  header .segmented button:first-child { border-radius: 4px 0 0 4px; margin-left: 0; }
  header .segmented button:last-child { border-radius: 0 4px 4px 0; }
  header .segmented button[aria-pressed="true"] { position: relative; z-index: 1; }
  header button.primary { font-weight: 600; border-color: transparent;
                  background: var(--vscode-button-background, #0078d4); color: var(--vscode-button-foreground, #fff); }
  header button.primary:hover { background: var(--vscode-button-hoverBackground, #026ec1); }
  header button.primary:active { box-shadow: inset 0 2px 4px rgba(0, 0, 0, .45); transform: translateY(1px); }
  /* The AI key: the button color, a sparkle; pressed, it sinks (the chat opens beside, out of the eye's way). */
  header button.ai { font-size: 15px; border-color: transparent; background: var(--vscode-button-background, #0078d4); color: var(--vscode-button-foreground, #fff); }
  header button.ai:hover { background: var(--vscode-button-hoverBackground, #026ec1); }
  header button.ai:active, header button.ai.pressed { box-shadow: inset 0 2px 4px rgba(0, 0, 0, .45); transform: translateY(1px); filter: brightness(.85); }
  /* The figures: the slides over what this change cost, two small lines in the header's one. */
  header .figures { display: inline-grid; line-height: 1.2; text-align: right; font-variant-numeric: tabular-nums; }
  header .figures #timing { font-size: 11px; opacity: .7; }
  header .badge { height: 22px; padding: 0 9px; gap: 5px; border: none; border-radius: 11px; font-weight: 600; font-variant-numeric: tabular-nums; }
  header .badge svg { width: 13px; height: 13px; }
  header .badge[hidden] { display: none; }
  header .badge.error { background: color-mix(in srgb, var(--vscode-errorForeground) 18%, transparent); color: var(--vscode-errorForeground); }
  header .badge.warning { background: color-mix(in srgb, var(--vscode-editorWarning-foreground) 18%, transparent); color: var(--vscode-editorWarning-foreground); }
  header .badge.clean { cursor: default; background: color-mix(in srgb, var(--vscode-testing-iconPassed, #73c991) 16%, transparent); color: var(--vscode-testing-iconPassed, #73c991); }
  header .badge.error:hover, header .badge.warning:hover { filter: brightness(1.15); }
  main { display: grid; gap: 16px; padding: 16px; grid-template-columns: repeat(var(--columns, 1), minmax(0, 1fr)); }
  /* Scrolled into view (a double click, a badge, the cursor), a slide stands clear of the sticky header. */
  .slide { position: relative; cursor: pointer; scroll-margin-top: 64px; }
  .slide .label { display: flex; gap: 8px; margin-bottom: 4px; opacity: .75; }
  .slide .error { color: var(--vscode-errorForeground); }
  .slide .label .error, .slide .label .warning { cursor: pointer; border-radius: 3px; padding: 0 3px; }
  .slide .label .error:hover, .slide .label .warning:hover { background: var(--vscode-toolbar-hoverBackground, rgba(128,128,128,.2)); text-decoration: underline; }
  .slide .warning { color: var(--vscode-editorWarning-foreground); }
  .slide .frame { outline: 1px solid var(--vscode-panel-border); line-height: 0; box-shadow: 0 1px 4px rgba(0,0,0,.25); }
  .slide.current .frame { outline: 3px solid var(--vscode-focusBorder); }
  .slide.has-error .frame { outline: 3px solid var(--vscode-errorForeground); }
  .slide svg { width: 100%; height: auto; display: block; }
  .slide.dragging { opacity: .35; }
  /* Chosen (Shift or Ctrl and a click), two or more: tinted and edged in the focus color. */
  .slide.selected .frame { outline: 3px solid var(--vscode-focusBorder); }
  .slide.selected .frame::after { content: ""; position: absolute; inset: 0; pointer-events: none;
                                  background: color-mix(in srgb, var(--vscode-focusBorder) 22%, transparent); }
  #dragBadge { position: absolute; top: -100px; left: 0; padding: 4px 10px; border-radius: 12px; font-weight: 600;
               background: var(--vscode-focusBorder); color: #fff; box-shadow: 0 2px 6px rgba(0,0,0,.35); }
  .slide.skipped .frame { opacity: .35; }
  .slide .frame { position: relative; }
  .slide .overlay { position: absolute; inset: 0; pointer-events: none; line-height: 1.2; }
  .slide .part { position: absolute; outline: 1.5px dashed var(--vscode-focusBorder, #0078d4); outline-offset: 3px; }
  .slide .part b { position: absolute; left: -12px; top: -12px; min-width: 18px; height: 18px; padding: 0 3px; box-sizing: border-box;
                   border-radius: 9px; background: var(--vscode-focusBorder, #0078d4); color: #fff; font-size: 11px; font-weight: bold;
                   text-align: center; line-height: 18px; box-shadow: 0 1px 2px rgba(0,0,0,.3); }
  .slide .todo { position: absolute; max-width: 40%; padding: 1px 6px; border-radius: 3px; font-size: 11px; pointer-events: auto; cursor: pointer;
                 background: #f2b134; color: #222; box-shadow: 0 1px 3px rgba(0,0,0,.3); transform: translateY(-100%); }
  .slide .todo:hover { filter: brightness(1.08); box-shadow: 0 1px 5px rgba(0,0,0,.45); }
  main.no-overlays .overlay { display: none; }
  .slide .skip { font-style: italic; }
  .slide .switch { margin-left: auto; background: none; color: inherit; border: 1px solid var(--vscode-panel-border);
                   border-radius: 3px; padding: 0 6px; cursor: pointer; font: inherit; opacity: .9; }
  .slide .switch:hover { background: var(--vscode-toolbar-hoverBackground); }
  #gallery { position: fixed; inset: 0; z-index: 5; display: none; overflow: auto; padding: 16px;
             background: color-mix(in srgb, var(--vscode-editor-background) 94%, transparent); }
  #gallery.open { display: block; }
  #gallery .bar { display: flex; align-items: center; gap: 12px; margin-bottom: 12px; font-size: 13px; }
  #gallery .bar button { margin-left: auto; }
  #gallery .grid { display: grid; gap: 14px; grid-template-columns: repeat(auto-fill, minmax(220px, 1fr)); }
  #gallery .choice { cursor: pointer; }
#gallery .category { grid-column: 1 / -1; margin: 12px 0 0; font-weight: bold; opacity: 0.8; }
  #gallery .choice .frame { outline: 1px solid var(--vscode-panel-border); line-height: 0; }
  #gallery .choice:hover .frame { outline: 2px solid var(--vscode-focusBorder); }
  #gallery .choice.current .frame { outline: 3px solid var(--vscode-focusBorder); }
  #gallery .choice .name { display: flex; gap: 8px; margin-top: 4px; }
  #gallery .choice svg { width: 100%; height: auto; display: block; }
  .slide.drop-before::after, .slide.drop-after::after { content: ""; position: absolute; background: var(--vscode-focusBorder); border-radius: 2px; }
  main[data-columns="1"] .slide.drop-before::after { left: 0; right: 0; top: -11px; height: 5px; }
  main[data-columns="1"] .slide.drop-after::after { left: 0; right: 0; bottom: -11px; height: 5px; }
  main:not([data-columns="1"]) .slide.drop-before::after { top: 0; bottom: 0; left: -11px; width: 5px; }
  main:not([data-columns="1"]) .slide.drop-after::after { top: 0; bottom: 0; right: -11px; width: 5px; }
</style>
</head>
<body>
<header>
  <span class="group">
    <button id="present" class="primary" title="${say('presentTitle')}"><svg viewBox="0 0 16 16" fill="currentColor" aria-hidden="true"><path d="M4.4 2.6c0-.5.5-.8.9-.5l8.2 5.4c.4.3.4.8 0 1.1l-8.2 5.4c-.4.3-.9 0-.9-.5z"/></svg><span>${say('present')}</span></button>
    <button id="export" title="${say('exportTitle')}"><svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M2.5 9.5v4h11v-4"/><path d="M8 2v8.5"/><path d="M4.8 5.2 8 2l3.2 3.2"/></svg><span>${say('export')}</span></button>
    <button id="ai" class="ai icon" title="${say('aiTitle')}" aria-label="AI">✨</button>
  </span>
  <span class="sep"></span>
  <span class="group">
    <button id="overlays" aria-pressed="true" title="${say('overlaysTitle')}"><svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><rect x="1.8" y="3.2" width="12.4" height="9.6" rx="1.4" stroke-dasharray="2 1.6"/><circle cx="4.4" cy="5.8" r="2" fill="currentColor" stroke="none"/></svg><span>${say('overlays')}</span></button>
    <span class="segmented" role="group">
      <button data-columns="1" class="icon" aria-pressed="true" title="${say('columns1')}"><svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.4" aria-hidden="true"><rect x="2" y="2" width="12" height="12" rx="2"/></svg></button>
      <button data-columns="2" class="icon" aria-pressed="false" title="${say('columns2')}"><svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.4" aria-hidden="true"><rect x="2" y="2" width="6" height="6" rx="1.6"/><rect x="8" y="2" width="6" height="6" rx="1.6"/><rect x="2" y="8" width="6" height="6" rx="1.6"/><rect x="8" y="8" width="6" height="6" rx="1.6"/></svg></button>
      <button data-columns="3" class="icon" aria-pressed="false" title="${say('columns3')}"><svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.4" aria-hidden="true"><rect x="2" y="2" width="4" height="4" rx="1.2"/><rect x="6" y="2" width="4" height="4" rx="1.2"/><rect x="10" y="2" width="4" height="4" rx="1.2"/><rect x="2" y="6" width="4" height="4" rx="1.2"/><rect x="6" y="6" width="4" height="4" rx="1.2"/><rect x="10" y="6" width="4" height="4" rx="1.2"/><rect x="2" y="10" width="4" height="4" rx="1.2"/><rect x="6" y="10" width="4" height="4" rx="1.2"/><rect x="10" y="10" width="4" height="4" rx="1.2"/></svg></button>
    </span>
  </span>
  <span class="spacer"></span>
  <span class="group">
    <span class="figures"><span id="stats">${say('waiting')}</span><span id="timing"></span></span>
    <button id="errors" class="badge error" hidden><svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" aria-hidden="true"><circle cx="8" cy="8" r="6.2"/><path d="M5.8 5.8l4.4 4.4M10.2 5.8l-4.4 4.4"/></svg><span></span></button>
    <button id="warnings" class="badge warning" hidden><svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M8 1.8 14.6 13.6H1.4z"/><path d="M8 6.2v3.4"/><circle cx="8" cy="11.6" r=".4" fill="currentColor"/></svg><span></span></button>
    <span id="clean" class="badge clean" hidden title="${say('clean')}"><svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M3 8.4l3.2 3.2L13 4.8"/></svg></span>
  </span>
</header>
<main id="slides" data-columns="1"></main>
<div id="dragBadge"></div>
<div id="gallery"><div class="bar"><b id="galleryTitle"></b><span>${say('galleryHelp')}</span><button id="galleryClose">${say('close')}</button></div><div class="grid" id="galleryGrid"></div></div>
<script nonce="${nonce}">
  const vscode = acquireVsCodeApi();
  const T = ${JSON.stringify(words).replace(/</g, '\\u003c')};
  const fill = (text, ...args) => text.replace(/\\{(\\d)\\}/g, (_, i) => args[Number(i)]);
  const escape = text => text.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/"/g, '&quot;');
  const main = document.getElementById('slides');
  const stats = document.getElementById('stats');
  let slides = [];
  let cursorLine = -1;
  let clickedAt = 0;

  document.getElementById('export').addEventListener('click', () => vscode.postMessage({ type: 'export' }));
  // Ask AI: about the slides chosen (two or more), else the one at the cursor, else the deck.
  const aiButton = document.getElementById('ai');
  function askAi() {
    aiButton.classList.add('pressed');
    setTimeout(() => aiButton.classList.remove('pressed'), 180);
    let order = selected.size > 1 ? [...selected].sort((a, b) => a - b) : [];
    if (order.length === 0) {
      const current = Array.from(main.children).findIndex(el => el.classList.contains('current'));
      if (current >= 0) order = [current];
    }
    vscode.postMessage({ type: 'ai', order });
  }
  aiButton.addEventListener('click', askAi);
  document.addEventListener('keydown', e => {
    if ((e.ctrlKey || e.metaKey) && (e.key === 'i' || e.key === 'I')) { e.preventDefault(); askAi(); }
  });
  // Present: from the slide at the cursor (framed here), else from the first one in view.
  document.getElementById('present').addEventListener('click', () => {
    const els = Array.from(main.children);
    let at = els.findIndex(el => el.classList.contains('current'));
    if (at < 0) at = Math.max(0, els.findIndex(el => el.getBoundingClientRect().bottom > 60));
    vscode.postMessage({ type: 'present', slide: at });
  });

  const overlaysButton = document.getElementById('overlays');
  overlaysButton.addEventListener('click', () => {
    const on = overlaysButton.getAttribute('aria-pressed') !== 'true';
    overlaysButton.setAttribute('aria-pressed', String(on));
    main.classList.toggle('no-overlays', !on);
  });

  // The counts go to the problems in the editor. In the header, each click goes on to the next error (warning) of the
  // deck after the last one gone to, or after the cursor, round to the first; the preview shows its slide.
  let lastSlides = [];
  let lastProblem = null;   // { line, character } of the last one gone to from the header
  const byPlace = (a, b) => a.line - b.line || a.character - b.character;
  function goToProblem(problem, slideIndex) {
    lastProblem = { line: problem.line, character: problem.character };
    clickedAt = Date.now();
    vscode.postMessage({ type: 'reveal', line: problem.line, character: problem.character });
    const el = main.children[slideIndex];
    if (el) el.scrollIntoView({ block: 'nearest', behavior: 'smooth' });
  }
  for (const [id, severity] of [['errors', 'error'], ['warnings', 'warning']]) {
    document.getElementById(id).addEventListener('click', () => {
      const all = lastSlides.flatMap((s, i) => (s.problems || []).filter(p => p.severity === severity).map(p => ({ ...p, slide: i })));
      if (all.length === 0) return;
      // From the last one gone to, while the cursor is still on its line; else from the cursor.
      const from = lastProblem && lastProblem.line === cursorLine ? lastProblem : { line: cursorLine, character: Number.MAX_SAFE_INTEGER };
      const next = all.find(p => byPlace(p, from) > 0) ?? all[0];
      goToProblem(next, next.slide);
    });
  }

  for (const button of document.querySelectorAll('header button[data-columns]')) {
    button.addEventListener('click', () => {
      document.querySelectorAll('header button[data-columns]').forEach(b => b.setAttribute('aria-pressed', String(b === button)));
      main.style.setProperty('--columns', button.dataset.columns);
      main.dataset.columns = button.dataset.columns;
    });
  }

  // Choosing slides: Shift and a click chooses the run from the last one chosen, Ctrl (Cmd) and a click adds or
  // removes one. A plain click chooses only the slide it is on; Escape lets go. Two or more chosen are tinted.
  const selected = new Set();
  let anchor = -1;
  function paintSelection() {
    const many = selected.size > 1;
    Array.from(main.children).forEach((el, i) => el.classList.toggle('selected', many && selected.has(i)));
  }
  function choose(index, run, toggle) {
    if (run) {
      const from = anchor >= 0 ? anchor : Math.max(0, Array.from(main.children).findIndex(el => el.classList.contains('current')));
      if (!toggle) selected.clear();
      for (let i = Math.min(from, index); i <= Math.max(from, index); i++) selected.add(i);
      if (anchor < 0) anchor = from;
    } else {
      if (selected.size === 0) {
        // The first Ctrl+click: the slide at the cursor is the one already chosen.
        const current = Array.from(main.children).findIndex(el => el.classList.contains('current'));
        if (current >= 0 && current !== index) selected.add(current);
      }
      if (selected.has(index)) selected.delete(index); else selected.add(index);
      anchor = index;
    }
    paintSelection();
  }
  const dragBadge = document.getElementById('dragBadge');

  // Dragging slides to a new place (the chosen ones together): the new order goes to the extension, which rewrites
  // the deck through the language server (an ordinary edit: Ctrl+Z undoes it).
  let dragFrom = -1;
  let moving = [];
  const indexOf = el => Array.prototype.indexOf.call(main.children, el);
  const clearMarks = () => main.querySelectorAll('.drop-before, .drop-after').forEach(e => e.classList.remove('drop-before', 'drop-after'));
  const after = (event, el) => {
    const r = el.getBoundingClientRect();
    return main.dataset.columns === '1' ? event.clientY > r.top + r.height / 2 : event.clientX > r.left + r.width / 2;
  };
  function makeDraggable(el) {
    el.draggable = true;
    el.addEventListener('dragstart', e => {
      dragFrom = indexOf(el);
      // A chosen slide takes the others chosen with it; another one goes alone.
      if (!selected.has(dragFrom)) { selected.clear(); selected.add(dragFrom); anchor = dragFrom; paintSelection(); }
      moving = [...selected].sort((a, b) => a - b);
      moving.forEach(i => main.children[i]?.classList.add('dragging'));
      e.dataTransfer.effectAllowed = 'move';
      e.dataTransfer.setData('text/plain', moving.map(i => i + 1).join(','));
      if (moving.length > 1) {
        dragBadge.textContent = fill(T.dragCount, moving.length);
        e.dataTransfer.setDragImage(dragBadge, -12, -12);
      }
    });
    el.addEventListener('dragend', () => {
      main.querySelectorAll('.dragging').forEach(d => d.classList.remove('dragging'));
      clearMarks();
      dragFrom = -1;
      moving = [];
    });
    el.addEventListener('dragover', e => {
      if (dragFrom < 0) return;
      e.preventDefault();
      e.dataTransfer.dropEffect = 'move';
      clearMarks();
      el.classList.add(after(e, el) ? 'drop-after' : 'drop-before');
    });
    el.addEventListener('drop', e => {
      e.preventDefault();
      if (dragFrom < 0) return;
      // The slides moved, in their order, go in where the mark is, among the ones that stay.
      const to = indexOf(el) + (after(e, el) ? 1 : 0);
      const stay = Array.from(main.children, (_, i) => i).filter(i => !moving.includes(i));
      const at = stay.filter(i => i < to).length;
      const order = [...stay.slice(0, at), ...moving, ...stay.slice(at)].map(i => i + 1);
      clearMarks();
      if (order.some((n, i) => n !== i + 1)) {
        vscode.postMessage({ type: 'reorder', order });
        // The slides moved stay chosen, where they now are.
        selected.clear();
        moving.forEach((_, k) => selected.add(at + k));
        anchor = at;
        paintSelection();
      }
      dragFrom = -1;
    });
  }

  // The layout gallery: the same content laid out as each kind that draws it, under its category;
  // choosing one changes the slide line's kind (one word, an ordinary edit).
  const gallery = document.getElementById('gallery');
  const galleryGrid = document.getElementById('galleryGrid');
  const closeGallery = () => gallery.classList.remove('open');
  document.getElementById('galleryClose').addEventListener('click', closeGallery);
  document.addEventListener('keydown', e => {
    if (e.key !== 'Escape') return;
    if (gallery.classList.contains('open')) closeGallery();
    else { selected.clear(); paintSelection(); }
  });
  function showGallery(slide, items) {
    document.getElementById('galleryTitle').textContent = fill(T.galleryTitle, slide);
    galleryGrid.innerHTML = '';
    let category = '';
    for (const item of items) {
      if (item.category !== category) {
        category = item.category;
        const heading = document.createElement('div');
        heading.className = 'category';
        heading.textContent = category + '/';
        galleryGrid.appendChild(heading);
      }
      const choice = document.createElement('div');
      choice.className = 'choice' + (item.current ? ' current' : '');
      const badges = (item.errors ? '<span class="error">✗ ' + item.errors + '</span>' : '')
                   + (item.warnings ? '<span class="warning">⚠ ' + item.warnings + '</span>' : '');
      choice.innerHTML = '<div class="frame"></div><div class="name"><span>' + item.kind + (item.current ? escape(T.current) : '') + '</span>' + badges + '</div>';
      choice.querySelector('.frame').innerHTML = item.svg;
      choice.addEventListener('click', () => {
        if (!item.current) vscode.postMessage({ type: 'setKind', slide, kind: item.kind });
        closeGallery();
      });
      galleryGrid.appendChild(choice);
    }
    gallery.classList.add('open');
  }

  function render(message) {
    const incoming = message.slides;
    while (main.children.length > incoming.length) main.lastElementChild.remove();
    incoming.forEach((s, i) => {
      let el = main.children[i];
      if (!el) {
        el = document.createElement('div');
        el.className = 'slide';
        el.innerHTML = '<div class="label"></div><div class="frame"></div>';
        // A click goes to what it lands on: the smallest block of text, shape or item under it; elsewhere, or with two or
        // three slides to a row, the slide's first line.
        // The server knows the shapes: it says what the click lands on, by their outlines, not their boxes.
        el.addEventListener('click', e => {
          // Shift: the slides from the last one chosen to this one; Ctrl (Cmd): this one in or out. Choosing stays here.
          const index = indexOf(el);
          if (e.shiftKey || e.ctrlKey || e.metaKey) {
            choose(index, e.shiftKey, e.ctrlKey || e.metaKey);
            return;
          }
          selected.clear();
          selected.add(index);
          anchor = index;
          paintSelection();
          clickedAt = Date.now();
          const svg = el.querySelector('.frame svg');
          const start = Number(el.dataset.start);
          // Two or three to a row is for finding a slide: a click goes to its first line. One to a row, to what it lands on.
          if (!svg || main.dataset.columns !== '1') { vscode.postMessage({ type: 'reveal', line: start }); return; }
          const r = svg.getBoundingClientRect();
          vscode.postMessage({ type: 'hit', slide: Number(el.dataset.index), x: (e.clientX - r.left) / r.width, y: (e.clientY - r.top) / r.height, line: start });
        });
        // Two or three to a row, a double click shows the slide alone: one to a row, scrolled to it.
        el.addEventListener('dblclick', e => {
          if (main.dataset.columns === '1' || e.shiftKey || e.ctrlKey || e.metaKey) return;
          document.querySelector('header button[data-columns="1"]').click();
          requestAnimationFrame(() => el.scrollIntoView({ block: 'start' }));
        });
        makeDraggable(el);
        main.appendChild(el);
      }
      el.dataset.start = s.startLine;
      el.dataset.index = i;
      el.dataset.end = s.endLine;
      el.classList.toggle('has-error', s.errors > 0);
      el.classList.toggle('skipped', !!s.skipped);
      const badges = (s.errors ? '<span class="error">✗ ' + s.errors + '</span>' : '')
                   + (s.warnings ? '<span class="warning">⚠ ' + s.warnings + '</span>' : '');
      el.querySelector('.label').innerHTML = '<span>' + (i + 1) + '</span><span>' + s.kind + '</span>'
        + (s.skipped ? '<span class="skip">' + escape(s.handout ? T.handout : T.skipped) + '</span>' : '') + badges
        + (s.switchable ? '<button class="switch" title="' + escape(T.switchTitle) + '">' + escape(T.switchLabel) + '</button>' : '');
      const sw = el.querySelector('.switch');
      if (sw) sw.addEventListener('click', e => { e.stopPropagation(); vscode.postMessage({ type: 'alternatives', slide: i + 1 }); });
      // A count on the slide goes to its errors (warnings) in the editor, the next one at each click.
      for (const severity of ['error', 'warning']) {
        const count = el.querySelector('.label .' + severity);
        if (!count) continue;
        count.title = T.nextProblem;
        count.addEventListener('click', e => {
          e.stopPropagation();
          const mine = (lastSlides[i]?.problems || []).filter(p => p.severity === severity);
          if (mine.length === 0) return;
          const from = lastProblem && lastProblem.line === cursorLine ? lastProblem : null;
          const next = (from && mine.find(p => byPlace(p, from) > 0)) || mine[0];
          goToProblem(next, i);
        });
      }
      const frame = el.querySelector('.frame');
      if (s.svg) frame.innerHTML = s.svg;
      // Overlays over the picture (they are not part of the slide): the click each part comes at, and the @todo notes.
      frame.querySelector('.overlay')?.remove();
      if ((s.parts && s.parts.length) || (s.todos && s.todos.length)) {
        const overlay = document.createElement('div');
        overlay.className = 'overlay';
        const pct = v => (v * 100).toFixed(2) + '%';
        for (const p of s.parts || []) {
          if (p.step === 0) continue;   // there from the start: nothing to number
          const box = document.createElement('div');
          box.className = 'part';
          Object.assign(box.style, { left: pct(p.x), top: pct(p.y), width: pct(p.w), height: pct(p.h) });
          const n = document.createElement('b');
          n.textContent = String(p.step);
          box.appendChild(n);
          overlay.appendChild(box);
        }
        for (const t of s.todos || []) {
          const note = document.createElement('div');
          note.className = 'todo';
          note.style.left = pct(t.x);
          note.style.top = pct(Math.max(t.y, 0.04));
          note.textContent = '✎ ' + t.text;
          // A click on the note goes to its @todo in the editor.
          note.addEventListener('click', e => {
            e.stopPropagation();
            clickedAt = Date.now();
            vscode.postMessage({ type: 'reveal', line: t.line, character: t.character });
          });
          overlay.appendChild(note);
        }
        frame.appendChild(overlay);
      }
    });
    const errors = incoming.reduce((n, s) => n + s.errors, 0);
    const warnings = incoming.reduce((n, s) => n + s.warnings, 0);
    lastSlides = incoming;
    stats.textContent = fill(T.slidesCount, incoming.length);
    document.getElementById('timing').textContent = fill(T.timing, message.laidOut, Math.round(message.ms));
    const badge = (id, count, text) => {
      const el = document.getElementById(id);
      el.hidden = count === 0;
      el.querySelector('span').textContent = String(count);
      el.title = fill(text, count) + ' · ' + T.nextProblem;
    };
    badge('errors', errors, T.errors);
    badge('warnings', warnings, T.warnings);
    document.getElementById('clean').hidden = errors + warnings > 0;
    // Slides gone (the deck shorter): out of the choice too.
    for (const i of [...selected]) if (i >= incoming.length) selected.delete(i);
    paintSelection();
    follow(cursorLine, false);
  }

  function follow(line, scroll) {
    cursorLine = line;
    let current = null;
    for (const el of main.children) {
      const inside = line >= Number(el.dataset.start) && line <= Number(el.dataset.end);
      el.classList.toggle('current', inside);
      if (inside) current = el;
    }
    if (current && scroll) current.scrollIntoView({ block: 'nearest' });
  }

  window.addEventListener('message', event => {
    const m = event.data;
    if (m.type === 'reset') { main.innerHTML = ''; }
    else if (m.type === 'preview') render(m.message);
    // The cursor moved by a click here: the slide is where it is; it is not scrolled into view again.
    else if (m.type === 'cursor') follow(m.line, Date.now() - clickedAt > 1500);
    else if (m.type === 'alternatives' && m.items.length > 0) showGallery(m.slide, m.items);
  });
</script>
</body>
</html>`;
}
