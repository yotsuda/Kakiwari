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
        vscode.commands.registerCommand('kakiwari.present', present),
        vscode.commands.registerCommand('kakiwari.nextKind', () => stepKind(1, 'kind')),
        vscode.commands.registerCommand('kakiwari.previousKind', () => stepKind(-1, 'kind')),
        vscode.commands.registerCommand('kakiwari.nextCategory', () => stepKind(1, 'category')),
        vscode.commands.registerCommand('kakiwari.previousCategory', () => stepKind(-1, 'category')),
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
}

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
    const version = editor.document.version;
    const answer = await client.sendRequest<{ kind?: string; end?: 'first' | 'last'; from?: string }>('kakiwari/nextKind',
        { uri: editor.document.uri.toString(), line: at.range.start.line, step, by });
    // Pressed again before the server saw the last change: the answer is for a word no longer there.
    if (answer.from !== at.kind || editor.document.version !== version) return;
    if (answer.end) {
        vscode.window.setStatusBarMessage(answer.end === 'first' ? vscode.l10n.t('Kakiwari: {0} is the first kind', at.kind) : vscode.l10n.t('Kakiwari: {0} is the last kind', at.kind), 2000);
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
            target => chooseExport(target),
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
    const choice = await vscode.window.showInformationMessage(message, open);
    if (choice === open) await vscode.env.openExternal(vscode.Uri.file(result.path));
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
        void vscode.window.showErrorMessage(vscode.l10n.t('Kakiwari: the presentation viewer (kakiwari-show) is not installed. It runs on Windows.'));
        return;
    }
    if (editor.document.isUntitled) {
        void vscode.window.showWarningMessage(vscode.l10n.t('Kakiwari: save the deck first.'));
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
    child.on('error', e => void vscode.window.showErrorMessage(vscode.l10n.t('Kakiwari: could not start the viewer: {0}', e.message)));
    child.unref();
}
