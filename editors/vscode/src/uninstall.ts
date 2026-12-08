// What VS Code runs once when the extension is uninstalled (package.json's `vscode:uninstall`): under Node, with no
// `vscode`, after VS Code has let the extension go (the next time VS Code starts). The user's decision, 2026-12-08, the
// same in Soro, Lily# and Shosa: the MCP server's place is not left behind, working on unseen in every Claude Code.
// A registration of the place is taken off Claude Code's list; one of anything else (a build of one's own) is left as
// it is. Then the place is deleted; what an open Claude Code still runs stays (Windows).

import { mcpPlace, NAME, registeredCommand, removePlace, run, samePath } from './mcpPlace';

async function main(): Promise<void> {
    const got = await run(`claude mcp get ${NAME}`);
    const registered = got.ok ? registeredCommand(got.out) : undefined;
    if (registered !== undefined && samePath(registered, mcpPlace().exe)) await run(`claude mcp remove --scope user ${NAME}`);
    removePlace();
}

void main();
