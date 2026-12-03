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
        onReveal: (line: number, uri: string) => void,
        onReorder: (order: number[], uri: string) => void,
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
        this.panel.webview.onDidReceiveMessage((m: { type: string; line: number; order: number[] }) => {
            if (m.type === 'reveal' && this.uri) onReveal(m.line, this.uri);
            if (m.type === 'reorder' && this.uri) onReorder(m.order, this.uri);
        }, undefined, context.subscriptions);
    }

    onDispose(handler: () => void): void {
        this.panel.onDidDispose(handler);
    }

    show(uri: string, message: PreviewMessage | undefined): void {
        this.uri = uri;
        this.panel.reveal(undefined, true);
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

function html(nonce: string, cspSource: string, faces: string): string {
    return /* html */ `<!DOCTYPE html>
<html lang="ja">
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
  .slide.drop-before::after, .slide.drop-after::after { content: ""; position: absolute; background: var(--vscode-focusBorder); border-radius: 2px; }
  main[data-columns="1"] .slide.drop-before::after { left: 0; right: 0; top: -11px; height: 5px; }
  main[data-columns="1"] .slide.drop-after::after { left: 0; right: 0; bottom: -11px; height: 5px; }
  main:not([data-columns="1"]) .slide.drop-before::after { top: 0; bottom: 0; left: -11px; width: 5px; }
  main:not([data-columns="1"]) .slide.drop-after::after { top: 0; bottom: 0; right: -11px; width: 5px; }
</style>
</head>
<body>
<header>
  <span class="stats" id="stats">Waiting for the language server…</span>
  <button data-columns="1" class="on">1</button><button data-columns="2">2</button><button data-columns="3">3</button>
</header>
<main id="slides" data-columns="1"></main>
<script nonce="${nonce}">
  const vscode = acquireVsCodeApi();
  const main = document.getElementById('slides');
  const stats = document.getElementById('stats');
  let slides = [];
  let cursorLine = -1;

  for (const button of document.querySelectorAll('header button')) {
    button.addEventListener('click', () => {
      document.querySelectorAll('header button').forEach(b => b.classList.toggle('on', b === button));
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

  function render(message) {
    const incoming = message.slides;
    while (main.children.length > incoming.length) main.lastElementChild.remove();
    incoming.forEach((s, i) => {
      let el = main.children[i];
      if (!el) {
        el = document.createElement('div');
        el.className = 'slide';
        el.innerHTML = '<div class="label"></div><div class="frame"></div>';
        el.addEventListener('click', () => vscode.postMessage({ type: 'reveal', line: Number(el.dataset.start) }));
        makeDraggable(el);
        main.appendChild(el);
      }
      el.dataset.start = s.startLine;
      el.dataset.end = s.endLine;
      el.classList.toggle('has-error', s.errors > 0);
      const badges = (s.errors ? '<span class="error">✗ ' + s.errors + '</span>' : '')
                   + (s.warnings ? '<span class="warning">⚠ ' + s.warnings + '</span>' : '');
      el.querySelector('.label').innerHTML = '<span>' + (i + 1) + '</span><span>' + s.kind + '</span>' + badges;
      if (s.svg) el.querySelector('.frame').innerHTML = s.svg;
    });
    const errors = incoming.reduce((n, s) => n + s.errors, 0);
    const warnings = incoming.reduce((n, s) => n + s.warnings, 0);
    stats.textContent = incoming.length + ' slides · laid out ' + message.laidOut + ' in ' + message.ms + ' ms'
      + (errors ? ' · ' + errors + ' errors' : '') + (warnings ? ' · ' + warnings + ' warnings' : '');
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
    else if (m.type === 'cursor') follow(m.line, true);
  });
</script>
</body>
</html>`;
}
