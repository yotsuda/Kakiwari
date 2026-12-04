import * as fs from 'fs';
import * as path from 'path';
import { ChildProcess, spawn } from 'child_process';
import { Readable, Writable } from 'stream';

/**
 * A browser of Kakiwari's own for presenting, driven over the DevTools protocol through a pipe (no port is
 * opened). A browser lets a page go full screen only at a person's click or key, once per window, so a
 * page alone cannot open two full-screen windows; driving the browser, "Present" can: it grants the page
 * the permission to place windows on the monitors and gives each window the key press it needs. Both
 * windows then fill their monitors, with no title bar and over the taskbar, before anyone touches them.
 * The profile is Kakiwari's own (no extensions, no sync), so nothing else opens in the presentation.
 */
export class PresentationBrowser {
    private process: ChildProcess | undefined;
    private input: Writable | undefined;
    private nextId = 0;
    private readonly pending = new Map<number, { resolve: (v: any) => void; reject: (e: Error) => void }>();

    constructor(private readonly executable: string, private readonly profile: string) { }

    /**
     * Opens the deck's page and starts presenting: the slides full screen on another monitor, the
     * presenter's view full screen where the page opened. Answers false if the browser could not be driven
     * (the caller then opens the page the ordinary way, and the speaker starts it with a click).
     */
    async present(url: string, origin: string): Promise<boolean> {
        try {
            this.close();
            fs.mkdirSync(this.profile, { recursive: true });
            const child = spawn(this.executable, [
                `--user-data-dir=${this.profile}`, '--remote-debugging-pipe', '--no-first-run', '--no-default-browser-check',
                '--disable-extensions', '--disable-sync', '--disable-features=msImplicitSignin,msEdgeSyncAutoSignIn,msShowFirstRunExperience',
                `--app=${url}`,
            ], { stdio: ['ignore', 'ignore', 'ignore', 'pipe', 'pipe'] });
            this.process = child;
            this.input = child.stdio[3] as Writable;
            this.read(child.stdio[4] as Readable);
            child.on('exit', () => { if (this.process === child) this.close(); });

            await this.send('Browser.grantPermissions', { origin, permissions: ['windowManagement'] });
            // Told when a window closes: the show ended (or was closed) and no window is left, the browser goes too.
            await this.send('Target.setDiscoverTargets', { discover: true });
            const main = await this.attach(u => u.startsWith(origin) && !u.includes('#presenter'));
            await this.loaded(main);
            await this.key(main, 'p');   // the page starts presenting at its first key ("?present")
            const speaker = await this.attach(u => u.includes('#presenter'), 6000).catch(() => undefined);
            if (speaker) {   // several monitors: the presenter's window goes full screen at its first key
                // (a letter: a modifier like Shift is not a press that lets a page go full screen; this first
                // key only does that, the page does not act on it)
                await this.loaded(speaker);
                await this.key(speaker, 'k');
            }
            return true;
        } catch {
            this.close();
            return false;
        }
    }

    close(): void {
        for (const p of this.pending.values()) p.reject(new Error('closed'));
        this.pending.clear();
        try { this.process?.kill(); } catch { /* gone already */ }
        this.process = undefined;
        this.input = undefined;
    }

    /** No page left (the show ended, or its windows were closed): the browser of its own is not left running. */
    private async quitIfNoWindow(): Promise<void> {
        try {
            const { targetInfos } = await this.send('Target.getTargets');
            if (!targetInfos.some((t: { type: string }) => t.type === 'page')) this.close();
        } catch { /* gone already */ }
    }

    // ---- the protocol: JSON messages, each ended by a NUL byte, on file descriptors 3 (in) and 4 (out) ----

    private read(output: Readable): void {
        let buffer = '';
        output.setEncoding('utf8');
        output.on('data', (chunk: string) => {
            buffer += chunk;
            let end: number;
            while ((end = buffer.indexOf('\0')) >= 0) {
                const message = JSON.parse(buffer.slice(0, end));
                buffer = buffer.slice(end + 1);
                if (message.method === 'Target.targetDestroyed') void this.quitIfNoWindow();
                const waiting = message.id !== undefined ? this.pending.get(message.id) : undefined;
                if (!waiting) continue;
                this.pending.delete(message.id);
                if (message.error) waiting.reject(new Error(message.error.message)); else waiting.resolve(message.result);
            }
        });
    }

    private send(method: string, params: object = {}, sessionId?: string): Promise<any> {
        if (!this.input) return Promise.reject(new Error('not running'));
        const id = ++this.nextId;
        const reply = new Promise((resolve, reject) => {
            this.pending.set(id, { resolve, reject });
            setTimeout(() => { if (this.pending.delete(id)) reject(new Error(`${method}: no answer`)); }, 10000);
        });
        this.input.write(JSON.stringify({ id, method, params, sessionId }) + '\0');
        return reply;
    }

    private async attach(match: (url: string) => boolean, timeout = 10000): Promise<string> {
        for (const start = Date.now(); Date.now() - start < timeout;) {
            const { targetInfos } = await this.send('Target.getTargets');
            const target = targetInfos.find((t: { type: string; url: string }) => t.type === 'page' && match(t.url));
            if (target) return (await this.send('Target.attachToTarget', { targetId: target.targetId, flatten: true })).sessionId;
            await sleep(150);
        }
        throw new Error('no such page');
    }

    private async loaded(session: string): Promise<void> {
        for (let n = 0; n < 60; n++) {
            const r = await this.send('Runtime.evaluate', { expression: "document.readyState === 'complete' && !!document.getElementById('presenter')", returnByValue: true }, session);
            if (r.result?.value) { await sleep(300); return; }
            await sleep(150);
        }
        throw new Error('the page did not load');
    }

    /** A real key press in the page, as the browser counts a person's: what lets a window go full screen. */
    private async key(session: string, key: string): Promise<void> {
        await this.send('Page.bringToFront', {}, session);
        const code = 'Key' + key.toUpperCase();
        const vk = key.toUpperCase().charCodeAt(0);
        await this.send('Input.dispatchKeyEvent', { type: 'keyDown', key, code, windowsVirtualKeyCode: vk, text: key.length === 1 ? key : undefined }, session);
        await this.send('Input.dispatchKeyEvent', { type: 'keyUp', key, code, windowsVirtualKeyCode: vk }, session);
    }
}

const sleep = (ms: number) => new Promise(r => setTimeout(r, ms));

/** Where Edge and Chrome are, per system: the browsers that can place the slides on another monitor. */
export function findBrowser(): string | undefined {
    let candidates: string[];
    if (process.platform === 'win32') {
        const roots = [process.env['ProgramFiles(x86)'], process.env['ProgramFiles'], process.env['LOCALAPPDATA']].filter((r): r is string => !!r);
        candidates = roots.flatMap(r => [path.join(r, 'Microsoft', 'Edge', 'Application', 'msedge.exe'), path.join(r, 'Google', 'Chrome', 'Application', 'chrome.exe')]);
    } else if (process.platform === 'darwin') {
        candidates = ['/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge', '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome'];
    } else {
        candidates = ['/usr/bin/microsoft-edge', '/usr/bin/google-chrome', '/usr/bin/google-chrome-stable', '/usr/bin/chromium', '/usr/bin/chromium-browser'];
    }
    return candidates.find(p => fs.existsSync(p));
}
