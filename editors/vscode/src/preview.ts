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
    switchable?: boolean;
    /** Marked `@skip`: kept in the deck, out of the talk; drawn faint. */
    skipped?: boolean;
    /** Marked `@handout`: out of the talk, in the PDF; drawn faint too. */
    handout?: boolean;
    /** A built slide's parts, in fractions of the slide, with the click each comes at (0: from the start). */
    parts?: { step: number; x: number; y: number; w: number; h: number }[];
    /** The slide's `@todo` notes, pinned to the block before each. */
    todos?: { text: string; x: number; y: number }[];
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
        overlays: t('Steps · Notes'),
        overlaysTitle: t('Show the click each part comes at and the @todo notes (they are not drawn on the slides)'),
        galleryHelp: t('The same content laid out as other kinds. Choosing one changes one word of the slide line (Ctrl+Z undoes it).'),
        close: t('Close (Esc)'),
        export: t('Export…'),
        exportTitle: t('Export the deck: PowerPoint, HTML or PDF, written beside it'),
        galleryTitle: t('Kinds for slide {0}', '{0}'),
        current: t(' (current)'),
        switchTitle: t('Change the kind'),
        switchLabel: t('⇄ Kind'),
        skipped: t('@skip · not presented'),
        handout: t('@handout · PDF only, not presented'),
        stats: t('{0} slides · laid out {1} in {2} ms', '{0}', '{1}', '{2}'),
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
  header { position: sticky; top: 0; z-index: 1; display: flex; gap: 12px; align-items: center; padding: 6px 12px;
           background: var(--vscode-editor-background); border-bottom: 1px solid var(--vscode-panel-border); }
  header .stats { flex: 1; opacity: .8; }
  header button { background: none; color: inherit; border: 1px solid var(--vscode-panel-border); border-radius: 3px;
                  padding: 1px 7px; cursor: pointer; }
  header button.on { background: var(--vscode-button-background); color: var(--vscode-button-foreground); }
  header button.primary { margin-left: 8px; border-color: transparent; background: var(--vscode-button-background, #0078d4);
                          color: var(--vscode-button-foreground, #fff); }
  header button.primary:hover { background: var(--vscode-button-hoverBackground, #026ec1); }
  main { display: grid; gap: 16px; padding: 16px; grid-template-columns: repeat(var(--columns, 1), minmax(0, 1fr)); }
  .slide { position: relative; cursor: pointer; }
  .slide .label { display: flex; gap: 8px; margin-bottom: 4px; opacity: .75; }
  .slide .error { color: var(--vscode-errorForeground); }
  .slide .warning { color: var(--vscode-editorWarning-foreground); }
  .slide .frame { outline: 1px solid var(--vscode-panel-border); line-height: 0; box-shadow: 0 1px 4px rgba(0,0,0,.25); }
  .slide.current .frame { outline: 3px solid var(--vscode-focusBorder); }
  .slide.has-error .frame { outline: 3px solid var(--vscode-errorForeground); }
  .slide svg { width: 100%; height: auto; display: block; }
  .slide.dragging { opacity: .35; }
  .slide.skipped .frame { opacity: .35; }
  .slide .frame { position: relative; }
  .slide .overlay { position: absolute; inset: 0; pointer-events: none; line-height: 1.2; }
  .slide .part { position: absolute; outline: 1.5px dashed var(--vscode-focusBorder, #0078d4); outline-offset: 3px; }
  .slide .part b { position: absolute; left: -12px; top: -12px; min-width: 18px; height: 18px; padding: 0 3px; box-sizing: border-box;
                   border-radius: 9px; background: var(--vscode-focusBorder, #0078d4); color: #fff; font-size: 11px; font-weight: bold;
                   text-align: center; line-height: 18px; box-shadow: 0 1px 2px rgba(0,0,0,.3); }
  .slide .todo { position: absolute; max-width: 40%; padding: 1px 6px; border-radius: 3px; font-size: 11px;
                 background: #f2b134; color: #222; box-shadow: 0 1px 3px rgba(0,0,0,.3); transform: translateY(-100%); }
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
  <span class="stats" id="stats">${say('waiting')}</span>
  <button id="overlays" class="on" title="${say('overlaysTitle')}">${say('overlays')}</button>
  <button data-columns="1" class="on">1</button><button data-columns="2">2</button><button data-columns="3">3</button>
  <button id="export" class="primary" title="${say('exportTitle')}">${say('export')}</button>
</header>
<main id="slides" data-columns="1"></main>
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

  const overlaysButton = document.getElementById('overlays');
  overlaysButton.addEventListener('click', () => {
    overlaysButton.classList.toggle('on');
    main.classList.toggle('no-overlays', !overlaysButton.classList.contains('on'));
  });

  for (const button of document.querySelectorAll('header button[data-columns]')) {
    button.addEventListener('click', () => {
      document.querySelectorAll('header button[data-columns]').forEach(b => b.classList.toggle('on', b === button));
      main.style.setProperty('--columns', button.dataset.columns);
      main.dataset.columns = button.dataset.columns;
    });
  }

  // Dragging a slide to a new place: the new order goes to the extension, which rewrites the deck
  // through the language server (an ordinary edit: Ctrl+Z undoes it).
  let dragFrom = -1;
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
      el.classList.add('dragging');
      e.dataTransfer.effectAllowed = 'move';
      e.dataTransfer.setData('text/plain', String(dragFrom + 1));
    });
    el.addEventListener('dragend', () => { el.classList.remove('dragging'); clearMarks(); dragFrom = -1; });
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
      let to = indexOf(el) + (after(e, el) ? 1 : 0);
      const order = Array.from(main.children, (_, i) => i + 1);
      const [moved] = order.splice(dragFrom, 1);
      if (dragFrom < to) to--;
      order.splice(to, 0, moved);
      clearMarks();
      if (order.some((n, i) => n !== i + 1)) vscode.postMessage({ type: 'reorder', order });
      dragFrom = -1;
    });
  }

  // The layout gallery: the same content laid out as each kind that draws it, under its category;
  // choosing one changes the slide line's kind (one word, an ordinary edit).
  const gallery = document.getElementById('gallery');
  const galleryGrid = document.getElementById('galleryGrid');
  const closeGallery = () => gallery.classList.remove('open');
  document.getElementById('galleryClose').addEventListener('click', closeGallery);
  document.addEventListener('keydown', e => { if (e.key === 'Escape') closeGallery(); });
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
        // A click goes to what it lands on: the smallest block of text, shape or item under it; elsewhere, the slide's first line.
        // The server knows the shapes: it says what the click lands on, by their outlines, not their boxes.
        el.addEventListener('click', e => {
          clickedAt = Date.now();
          const svg = el.querySelector('.frame svg');
          const start = Number(el.dataset.start);
          if (!svg) { vscode.postMessage({ type: 'reveal', line: start }); return; }
          const r = svg.getBoundingClientRect();
          vscode.postMessage({ type: 'hit', slide: Number(el.dataset.index), x: (e.clientX - r.left) / r.width, y: (e.clientY - r.top) / r.height, line: start });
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
          overlay.appendChild(note);
        }
        frame.appendChild(overlay);
      }
    });
    const errors = incoming.reduce((n, s) => n + s.errors, 0);
    const warnings = incoming.reduce((n, s) => n + s.warnings, 0);
    stats.textContent = fill(T.stats, incoming.length, message.laidOut, message.ms)
      + (errors ? ' · ' + fill(T.errors, errors) : '') + (warnings ? ' · ' + fill(T.warnings, warnings) : '');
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
