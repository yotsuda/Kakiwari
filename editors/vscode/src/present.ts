import * as fs from 'fs';
import * as http from 'http';
import * as path from 'path';
import { spawn } from 'child_process';
import * as vscode from 'vscode';

/**
 * "Present": the deck's own HTML player, served from this machine only (127.0.0.1) and opened in Edge or
 * Chrome as an app window. The player does the rest: P (or the first click) puts the slides full screen
 * on another monitor and opens the presenter's view. Saving the deck tells the open pages to reload their
 * slides, keeping their place. The same port each time, so the browser remembers the permission to
 * place windows on the monitors.
 */
export class Presenter implements vscode.Disposable {
    private server: http.Server | undefined;
    private port = 0;
    private uri = '';
    private readonly listeners = new Set<http.ServerResponse>();
    private readonly saved: vscode.Disposable;

    constructor(private readonly html: (uri: string) => Promise<{ html?: string; pages?: number[]; error?: string }>) {
        this.saved = vscode.workspace.onDidSaveTextDocument(doc => {
            if (doc.uri.toString() === this.uri) this.changed();
        });
    }

    /** Serves the deck and opens it in the browser, from the slide at the cursor (its place in the talk). */
    async present(uri: string, slideIndex: number): Promise<void> {
        this.uri = uri;
        const answer = await this.html(uri);
        if (answer.error || !answer.html) {
            void vscode.window.showErrorMessage(answer.error ? `Kakiwari: ${answer.error}` : vscode.l10n.t('Kakiwari: the deck could not be made into a page.'));
            return;
        }
        // The page counts the slides of the talk only (no @skip); a skipped slide starts at the next one.
        const pages = answer.pages ?? [];
        let page = pages.findIndex(i => i >= slideIndex);
        if (page < 0) page = Math.max(0, pages.length - 1);
        await this.listen();
        const url = `http://127.0.0.1:${this.port}/deck.html?live&present#${page + 1}`;
        if (!openApp(url)) await vscode.env.openExternal(vscode.Uri.parse(url));
    }

    /** The deck changed on disk: every open page (the slides' and the presenter's) reloads its slides. */
    private changed(): void {
        for (const res of this.listeners) res.write('event: changed\ndata: \n\n');
    }

    private listen(): Promise<void> {
        if (this.server) return Promise.resolve();
        const server = http.createServer((req, res) => void this.handle(req, res));
        const ports = Array.from({ length: 10 }, (_, k) => 48761 + k);
        return new Promise((resolve, reject) => {
            const attempt = () => {
                const port = ports.shift();
                if (port === undefined) { reject(new Error('no free port')); return; }
                server.once('error', attempt);
                server.listen(port, '127.0.0.1', () => {
                    server.removeListener('error', attempt);
                    this.server = server;
                    this.port = port;
                    resolve();
                });
            };
            attempt();
        });
    }

    private async handle(req: http.IncomingMessage, res: http.ServerResponse): Promise<void> {
        const route = (req.url ?? '/').split('?')[0];
        if (route === '/events') {
            res.writeHead(200, { 'content-type': 'text/event-stream', 'cache-control': 'no-store', connection: 'keep-alive' });
            res.write(': kakiwari\n\n');
            this.listeners.add(res);
            req.on('close', () => this.listeners.delete(res));
            return;
        }
        if (route === '/deck.html' && this.uri) {
            const answer = await this.html(this.uri);
            res.writeHead(answer.html ? 200 : 500, { 'content-type': 'text/html; charset=utf-8', 'cache-control': 'no-store' });
            res.end(answer.html ?? (answer.error ?? ''));
            return;
        }
        res.writeHead(404);
        res.end();
    }

    dispose(): void {
        this.saved.dispose();
        for (const res of this.listeners) res.end();
        this.server?.close();
    }
}

/** Opens the page as an app window (no address bar) in Edge or Chrome, if either is installed. */
function openApp(url: string): boolean {
    const browser = browsers().find(p => fs.existsSync(p));
    if (!browser) return false;
    const child = spawn(browser, [`--app=${url}`], { detached: true, stdio: 'ignore' });
    child.on('error', () => void vscode.env.openExternal(vscode.Uri.parse(url)));
    child.unref();
    return true;
}

/** Where Edge and Chrome are, per system: the ones that can place the slides on another monitor. */
function browsers(): string[] {
    if (process.platform === 'win32') {
        const roots = [process.env['ProgramFiles(x86)'], process.env['ProgramFiles'], process.env['LOCALAPPDATA']].filter((r): r is string => !!r);
        return roots.flatMap(r => [path.join(r, 'Microsoft', 'Edge', 'Application', 'msedge.exe'), path.join(r, 'Google', 'Chrome', 'Application', 'chrome.exe')]);
    }
    if (process.platform === 'darwin') {
        return ['/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge', '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome'];
    }
    return ['/usr/bin/microsoft-edge', '/usr/bin/google-chrome', '/usr/bin/google-chrome-stable', '/usr/bin/chromium', '/usr/bin/chromium-browser'];
}
