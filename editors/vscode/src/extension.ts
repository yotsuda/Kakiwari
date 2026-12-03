import * as fs from 'fs';
import * as os from 'os';
import { spawn } from 'child_process';
import * as path from 'path';
import * as vscode from 'vscode';
import { LanguageClient, LanguageClientOptions, ServerOptions } from 'vscode-languageclient/node';
import { Alternative, Preview, PreviewMessage } from './preview';

let client: LanguageClient | undefined;
let preview: Preview | undefined;
/** The last preview message per document, so a panel opened later starts from it. */
const latest = new Map<string, PreviewMessage>();

export async function activate(context: vscode.ExtensionContext): Promise<void> {
    const server = serverPath(context);
    if (!server) {
        void vscode.window.showErrorMessage(
            'Kakiwari: the language server (kakiwari-lsp) was not found. Build Kakiwari.Lsp, or set kakiwari.server.path.');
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
        vscode.commands.registerCommand('kakiwari.present', present),
        vscode.commands.registerCommand('kakiwari.nextKind', () => cycleKind(1)),
        vscode.commands.registerCommand('kakiwari.previousKind', () => cycleKind(-1)),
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
    );

    await client.start();
    kinds = await client.sendRequest<KindLists>('kakiwari/kinds', {});
}

/** The kinds as the language server lists them: the order Ctrl+Shift+Up/Down steps through. */
interface KindLists { all: string[]; outline: string[]; panel: string[] }
let kinds: KindLists | undefined;
let onKind = false;

/** The kind word of a `slide` or `panel` line, when the cursor is on it (or just after it). */
function kindAt(editor: vscode.TextEditor): { keyword: string; kind: string; range: vscode.Range } | undefined {
    if (editor.document.languageId !== 'kakiwari' || !editor.selection.isEmpty) return undefined;
    const pos = editor.selection.active;
    const m = /^(\s*)(slide|panel)( +)(\S+)/.exec(editor.document.lineAt(pos.line).text);
    if (!m || (m[2] === 'slide') !== (m[1].length === 0)) return undefined;
    const start = m[1].length + m[2].length + m[3].length;
    const end = start + m[4].length;
    if (pos.character < start || pos.character > end) return undefined;
    return { keyword: m[2], kind: m[4], range: new vscode.Range(pos.line, start, pos.line, end) };
}

/** Sets `kakiwari.onKind`, which lets Ctrl+Shift+Up/Down change the kind there and keeps their usual meaning elsewhere. */
function updateOnKind(editor: vscode.TextEditor | undefined): void {
    const now = !!editor && !!kinds && !!kindAt(editor);
    if (now !== onKind) {
        onKind = now;
        void vscode.commands.executeCommand('setContext', 'kakiwari.onKind', now);
    }
}

/**
 * The next or previous kind, in place. A diagram steps through the diagrams only: they share the outline
 * form, so every step is the same content drawn another way. Other kinds step through every kind; a
 * panel through those a panel can be. An ordinary edit, so Ctrl+Z takes it back.
 */
async function cycleKind(step: number): Promise<void> {
    const editor = vscode.window.activeTextEditor;
    const at = editor && kinds ? kindAt(editor) : undefined;
    if (!editor || !kinds || !at) return;
    const base = at.keyword === 'panel' ? kinds.panel : kinds.all;
    const list = kinds.outline.includes(at.kind) ? kinds.outline.filter(k => base.includes(k)) : base;
    const i = list.indexOf(at.kind);
    const next = i < 0 ? list[step > 0 ? 0 : list.length - 1] : list[(i + step + list.length) % list.length];
    const offset = Math.min(editor.selection.active.character - at.range.start.character, next.length);
    const ok = await editor.edit(b => b.replace(at.range, next), { undoStopBefore: true, undoStopAfter: true });
    if (ok) {
        const p = at.range.start.translate(0, offset);
        editor.selection = new vscode.Selection(p, p);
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
            (line, target) => reveal(target, line),
            (order, target) => reorder(target, order),
            (slide, target) => client!.sendRequest<Alternative[]>('kakiwari/alternatives', { uri: target, slide }),
            (slide, kind, target) => setKind(target, slide, kind),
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
        void vscode.window.showErrorMessage(`Kakiwari: ${result.error ?? 'the slides could not be reordered.'}`);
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

async function reveal(uri: string, line: number): Promise<void> {
    const document = await vscode.workspace.openTextDocument(vscode.Uri.parse(uri));
    const editor = await vscode.window.showTextDocument(document, vscode.ViewColumn.One);
    const position = new vscode.Position(line, document.lineAt(line).firstNonWhitespaceCharacterIndex);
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

/** Writes the deck beside it as PowerPoint or as one HTML file, and offers to open it. */
async function exportAs(format: 'pptx' | 'html'): Promise<void> {
    const editor = vscode.window.activeTextEditor;
    if (!editor || editor.document.languageId !== 'kakiwari' || !client) return;
    if (editor.document.isUntitled) {
        void vscode.window.showWarningMessage('Kakiwari: save the deck first; the .pptx is written beside it.');
        return;
    }
    const result = await client.sendRequest<{ path?: string; slides?: number; errors?: number; error?: string }>(
        'kakiwari/export', { uri: editor.document.uri.toString(), format });
    if (result.error || !result.path) {
        void vscode.window.showErrorMessage(`Kakiwari: ${result.error ?? 'the export failed.'}`);
        return;
    }
    const note = result.errors ? ` (${result.errors} error(s) still in the deck)` : '';
    const choice = await vscode.window.showInformationMessage(
        `Kakiwari: wrote ${path.basename(result.path)}, ${result.slides} slides${note}.`, 'Open');
    if (choice === 'Open') await vscode.env.openExternal(vscode.Uri.file(result.path));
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
    // from editors/vscode). Either runs from a copy, so that a build or a reinstall can overwrite the
    // original while open windows keep using the server.
    const shipped = path.join(context.extensionPath, 'server');
    const build = path.join(context.extensionPath, '..', '..', 'Kakiwari.Lsp', 'bin', 'Debug', 'net10.0');
    const source = [shipped, build].find(dir => fs.existsSync(path.join(dir, exe)));
    if (!source) return undefined;
    const shadowRoot = path.join(os.tmpdir(), 'kakiwari-lsp-shadow');
    for (const old of fs.existsSync(shadowRoot) ? fs.readdirSync(shadowRoot) : []) {
        try { fs.rmSync(path.join(shadowRoot, old), { recursive: true, force: true }); } catch { /* still running elsewhere */ }
    }
    const shadow = path.join(shadowRoot, `${process.pid}-${Date.now()}`);
    fs.cpSync(source, shadow, { recursive: true });
    fontsDir = path.join(shadow, 'fonts');

    // The presentation viewer: shipped beside the server (so it was copied with it), or in development
    // the repository's own build.
    const viewer = process.platform === 'win32' ? 'kakiwari-show.exe' : 'kakiwari-show';
    showPath = [
        path.join(shadow, 'show', viewer),
        path.join(context.extensionPath, '..', '..', 'Kakiwari.Show', 'bin', 'Debug', 'net10.0-windows', viewer),
    ].find(p => fs.existsSync(p));
    return path.join(shadow, exe);
}

let showPath: string | undefined;
/** The faces shipped beside the server; the preview loads them. */
let fontsDir: string | undefined;

/** Presents the deck in the viewer, from the slide the cursor is on. */
async function present(): Promise<void> {
    const editor = vscode.window.activeTextEditor;
    if (!editor || editor.document.languageId !== 'kakiwari') return;
    if (!showPath) {
        void vscode.window.showErrorMessage('Kakiwari: the presentation viewer (kakiwari-show) is not installed. It runs on Windows.');
        return;
    }
    if (editor.document.isUntitled) {
        void vscode.window.showWarningMessage('Kakiwari: save the deck first.');
        return;
    }
    if (editor.document.isDirty) await editor.document.save();

    const uri = editor.document.uri.toString();
    const line = editor.selection.active.line;
    const slides = latest.get(uri)?.slides ?? [];
    const at = slides.findIndex(s => line >= s.startLine && line <= s.endLine);
    const start = at >= 0 ? at + 1 : 1;
    // The viewer shipped without faces of its own: it uses the server's (KAKIWARI_FONTS).
    const env = fontsDir && fs.existsSync(fontsDir) ? { ...process.env, KAKIWARI_FONTS: fontsDir } : process.env;
    const child = spawn(showPath, [editor.document.uri.fsPath, String(start)], { detached: true, stdio: 'ignore', env });
    child.on('error', e => void vscode.window.showErrorMessage(`Kakiwari: could not start the viewer: ${e.message}`));
    child.unref();
}
