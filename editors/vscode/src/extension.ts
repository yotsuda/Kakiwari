import * as fs from 'fs';
import * as os from 'os';
import * as path from 'path';
import * as vscode from 'vscode';
import { LanguageClient, LanguageClientOptions, ServerOptions } from 'vscode-languageclient/node';
import { Preview, PreviewMessage } from './preview';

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
        vscode.commands.registerCommand('kakiwari.exportPptx', exportPptx),
        vscode.window.onDidChangeTextEditorSelection(e => {
            if (e.textEditor.document.languageId === 'kakiwari') {
                preview?.follow(e.textEditor.document.uri.toString(), e.selections[0].active.line);
            }
        }),
        vscode.window.onDidChangeActiveTextEditor(editor => {
            if (editor?.document.languageId === 'kakiwari' && preview) {
                const uri = editor.document.uri.toString();
                preview.show(uri, latest.get(uri));
            }
        }),
    );

    await client.start();
}

export async function deactivate(): Promise<void> {
    await client?.stop();
}

function openPreview(context: vscode.ExtensionContext): void {
    const editor = vscode.window.activeTextEditor;
    if (!editor || editor.document.languageId !== 'kakiwari') return;
    const uri = editor.document.uri.toString();
    if (!preview) {
        preview = new Preview(context, (line, target) => reveal(target, line));
        preview.onDispose(() => { preview = undefined; });
    }
    preview.show(uri, latest.get(uri));
    void client?.sendRequest('kakiwari/refreshPreview', { uri });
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

async function exportPptx(): Promise<void> {
    const editor = vscode.window.activeTextEditor;
    if (!editor || editor.document.languageId !== 'kakiwari' || !client) return;
    if (editor.document.isUntitled) {
        void vscode.window.showWarningMessage('Kakiwari: save the deck first; the .pptx is written beside it.');
        return;
    }
    const result = await client.sendRequest<{ path?: string; slides?: number; errors?: number; error?: string }>(
        'kakiwari/exportPptx', { uri: editor.document.uri.toString() });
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
    return path.join(shadow, exe);
}
