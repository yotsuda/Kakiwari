import * as fs from 'fs';
import * as os from 'os';
import * as path from 'path';
import { exec } from 'child_process';
import * as vscode from 'vscode';
import { LanguageClient, LanguageClientOptions, ServerOptions } from 'vscode-languageclient/node';
import { Presenter } from './present';
import { Alternative, Preview, PreviewMessage } from './preview';

let client: LanguageClient | undefined;
let preview: Preview | undefined;
/** The last preview message per document, so a panel opened later starts from it. */
const latest = new Map<string, PreviewMessage>();

export async function activate(context: vscode.ExtensionContext): Promise<void> {
    offerMcpToChat(context);
    const server = serverPath(context);
    if (!server) {
        void vscode.window.showErrorMessage(
            vscode.l10n.t('Kakiwari: the language server (kakiwari-lsp) was not found. Build Kakiwari.Lsp, or set kakiwari.server.path.'));
        return;
    }

    const serverOptions: ServerOptions = { command: server, args: [] };
    const clientOptions: LanguageClientOptions = {
        documentSelector: [{ language: 'kakiwari' }],
    };
    client = new LanguageClient('kakiwari', 'Kakiwari', serverOptions, clientOptions);

    client.onNotification('kakiwari/preview', (message: PreviewMessage) => {
        latest.set(message.uri, merge(latest.get(message.uri), message));
        preview?.update(message);
    });

    context.subscriptions.push(
        vscode.commands.registerCommand('kakiwari.openPreview', () => openPreview(context)),
        vscode.commands.registerCommand('kakiwari.showStory', showStory),
        vscode.commands.registerCommand('kakiwari.exportPptx', () => exportAs('pptx')),
        vscode.commands.registerCommand('kakiwari.exportHtml', () => exportAs('html')),
        vscode.commands.registerCommand('kakiwari.exportPdf', () => exportAs('pdf')),
        vscode.commands.registerCommand('kakiwari.present', () => present(context)),
        vscode.commands.registerCommand('kakiwari.newDeck', () => newDeck()),
    vscode.commands.registerCommand('kakiwari.installMcp', () => installMcp(context)),
        vscode.commands.registerCommand('kakiwari.nextKind', () => stepKind(1, 'kind')),
        vscode.commands.registerCommand('kakiwari.previousKind', () => stepKind(-1, 'kind')),
        vscode.commands.registerCommand('kakiwari.nextCategory', () => stepKind(1, 'category')),
        vscode.commands.registerCommand('kakiwari.previousCategory', () => stepKind(-1, 'category')),
        vscode.commands.registerCommand('kakiwari.choosePreset', (uri: string, line: number) => choosePreset(uri, line)),
    vscode.commands.registerCommand('kakiwari.chooseTheme', (uri: string, line: number) => chooseTheme(uri, line)),
        vscode.window.onDidChangeTextEditorSelection(e => {
            if (e.textEditor.document.languageId === 'kakiwari') {
                preview?.follow(e.textEditor.document.uri.toString(), e.selections[0].active.line);
            }
            updateOnKind(e.textEditor);
        }),
        vscode.window.onDidChangeActiveTextEditor(editor => {
            updateOnKind(editor);
            if (editor?.document.languageId === 'kakiwari' && preview) {
                const uri = editor.document.uri.toString();
                preview.show(uri, latest.get(uri));
            }
        }),
        vscode.workspace.onDidChangeTextDocument(e => onColorEdited(e)),
    );

    await client.start();
}

// ---- colors ---------------------------------------------------------------------------------------

/** While Kakiwari itself rewrites a `colors` block: its own edit is not a color changed by hand. */
let adjusting = false;
const pendingAdjust = new Map<string, ReturnType<typeof setTimeout>>();

/**
 * A preset for the `colors` block on `line` (the CodeLens over it): every role written from the preset, the
 * `@fixed` lines kept and the rest made to go with them. An ordinary edit, so Ctrl+Z takes it back.
 */
async function choosePreset(uri: string, line: number): Promise<void> {
    if (!client) return;
    const presets = await client.sendRequest<{ name: string; description: string }[]>('kakiwari/presets', {});
    const picked = await vscode.window.showQuickPick(
        presets.map(p => ({ label: p.name, description: p.description })),
        { placeHolder: vscode.l10n.t('Kakiwari: a preset for every color role (lines marked @fixed are kept)') });
    if (!picked) return;
    const answer = await client.sendRequest<{ start?: number; end?: number; text?: string }>('kakiwari/preset', { uri, line, name: picked.label });
    await replaceLines(uri, answer);
}

/**
 * A color changed by hand on a line of a `colors` block: a moment later, the other colors (not `@fixed`) are
 * made again to go with it, as one edit of its own that Ctrl+Z takes back.
 */
function onColorEdited(e: vscode.TextDocumentChangeEvent): void {
    if (adjusting || e.document.languageId !== 'kakiwari' || !client || e.contentChanges.length !== 1) return;
    const change = e.contentChanges[0];
    const line = change.range.start.line;
    if (change.text.includes('\n') || change.range.end.line !== line) return;
    const text = e.document.lineAt(line).text;
    if (!/^\s+\S+\s+#[0-9A-Fa-f]{6}\b/.test(text) || /@fixed\s*$/.test(text)) return;
    const uri = e.document.uri.toString();
    clearTimeout(pendingAdjust.get(uri));
    pendingAdjust.set(uri, setTimeout(async () => {
        pendingAdjust.delete(uri);
        const answer = await client!.sendRequest<{ start?: number; end?: number; text?: string; version?: number }>('kakiwari/adjustColors', { uri, line });
        // Typed on since: the answer is for a text no longer there.
        if (answer.version !== undefined && answer.version !== e.document.version) return;
        await replaceLines(uri, answer);
    }, 700));
}

/**
 * Ctrl+Shift+Down/Up on a `colors` line: the next or previous preset, written in at once (the `@fixed` lines
 * kept), so the look can be stepped through in the preview. The presets have ends; each step is one edit.
 */
async function stepPreset(editor: vscode.TextEditor, line: number, step: number): Promise<void> {
    const uri = editor.document.uri.toString();
    const version = editor.document.version;
    const answer = await client!.sendRequest<{ name?: string; start?: number; end?: number | string; text?: string; version?: number; place?: number; of?: number }>(
        'kakiwari/stepPreset', { uri, line, step });
    if (typeof answer.end === 'string') {
        vscode.window.setStatusBarMessage(answer.end === 'first'
            ? vscode.l10n.t('Kakiwari: {0} is the first preset', answer.name ?? '')
            : vscode.l10n.t('Kakiwari: {0} is the last preset', answer.name ?? ''), 2000);
        return;
    }
    if (answer.text === undefined || editor.document.version !== version) return;
    await replaceLines(uri, { start: answer.start, end: answer.end as number, text: answer.text });
    vscode.window.setStatusBarMessage(vscode.l10n.t('Kakiwari: colors {0} ({1}/{2})', answer.name ?? '', answer.place ?? 0, answer.of ?? 0), 2000);
}

/** The first word of the nearest line above that is indented less: the block a line stands in. */
function parentWord(document: vscode.TextDocument, line: number): string | undefined {
    const indent = (t: string) => t.length - t.trimStart().length;
    const own = indent(document.lineAt(line).text);
    for (let l = line - 1; l >= 0; l--) {
        const t = document.lineAt(l).text;
        if (t.trim().length > 0 && indent(t) < own) return t.trim().split(/\s+/)[0];
    }
    return undefined;
}

/**
 * Ctrl+Shift+Up/Down on a color of a `colors` block: lighter or darker; Ctrl+Shift+PgUp/PgDn: more or less vivid.
 * The hue stays. Each step is one edit, and like a color typed by hand it has the other colors (not `@fixed`)
 * made again to go with it.
 */
let lastColor: { key: string; hex: string; hsl: [number, number, number] } | undefined;

async function stepColor(editor: vscode.TextEditor, range: vscode.Range, step: number, what: 'lightness' | 'saturation'): Promise<void> {
    const written = editor.document.getText(range);
    // `#RGB` is `#RRGGBB` with each digit doubled.
    const hex = written.length === 4 ? '#' + [...written.slice(1)].map(d => d + d).join('') : written;
    // Stepping on: the exact values of the last step, not the hex read back (rounded; a gray has lost its hue).
    const key = editor.document.uri.toString() + ':' + range.start.line + ':' + range.start.character;
    let [h, s, l] = lastColor?.key === key && lastColor.hex === hex.toUpperCase() ? lastColor.hsl : toHsl(hex);
    // Up (step -1) is lighter, more vivid.
    if (what === 'lightness') l = Math.min(100, Math.max(0, l - step * 4));
    else s = Math.min(100, Math.max(0, s - step * 6));
    const next = toHex(h, s, l);
    const [s2, l2] = [s, l];
    if (next === hex.toUpperCase()) {
        vscode.window.setStatusBarMessage(what === 'lightness'
            ? vscode.l10n.t('Kakiwari: {0} is as light or dark as it goes', hex)
            : vscode.l10n.t('Kakiwari: {0} is as vivid or dull as it goes', hex), 2000);
        return;
    }
    lastColor = { key, hex: next, hsl: [h, s, l] };
    const caret = editor.selection.active;
    // Only the digits that change are replaced, the `#` kept: VS Code's color swatch hangs on the color's text,
    // and replaced whole it goes until VS Code asks for the colors again (a second or more).
    const old = written.length === 7 ? hex.toUpperCase() : '';
    let from = 1, to = written.length;
    if (old) {
        while (from < to && old[from] === next[from]) from++;
        while (to > from && old[to - 1] === next[to - 1]) to--;
    }
    const digits = new vscode.Range(range.start.translate(0, from), range.start.translate(0, to));
    const ok = await editor.edit(b => b.replace(digits, next.slice(from, to + 7 - written.length)), { undoStopBefore: true, undoStopAfter: true });
    if (ok) editor.selection = new vscode.Selection(caret, caret);
    vscode.window.setStatusBarMessage(vscode.l10n.t('Kakiwari: {0} · lightness {1}% · saturation {2}%', next, Math.round(l2), Math.round(s2)), 2000);
}

function toHsl(hex: string): [number, number, number] {
    const [r, g, b] = [1, 3, 5].map(i => parseInt(hex.slice(i, i + 2), 16) / 255);
    const max = Math.max(r, g, b), min = Math.min(r, g, b), l = (max + min) / 2;
    if (max === min) return [0, 0, l * 100];
    const d = max - min;
    const s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
    const h = max === r ? (g - b) / d + (g < b ? 6 : 0) : max === g ? (b - r) / d + 2 : (r - g) / d + 4;
    return [h * 60, s * 100, l * 100];
}

function toHex(h: number, s: number, l: number): string {
    const [sl, ll] = [s / 100, l / 100];
    const a = sl * Math.min(ll, 1 - ll);
    const f = (n: number) => {
        const k = (n + h / 30) % 12;
        return Math.round(255 * (ll - a * Math.max(-1, Math.min(k - 3, 9 - k, 1))));
    };
    return '#' + [f(0), f(8), f(4)].map(v => v.toString(16).padStart(2, '0')).join('').toUpperCase();
}

/**
 * The preview's ✨ (Ask AI in Chat): VS Code's chat in agent mode, its input holding the deck's path and the slides
 * the request is about (their lines chosen in the editor too, which the chat takes in), unsent, for the author to
 * finish. The deck is saved first: the AI changes the file on disk. With no chat here, the words are copied.
 */
async function askAi(uri: string, slides: number[]): Promise<void> {
    const document = vscode.workspace.textDocuments.find(d => d.uri.toString() === uri);
    if (!document) return;
    if (document.isUntitled) {
        void vscode.window.showWarningMessage(vscode.l10n.t('Kakiwari: save the deck first; the AI changes it on disk.'));
        return;
    }
    if (document.isDirty) await document.save();
    const known = latest.get(uri)?.slides ?? [];
    const chosen = slides.filter(i => i >= 0 && i < known.length);
    if (chosen.length > 0) {
        const first = known[chosen[0]], last = known[chosen[chosen.length - 1]];
        const editor = await vscode.window.showTextDocument(document, { viewColumn: vscode.ViewColumn.One, preserveFocus: true });
        const range = new vscode.Range(first.startLine, 0, Math.min(last.endLine, document.lineCount - 1), document.lineAt(Math.min(last.endLine, document.lineCount - 1)).text.length);
        editor.selection = new vscode.Selection(range.start, range.end);
        editor.revealRange(range, vscode.TextEditorRevealType.InCenterIfOutsideViewport);
    }
    const which = chosen.length === 0 ? ''
        : chosen.length === 1 ? vscode.l10n.t(', slide {0}', chosen[0] + 1)
        : vscode.l10n.t(', slides {0}', chosen.map(i => i + 1).join(', '));
    const query = vscode.l10n.t('Kakiwari deck {0}{1} (change it with the kakiwari tools): ', document.uri.fsPath, which);
    const commands = await vscode.commands.getCommands(true);
    if (commands.includes('workbench.action.chat.open')) {
        try {
            await vscode.commands.executeCommand('workbench.action.chat.open', { query, isPartialQuery: true, mode: 'agent' });
            return;
        } catch { /* copied below */ }
    }
    await vscode.env.clipboard.writeText(query);
    void vscode.window.showInformationMessage(vscode.l10n.t("Kakiwari: the request is copied. Paste it to your AI (Claude Code, with Kakiwari's MCP server added)."));
}

/**
 * File > New File… > Kakiwari Deck: a blank deck to write (its brief and a cover, the places to fill in stepped
 * through with Tab), or one an AI writes (where to save it and what it is about, asked of VS Code's chat agent with
 * Kakiwari's tools; with no chat here, the request is copied for another AI, Claude Code say).
 */
async function newDeck(): Promise<void> {
    const blank = { label: '$(file) ' + vscode.l10n.t('Blank deck'), detail: vscode.l10n.t('A brief and a cover slide, to write yourself.'), id: 'blank' };
    const ai = { label: '$(sparkle) ' + vscode.l10n.t('Create with AI'), detail: vscode.l10n.t("Say what it is about; the AI writes the deck with Kakiwari's tools."), id: 'ai' };
    const picked = await vscode.window.showQuickPick([blank, ai], { placeHolder: vscode.l10n.t('Kakiwari: a new deck') });
    if (!picked) return;
    if (picked.id === 'blank') {
        const document = await vscode.workspace.openTextDocument({ language: 'kakiwari', content: '' });
        const editor = await vscode.window.showTextDocument(document);
        const escape = (text: string) => text.replace(/[$}\\]/g, m => '\\' + m);
        const say = (english: string) => escape(vscode.l10n.t(english));
        // The theme a choice among the presets (plain first), and under it the colors its palette's, written out: both
        // always there, so the look is in the deck from the start (CodeLens and Ctrl+Shift+Up/Down change them).
        const names = client ? (await themeList()).map(t => t.name) : ['plain'];
        const themes = ['plain', ...names.filter(n => n !== 'plain')].join(',');
        const colors = client
            ? (await client.sendRequest<{ text: string }>('kakiwari/presetLines', { name: 'paper' })).text
            : '';
        await editor.insertSnippet(new vscode.SnippetString(
            `deck \${1:${say('Title')}}\n`
            + `  audience \${2:${say('who will see it')}}\n`
            + `  goal \${3:${say('what they should do after it')}}\n`
            + `  time \${4:10m}\n`
            + `  theme \${5|${themes}|}\n`
            + escape(colors) + '\n'   // under the theme: the theme's colors
            + `slide deck/cover\n  point \${1}\n  sub \${6:${say('a line under the title')}}\n$0`));
        return;
    }
    const folder = vscode.workspace.workspaceFolders?.[0]?.uri ?? vscode.Uri.file(os.homedir());
    const where = await vscode.window.showSaveDialog({
        defaultUri: vscode.Uri.joinPath(folder, 'deck.kwr'),
        filters: { [vscode.l10n.t('Kakiwari deck')]: ['kwr'] },
        title: vscode.l10n.t('Kakiwari: where the AI saves the deck'),
    });
    if (!where) return;
    const about = await vscode.window.showInputBox({
        prompt: vscode.l10n.t('What is the deck about? Who will see it, how long, what it should show.'),
        placeHolder: vscode.l10n.t('A 15-minute talk for new staff on how we review code'),
        ignoreFocusOut: true,
    });
    if (!about) return;
    const request = vscode.l10n.t('Write a Kakiwari deck with the kakiwari tools and save it as {0}: {1}', where.fsPath, about);
    const commands = await vscode.commands.getCommands(true);
    if (commands.includes('workbench.action.chat.open')) {
        try {
            await vscode.commands.executeCommand('workbench.action.chat.open', { query: request, mode: 'agent' });
            return;
        } catch { /* no chat to open: the request is copied below */ }
    }
    await vscode.env.clipboard.writeText(request);
    void vscode.window.showInformationMessage(vscode.l10n.t("Kakiwari: the request is copied. Paste it to your AI (Claude Code, with Kakiwari's MCP server added)."));
}

type ThemeInfo = { name: string; description: string; palette: string };
let themes: ThemeInfo[] | undefined;
async function themeList(): Promise<ThemeInfo[]> {
    return themes ??= await client!.sendRequest<ThemeInfo[]>('kakiwari/themes', {});
}

/** Ctrl+Shift+Down/Up on the brief's `theme` line: the next or previous preset theme, with ends; one edit each. */
async function stepTheme(editor: vscode.TextEditor, at: { kind: string; range: vscode.Range }, step: number): Promise<void> {
    const list = await themeList();
    const i = list.findIndex(t => t.name === at.kind);
    const j = i < 0 ? 0 : i + step;
    if (j < 0 || j >= list.length) {
        vscode.window.setStatusBarMessage(j < 0
            ? vscode.l10n.t('Kakiwari: {0} is the first theme', at.kind)
            : vscode.l10n.t('Kakiwari: {0} is the last theme', at.kind), 2000);
        return;
    }
    const next = list[j].name;
    const ok = await editor.edit(b => b.replace(at.range, next), { undoStopBefore: true, undoStopAfter: true });
    if (ok) {
        const p = at.range.start.translate(0, next.length);
        editor.selection = new vscode.Selection(p, p);
        vscode.window.setStatusBarMessage(vscode.l10n.t('Kakiwari: theme {0} ({1}/{2})', next, j + 1, list.length), 2000);
    }
}

/** The CodeLens over the brief's `theme` line: a theme from the list, with what each is for. */
async function chooseTheme(uri: string, line: number): Promise<void> {
    if (!client) return;
    const list = await themeList();
    const picked = await vscode.window.showQuickPick(list.map(t => ({ label: t.name, description: t.description })),
        { placeHolder: vscode.l10n.t('Kakiwari: a theme for the deck (its backgrounds and its palette)') });
    const document = vscode.workspace.textDocuments.find(d => d.uri.toString() === uri);
    if (!picked || !document) return;
    const m = /^(\s+theme +)(\S+)/.exec(document.lineAt(line).text);
    if (!m) return;
    const edit = new vscode.WorkspaceEdit();
    edit.replace(document.uri, new vscode.Range(line, m[1].length, line, m[1].length + m[2].length), picked.label);
    await vscode.workspace.applyEdit(edit);
}

async function replaceLines(uri: string, answer: { start?: number; end?: number; text?: string }): Promise<void> {
    if (answer.start === undefined || answer.end === undefined || answer.text === undefined) return;
    const document = vscode.workspace.textDocuments.find(d => d.uri.toString() === uri);
    if (!document) return;
    const edit = new vscode.WorkspaceEdit();
    const lines = answer.text.replace(/\n$/, '').split('\n');
    if (answer.end <= document.lineCount && lines.length === answer.end - answer.start) {
        // As many lines as before: in each line that changed, only the characters that changed, so the color
        // swatches VS Code hangs on the colors' text stay (replaced whole, they go for a second or more).
        lines.forEach((line, i) => {
            const old = document.lineAt(answer.start! + i).text;
            if (old === line) return;
            let from = 0, oldTo = old.length, newTo = line.length;
            while (from < oldTo && from < newTo && old[from] === line[from]) from++;
            while (oldTo > from && newTo > from && old[oldTo - 1] === line[newTo - 1]) { oldTo--; newTo--; }
            edit.replace(document.uri, new vscode.Range(answer.start! + i, from, answer.start! + i, oldTo), line.slice(from, newTo));
        });
    } else {
        const end = answer.end < document.lineCount ? new vscode.Position(answer.end, 0) : document.lineAt(document.lineCount - 1).range.end;
        const text = answer.end < document.lineCount ? answer.text : answer.text.replace(/\n$/, '');
        edit.replace(document.uri, new vscode.Range(new vscode.Position(answer.start, 0), end), text);
    }
    if (edit.size === 0) return;
    adjusting = true;
    try {
        await vscode.workspace.applyEdit(edit);
    } finally {
        adjusting = false;
    }
}

let onKind = false;

/**
 * Where the stepping keys work: on the kind word of a `slide` or `panel` line (or just after it), anywhere
 * on a `colors` line, where they step through the presets, and on a color of a `colors` block, where they make it
 * lighter or darker (Up/Down) and more or less vivid (PgUp/PgDn); so on any other `#RRGGBB` or `#RGB` of the deck
 * (in a drawing, a color of words, a mark).
 */
function kindAt(editor: vscode.TextEditor): { keyword: string; kind: string; range: vscode.Range } | undefined {
    if (editor.document.languageId !== 'kakiwari' || !editor.selection.isEmpty) return undefined;
    const pos = editor.selection.active;
    const colors = /^(\s*)colors\s*$/.exec(editor.document.lineAt(pos.line).text);
    if (colors) return { keyword: 'colors', kind: '', range: new vscode.Range(pos.line, colors[1].length, pos.line, colors[1].length + 6) };
    // A color in a `colors` block, the caret on its `#RRGGBB`: lighter, darker, more or less vivid.
    const color = /^(\s+)(\S+)(\s+)(#[0-9A-Fa-f]{6})\b/.exec(editor.document.lineAt(pos.line).text);
    if (color && parentWord(editor.document, pos.line) === 'colors') {
        const start = color[1].length + color[2].length + color[3].length;
        if (pos.character >= start && pos.character <= start + 7)
            return { keyword: 'color', kind: color[4], range: new vscode.Range(pos.line, start, pos.line, start + 7) };
    }
    // Any other color of the deck, the caret on it: `#RRGGBB` or `#RGB` in a drawing, a color of words (`{#7CC0FF}`), a mark.
    const lineText = editor.document.lineAt(pos.line).text;
    for (const m of lineText.matchAll(/(?<!&)#(?:[0-9A-Fa-f]{6}|[0-9A-Fa-f]{3})(?![0-9A-Za-z_])/g)) {
        const start = m.index!, end = start + m[0].length;
        if (pos.character >= start && pos.character <= end)
            return { keyword: 'color', kind: m[0], range: new vscode.Range(pos.line, start, pos.line, end) };
    }
    // The brief's `theme <name>` (indented: the top-level `theme` block has no value).
    const theme = /^(\s+theme +)(\S+)\s*$/.exec(editor.document.lineAt(pos.line).text);
    if (theme) return { keyword: 'theme', kind: theme[2], range: new vscode.Range(pos.line, theme[1].length, pos.line, theme[1].length + theme[2].length) };
    const m = /^(\s*)(slide|panel)( +)(\S+)/.exec(editor.document.lineAt(pos.line).text);
    if (!m || (m[2] === 'slide') !== (m[1].length === 0)) return undefined;
    const start = m[1].length + m[2].length + m[3].length;
    const end = start + m[4].length;
    if (pos.character < start || pos.character > end) return undefined;
    return { keyword: m[2], kind: m[4], range: new vscode.Range(pos.line, start, pos.line, end) };
}

/** Sets `kakiwari.onKind`, which lets Ctrl+Shift+Up/Down change the kind there and keeps their usual meaning elsewhere. */
function updateOnKind(editor: vscode.TextEditor | undefined): void {
    const now = !!editor && !!kindAt(editor);
    if (now !== onKind) {
        onKind = now;
        void vscode.commands.executeCommand('setContext', 'kakiwari.onKind', now);
    }
}

/**
 * Another kind, in place: the next or previous one (Ctrl+Shift+Up/Down), or the head of a category
 * (Ctrl+Shift+PgUp/PgDn). The server knows the order; the list has ends, where nothing changes. Every
 * kind reads the same content, so only the drawing changes. An ordinary edit, so Ctrl+Z takes it back.
 */
async function stepKind(step: number, by: 'kind' | 'category'): Promise<void> {
    const editor = vscode.window.activeTextEditor;
    const at = editor ? kindAt(editor) : undefined;
    if (!editor || !client || !at) return;
    if (at.keyword === 'colors') {
        if (by === 'kind') await stepPreset(editor, at.range.start.line, step);
        return;
    }
    if (at.keyword === 'theme') {
        if (by === 'kind') await stepTheme(editor, at, step);
        return;
    }
    if (at.keyword === 'color') {
        await stepColor(editor, at.range, step, by === 'kind' ? 'lightness' : 'saturation');
        return;
    }
    const version = editor.document.version;
    const answer = await client.sendRequest<{ kind?: string; end?: 'first' | 'last'; from?: string }>('kakiwari/nextKind',
        { uri: editor.document.uri.toString(), line: at.range.start.line, step, by });
    // Pressed again before the server saw the last change: the answer is for a word no longer there.
    if (answer.from !== at.kind || editor.document.version !== version) return;
    if (answer.end) {
        const first = answer.end === 'first';
        vscode.window.setStatusBarMessage(first ? vscode.l10n.t('Kakiwari: {0} is the first kind', at.kind) : vscode.l10n.t('Kakiwari: {0} is the last kind', at.kind), 2000);
        return;
    }
    const next = answer.kind;
    if (!next) return;
    const offset = Math.min(editor.selection.active.character - at.range.start.character, next.length);
    const ok = await editor.edit(b => b.replace(at.range, next), { undoStopBefore: true, undoStopAfter: true });
    if (ok) {
        const p = at.range.start.translate(0, offset);
        editor.selection = new vscode.Selection(p, p);
    }
}

/**
 * "Add the MCP Server to Claude Code": the MCP server this extension carries (mcp/) copied to a place of
 * its own that outlives the extension's updates (%LOCALAPPDATA%\Kakiwari\mcp, as tools/Deploy-Mcp.ps1 uses),
 * and registered with Claude Code for the user. A file a running server holds is renamed aside, not
 * overwritten (Windows will not overwrite it): running servers keep their files, the next start runs the new.
 */
/** Where the MCP server runs from: a place of its own that outlives the extension's updates (tools/Deploy-Mcp.ps1 uses it too). */
function mcpPlace(context: vscode.ExtensionContext): { source: string; target: string; exe: string; exeName: string } {
    const exeName = process.platform === 'win32' ? 'kakiwari-mcp.exe' : 'kakiwari-mcp';
    const home = process.env.LOCALAPPDATA ?? path.join(os.homedir(), process.platform === 'darwin' ? 'Library/Application Support' : '.local/share');
    const target = path.join(home, 'Kakiwari', 'mcp');
    return { source: path.join(context.extensionPath, 'server'), target, exe: path.join(target, exeName), exeName };
}

/**
 * The MCP server in its place, copied there from the extension when the extension's is newer (or it is not there
 * yet): for VS Code's own chat, which asks for it as an MCP server definition. Undefined if the extension has none.
 */
function deployedMcp(context: vscode.ExtensionContext): string | undefined {
    const { source, target, exe, exeName } = mcpPlace(context);
    const inside = path.join(source, exeName);
    if (!fs.existsSync(inside)) return fs.existsSync(exe) ? exe : undefined;
    try {
        if (!fs.existsSync(exe) || fs.statSync(inside).mtimeMs > fs.statSync(exe).mtimeMs + 1000)
            copyAside(source, target, new Date().toISOString().replace(/\D/g, '').slice(0, 14));
    } catch { /* the one there serves */ }
    return fs.existsSync(exe) ? exe : undefined;
}

/**
 * Kakiwari's MCP server offered to VS Code's own chat (its agent), as Claude Code has it once registered: a deck it
 * creates is opened here. Only where VS Code knows MCP server definitions (1.101 and later).
 */
function offerMcpToChat(context: vscode.ExtensionContext): void {
    const lm = vscode.lm as typeof vscode.lm | undefined;
    if (!lm || typeof lm.registerMcpServerDefinitionProvider !== 'function') return;
    context.subscriptions.push(lm.registerMcpServerDefinitionProvider('kakiwari.mcp', {
        provideMcpServerDefinitions: () => {
            const exe = deployedMcp(context);
            const cli = codeCommand();
            return exe ? [new vscode.McpStdioServerDefinition('Kakiwari', exe, cli ? ['--open-in-code', cli] : [])] : [];
        },
    }));
}

async function installMcp(context: vscode.ExtensionContext): Promise<void> {
    const { source, target, exe, exeName } = mcpPlace(context);
    if (!fs.existsSync(path.join(source, exeName))) {
        void vscode.window.showErrorMessage(vscode.l10n.t('Kakiwari: this extension has no MCP server inside it (build it with tools/Package-And-Install.ps1).'));
        return;
    }
    try {
        await vscode.window.withProgress({ location: vscode.ProgressLocation.Notification, title: vscode.l10n.t('Kakiwari: adding the MCP server…') }, async () => {
            copyAside(source, target, new Date().toISOString().replace(/\D/g, '').slice(0, 14));
        });
    } catch (e) {
        void vscode.window.showErrorMessage(vscode.l10n.t('Kakiwari: could not add the MCP server: {0}', String(e)));
        return;
    }
    // With the VS Code command, the server opens each deck it creates here (its `--open-in-code`).
    const cli = codeCommand();
    const add = `claude mcp add --scope user kakiwari -- "${exe}"` + (cli ? ` --open-in-code "${cli}"` : '');
    const run = (command: string) => new Promise<boolean>(resolve => exec(command, { windowsHide: true }, error => resolve(!error)));
    // Registered before (another place, an older name): taken off first, so the add does not fail on the name.
    await run('claude mcp remove --scope user kakiwari');
    if (await run(add)) {
        void vscode.window.showInformationMessage(vscode.l10n.t('Kakiwari: the MCP server is in {0} and registered with Claude Code. A Claude Code started from now on uses it (in one already open: /mcp, then Reconnect).', target));
        return;
    }
    const copy = vscode.l10n.t('Copy the command');
    const picked = await vscode.window.showWarningMessage(
        vscode.l10n.t('Kakiwari: the MCP server is in {0}, but the claude command was not found. Register it by running this:', target) + `\n${add}`, copy);
    if (picked === copy) await vscode.env.clipboard.writeText(add);
}

/**
 * The command line of the VS Code running this extension (`bin/code.cmd`, `bin/code-insiders`, …): found from where
 * VS Code is, a few folders above its app, by the name its product gives it. Undefined if there is none.
 */
function codeCommand(): string | undefined {
    let name = 'code';
    try { name = JSON.parse(fs.readFileSync(path.join(vscode.env.appRoot, 'product.json'), 'utf8')).applicationName ?? name; } catch { /* the usual name */ }
    const file = process.platform === 'win32' ? `${name}.cmd` : name;
    for (let dir = vscode.env.appRoot, n = 0; n < 5; dir = path.dirname(dir), n++) {
        const candidate = path.join(dir, 'bin', file);
        if (fs.existsSync(candidate)) return candidate;
    }
    return undefined;
}

/** Copies a folder's files over another's; a file in use there is renamed `*.old-<stamp>` first. Old ones nothing holds are deleted. */
function copyAside(from: string, to: string, stamp: string): void {
    fs.mkdirSync(to, { recursive: true });
    for (const entry of fs.readdirSync(to, { withFileTypes: true })) {
        if (entry.isFile() && /\.old-\d+$/.test(entry.name)) {
            try { fs.unlinkSync(path.join(to, entry.name)); } catch { /* still held: next time */ }
        }
    }
    for (const entry of fs.readdirSync(from, { withFileTypes: true })) {
        const source = path.join(from, entry.name);
        const target = path.join(to, entry.name);
        if (entry.isDirectory()) { copyAside(source, target, stamp); continue; }
        try {
            fs.copyFileSync(source, target);
        } catch {
            fs.renameSync(target, `${target}.old-${stamp}`);
            fs.copyFileSync(source, target);
        }
    }
}

export async function deactivate(): Promise<void> {
    await client?.stop();
}

function openPreview(context: vscode.ExtensionContext): void {
    const editor = vscode.window.activeTextEditor;
    if (!editor || editor.document.languageId !== 'kakiwari') return;
    const uri = editor.document.uri.toString();
    if (!preview) {
        preview = new Preview(context,
            (line, character, target) => reveal(target, line, character),
            // A click on a slide: the server says what it lands on; on nothing, the slide's first line.
            async (slide, x, y, line, target) => {
                const at = await client!.sendRequest<{ line?: number; character?: number }>('kakiwari/hit', { uri: target, slide, x, y });
                await reveal(target, at.line ?? line, at.line === undefined ? undefined : at.character);
            },
            (order, target) => reorder(target, order),
            (slide, target) => client!.sendRequest<Alternative[]>('kakiwari/alternatives', { uri: target, slide }),
            (slide, kind, target) => setKind(target, slide, kind),
            target => chooseExport(target),
            (target, slide) => present(context, { uri: target, at: slide }),
            (target, slides) => askAi(target, slides),
            fontsDir);
        preview.onDispose(() => { preview = undefined; });
    }
    preview.show(uri, latest.get(uri));
    void client?.sendRequest('kakiwari/refreshPreview', { uri });
}

/** A slide dragged in the preview: the deck rewritten in the new order, as one edit that Ctrl+Z undoes. */
async function reorder(uri: string, order: number[]): Promise<void> {
    if (!client) return;
    const result = await client.sendRequest<{ text?: string; error?: string }>('kakiwari/reorder', { uri, order });
    if (result.error || result.text === undefined) {
        void vscode.window.showErrorMessage(result.error ? `Kakiwari: ${result.error}` : vscode.l10n.t('Kakiwari: the slides could not be reordered.'));
        return;
    }
    const document = await vscode.workspace.openTextDocument(vscode.Uri.parse(uri));
    if (document.getText() === result.text) return;
    const edit = new vscode.WorkspaceEdit();
    edit.replace(document.uri, new vscode.Range(document.positionAt(0), document.positionAt(document.getText().length)), result.text);
    await vscode.workspace.applyEdit(edit);
}

/** The gallery's choice: the kind word on the slide's `slide` line, replaced (one edit, Ctrl+Z undoes it). */
async function setKind(uri: string, slide: number, kind: string): Promise<void> {
    const start = latest.get(uri)?.slides[slide - 1]?.startLine;
    if (start === undefined) return;
    const document = await vscode.workspace.openTextDocument(vscode.Uri.parse(uri));
    const line = document.lineAt(start).text;
    const match = /^(\s*slide\s+)(\S+)/.exec(line);
    if (!match) return;
    const edit = new vscode.WorkspaceEdit();
    edit.replace(document.uri, new vscode.Range(start, match[1].length, start, match[1].length + match[2].length), kind);
    await vscode.workspace.applyEdit(edit);
}

/** The editor at a line of the deck (at <paramref name="character"/>, else where the line's text starts): where a click in the preview went. */
async function reveal(uri: string, line: number, character?: number): Promise<void> {
    const document = await vscode.workspace.openTextDocument(vscode.Uri.parse(uri));
    const editor = await vscode.window.showTextDocument(document, vscode.ViewColumn.One);
    const position = new vscode.Position(line, character ?? document.lineAt(line).firstNonWhitespaceCharacterIndex);
    editor.selection = new vscode.Selection(position, position);
    editor.revealRange(new vscode.Range(position, position), vscode.TextEditorRevealType.InCenterIfOutsideViewport);
}

async function showStory(): Promise<void> {
    const editor = vscode.window.activeTextEditor;
    if (!editor || editor.document.languageId !== 'kakiwari' || !client) return;
    const story = await client.sendRequest<string>('kakiwari/story', { uri: editor.document.uri.toString() });
    const document = await vscode.workspace.openTextDocument({ content: story, language: 'plaintext' });
    await vscode.window.showTextDocument(document, vscode.ViewColumn.Beside);
}

type Format = 'pptx' | 'html' | 'pdf';

/** The preview's Export button: which format, then the export of the deck the preview shows. */
async function chooseExport(uri: string): Promise<void> {
    const formats: (vscode.QuickPickItem & { format: Format })[] = [
        { format: 'pptx', label: vscode.l10n.t('PowerPoint (.pptx)'), detail: vscode.l10n.t('Editable shapes and text boxes; builds become click animations.') },
        { format: 'html', label: vscode.l10n.t('HTML (.html)'), detail: vscode.l10n.t('One file that opens in any browser and presents itself.') },
        { format: 'pdf', label: vscode.l10n.t('PDF (.pdf)'), detail: vscode.l10n.t('One page per slide, for handing out or printing.') },
    ];
    const choice = await vscode.window.showQuickPick(formats, { placeHolder: vscode.l10n.t('Export the deck as') });
    if (choice) await exportAs(choice.format, uri);
}

/** Writes the deck beside it as PowerPoint, one HTML file or a PDF, and offers to open it. */
async function exportAs(format: Format, uri?: string): Promise<void> {
    // From the preview the deck is named by its URI (the editor may not be the active one); from a command, it is the active editor's.
    const editor = vscode.window.activeTextEditor;
    const document = uri
        ? vscode.workspace.textDocuments.find(d => d.uri.toString() === uri)
        : editor?.document.languageId === 'kakiwari' ? editor.document : undefined;
    if (!document || !client) return;
    if (document.isUntitled) {
        void vscode.window.showWarningMessage(vscode.l10n.t('Kakiwari: save the deck first; the .{0} is written beside it.', format));
        return;
    }
    const result = await client.sendRequest<{ path?: string; slides?: number; errors?: number; error?: string }>(
        'kakiwari/export', { uri: document.uri.toString(), format });
    if (result.error || !result.path) {
        void vscode.window.showErrorMessage(result.error ? `Kakiwari: ${result.error}` : vscode.l10n.t('Kakiwari: the export failed.'));
        return;
    }
    const open = vscode.l10n.t('Open');
    const message = result.errors
        ? vscode.l10n.t('Kakiwari: wrote {0}, {1} slides ({2} error(s) still in the deck).', path.basename(result.path), result.slides ?? 0, result.errors)
        : vscode.l10n.t('Kakiwari: wrote {0}, {1} slides.', path.basename(result.path), result.slides ?? 0);
    // Beside Open, the file shown in its folder, named as VS Code names it on each system.
    const reveal = process.platform === 'win32' ? vscode.l10n.t('Reveal in File Explorer')
        : process.platform === 'darwin' ? vscode.l10n.t('Reveal in Finder') : vscode.l10n.t('Open Containing Folder');
    const choice = await vscode.window.showInformationMessage(message, open, reveal);
    if (choice === open) await vscode.env.openExternal(vscode.Uri.file(result.path));
    else if (choice === reveal) await vscode.commands.executeCommand('revealFileInOS', vscode.Uri.file(result.path));
}

/** A message leaves out the SVG of a slide that did not change: fill it in from the one before. */
function merge(previous: PreviewMessage | undefined, next: PreviewMessage): PreviewMessage {
    return {
        ...next,
        slides: next.slides.map((s, i) => ({ ...s, svg: s.svg ?? previous?.slides[i]?.svg })),
    };
}

function serverPath(context: vscode.ExtensionContext): string | undefined {
    const exe = process.platform === 'win32' ? 'kakiwari-lsp.exe' : 'kakiwari-lsp';
    const configured = vscode.workspace.getConfiguration('kakiwari').get<string>('server.path');
    if (configured && fs.existsSync(configured)) return configured;

    // The server shipped in the extension, or in development the repository's own build (two folders up
    // from editors/vscode).
    const shipped = path.join(context.extensionPath, 'server');
    const build = path.join(context.extensionPath, '..', '..', 'Kakiwari.Lsp', 'bin', 'Debug', 'net10.0');
    const source = [shipped, build].find(dir => fs.existsSync(path.join(dir, exe)));
    if (!source) return undefined;

    // A release carries its own .NET (coreclr beside the server) and a new version installs into a folder
    // of its own: it runs where it is. A build of this machine (the repository's, or a VSIX made from it by
    // tools/Package-And-Install.ps1) is overwritten by the next build or reinstall, so it runs from a copy
    // and open windows keep using theirs.
    const runtime = process.platform === 'win32' ? 'coreclr.dll' : process.platform === 'darwin' ? 'libcoreclr.dylib' : 'libcoreclr.so';
    if (fs.existsSync(path.join(source, runtime))) {
        fontsDir = path.join(source, 'fonts');
        return path.join(source, exe);
    }

    // Only the copies whose window is gone are cleared. Two windows that start together (VS Code restoring
    // them) would otherwise each clear the other's copy before its server has started and holds it.
    const shadowRoot = path.join(os.tmpdir(), 'kakiwari-lsp-shadow');
    const alive = (pid: number): boolean => {
        try { process.kill(pid, 0); return true; } catch (e) { return (e as NodeJS.ErrnoException).code === 'EPERM'; }
    };
    for (const old of fs.existsSync(shadowRoot) ? fs.readdirSync(shadowRoot) : []) {
        const owner = Number(old.split('-')[0]);
        if (Number.isInteger(owner) && owner > 0 && owner !== process.pid && alive(owner)) continue;
        try { fs.rmSync(path.join(shadowRoot, old), { recursive: true, force: true }); } catch { /* still held: the next start clears it */ }
    }
    const shadow = path.join(shadowRoot, `${process.pid}-${Date.now()}`);
    fs.cpSync(source, shadow, { recursive: true });
    fontsDir = path.join(shadow, 'fonts');

    return path.join(shadow, exe);
}

/** The faces shipped beside the server; the preview loads them. */
let fontsDir: string | undefined;

/** Presents the deck: its HTML player, served from this machine and opened in the browser, from the slide the cursor is on. */
/** The deck presented: the active editor's from the slide at its cursor (F5, the editor's button), or the preview's from a slide it names. */
async function present(context: vscode.ExtensionContext, from?: { uri: string; at: number }): Promise<void> {
    if (!client) return;
    let uri: string, at: number;
    if (from) ({ uri, at } = from);
    else {
        const editor = vscode.window.activeTextEditor;
        if (!editor || editor.document.languageId !== 'kakiwari') return;
        uri = editor.document.uri.toString();
        const line = editor.selection.active.line;
        const slides = latest.get(uri)?.slides ?? [];
        at = Math.max(0, slides.findIndex(s => line >= s.startLine && line <= s.endLine));
    }
    if (!presenter) {
        // The presentation browser's profile: Kakiwari's own, kept with the extension's other data.
        const profile = path.join(context.globalStorageUri.fsPath, 'presentation-browser');
        presenter = new Presenter(target => client!.sendRequest('kakiwari/html', { uri: target }), profile);
        context.subscriptions.push(presenter);
    }
    await presenter.present(uri, at);
}

let presenter: Presenter | undefined;