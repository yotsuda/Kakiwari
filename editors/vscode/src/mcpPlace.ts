import { exec } from 'child_process';
import * as fs from 'fs';
import * as os from 'os';
import * as path from 'path';

// The MCP server's own place (%LOCALAPPDATA%\Kakiwari\mcp, the place tools/Deploy-Mcp.ps1 uses) and Claude Code's
// command, without `vscode`: the extension uses them, and so does the program VS Code runs when the extension is
// uninstalled (uninstall.ts), where there is no `vscode`.

export const NAME = 'kakiwari';
export const EXE_NAME = process.platform === 'win32' ? 'kakiwari-mcp.exe' : 'kakiwari-mcp';

/** The place the server runs from: it outlives the extension's updates, and an AI's client is pointed at it once. */
export function mcpPlace(): { target: string; exe: string } {
    const home = process.env.LOCALAPPDATA ?? path.join(os.homedir(), process.platform === 'darwin' ? 'Library/Application Support' : '.local/share');
    const target = path.join(home, 'Kakiwari', 'mcp');
    return { target, exe: path.join(target, EXE_NAME) };
}

/** The file in the place that says which server it was copied from: copied again whenever that changes. */
const COPIED_FROM = '.copied-from';
const isAside = (name: string): boolean => /\.old-\d+$/.test(name);
export const stamp = (): string => new Date().toISOString().replace(/\D/g, '').slice(0, 14);

/**
 * What tells one server apart from another: its folder and its program's size and time. (Comparing the program's time
 * with the copy's missed an update whose program carries an older time than the copy, which is when it was copied.)
 */
function mark(source: string): string {
    const s = fs.statSync(path.join(source, EXE_NAME));
    return `${source}|${s.size}|${Math.round(s.mtimeMs)}`;
}

/**
 * Makes a folder hold what another holds: its files copied over; a file in use there is renamed `*.old-<stamp>` first
 * (Windows will not write over it), and old ones nothing holds are deleted. What the other does not hold is taken away
 * (see `left`): the place is the server's alone.
 */
function copyAside(from: string, to: string, when: string): void {
    fs.mkdirSync(to, { recursive: true });
    for (const entry of fs.readdirSync(to, { withFileTypes: true })) {
        if (entry.isFile() && isAside(entry.name)) {
            try { fs.unlinkSync(path.join(to, entry.name)); } catch { /* still held: next time */ }
        }
    }
    for (const entry of fs.readdirSync(from, { withFileTypes: true })) {
        const source = path.join(from, entry.name);
        const target = path.join(to, entry.name);
        if (entry.isDirectory()) { copyAside(source, target, when); continue; }
        try {
            fs.copyFileSync(source, target);
        } catch {
            fs.renameSync(target, `${target}.old-${when}`);
            fs.copyFileSync(source, target);
        }
    }
    for (const name of left(from, to)) {
        const gone = path.join(to, name);
        try {
            fs.rmSync(gone, { recursive: true, force: true });
        } catch {
            try { fs.renameSync(gone, `${gone}.old-${when}`); } catch { /* held, and not to be renamed: next time */ }
        }
    }
}

/**
 * What a folder holds that the one it is copied from does not (but what was renamed aside, and the mark): to be taken
 * away. (Files an earlier build left in the place can keep today's server from starting: Soro's found a `hostfxr.dll`
 * of a build that carried .NET itself, looked there for the rest of that .NET, and ended.)
 */
function left(from: string, to: string): string[] {
    if (!fs.existsSync(to)) return [];
    const kept = new Set(fs.readdirSync(from));
    return fs.readdirSync(to).filter(name => !kept.has(name) && !isAside(name) && name !== COPIED_FROM);
}

/**
 * The server copied from `source` into its place, if it is not there, was copied from another server (another version
 * of the extension), or the place holds what the server does not. `always`: copied in any case.
 */
export function placeServer(source: string, always = false): void {
    const { target, exe } = mcpPlace();
    const now = mark(source);
    const markFile = path.join(target, COPIED_FROM);
    const before = fs.existsSync(markFile) ? fs.readFileSync(markFile, 'utf8') : undefined;
    if (always || !fs.existsSync(exe) || before !== now || left(source, target).length > 0) {
        copyAside(source, target, stamp());
        fs.writeFileSync(markFile, now);
    }
}

/** The place deleted. A file a running Claude Code still holds stays (Windows), and goes with the next removal. */
export function removePlace(): void {
    try { fs.rmSync(mcpPlace().target, { recursive: true, force: true }); } catch { /* held by a Claude Code that runs it */ }
}

/** Runs a command line: whether it succeeded, and what it printed. */
export const run = (command: string): Promise<{ ok: boolean; out: string }> =>
    new Promise(resolve => exec(command, { windowsHide: true, timeout: 30000 }, (error, stdout) => resolve({ ok: !error, out: String(stdout) })));

/** The program a server is registered with, from what `claude mcp get` prints (its `Command:` line). */
export function registeredCommand(got: string): string | undefined {
    const line = got.split(/\r?\n/).map(l => l.trim()).find(l => l.startsWith('Command:'));
    return line?.slice('Command:'.length).trim() || undefined;
}

/** Two paths of one file: case and / against \ aside. */
export const samePath = (a: string, b: string): boolean =>
    path.normalize(a).replace(/\\/g, '/').toLowerCase() === path.normalize(b).replace(/\\/g, '/').toLowerCase();
