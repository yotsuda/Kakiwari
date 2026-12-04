// Measures each trial from Claude Code's own transcripts: time and tokens, phase by phase.
//   node measure.mjs   -> prints a table and writes measure.md
//
// A trial is one conversation started with the first prompt in prompts.md (it names t2\<tool>\). Every
// later message of the person starts the next phase:
//   1 作成     the deck, checked by eye, until the model says it is done
//   2 書き出し  the PDF and the PowerPoint
//   3 報告     the report (not counted)
// Time is split by what each gap ended in: Claude (up to a reply of the model), 道具 (up to a tool
// result, including any wait on a permission prompt). The person's own time between messages is left out.
// Tokens are the API usage of every model call in the phase (each message counted once): input, cache
// writes, cache reads and output; subagents' calls are added to the phase they ran in. "換算" weighs them
// by price, as input tokens: input 1, cache write 1.25, cache read 0.1, output 5 (Opus's price ratios).
import { readdirSync, readFileSync, writeFileSync, existsSync, statSync } from "node:fs";
import { join, basename } from "node:path";
import { homedir } from "node:os";

// Claude Code keeps a working folder's conversations under ~/.claude/projects/<the folder's path, ":\/" made "-">.
const dir = process.env.MEASURE_DIR ?? join(homedir(), ".claude", "projects", process.cwd().replace(/[:\\/]/g, "-"));
if (!existsSync(dir)) { console.log(`まだ会話がありません: ${dir}`); process.exit(0); }

const read = file => readFileSync(file, "utf8").split("\n").filter(Boolean)
  .map(l => { try { return JSON.parse(l); } catch { return null; } }).filter(e => e && e.timestamp);
const walk = d => readdirSync(d).flatMap(n => { const p = join(d, n); return statSync(p).isDirectory() ? walk(p) : n.endsWith(".jsonl") ? [p] : []; });
const text = c => typeof c === "string" ? c : Array.isArray(c) ? c.filter(b => b.type === "text").map(b => b.text).join("\n") : "";
// A message of the person: not a tool's result, nor what Claude Code adds on its own (a skill's text, isMeta).
const isPrompt = e => e.type === "user" && !e.isSidechain && !e.isMeta && !e.sourceToolUseID && !(Array.isArray(e.message?.content) && e.message.content.some(b => b.type === "tool_result"))
  && !text(e.message?.content).startsWith("<");   // not a command's or a hook's own message
const minutes = ms => (ms / 60000).toFixed(1);
const k = n => (n / 1000).toFixed(1);

const files = walk(dir);
const top = files.filter(f => basename(join(f, "..")) === basename(dir));
// Every model call anywhere (subagents' too), once each, with its time.
const calls = new Map();
for (const f of files)
  for (const e of read(f))
    if (e.type === "assistant" && e.message?.usage && e.message.id && !calls.has(e.message.id))
      calls.set(e.message.id, { t: Date.parse(e.timestamp), u: e.message.usage, side: !!e.isSidechain || !top.includes(f) });

const trials = [];
for (const f of top) {
  const entries = read(f).filter(e => (e.type === "user" || e.type === "assistant") && !e.isSidechain);
  let trial = null;
  for (const e of entries) {
    if (isPrompt(e)) {
      const m = text(e.message?.content).match(/(t\d+)[\\/](kakiwari|slidev|marp|html)[\\/]/);
      if (m && (!trial || trial.name !== `${m[1]}-${m[2]}` || trial.phases.length >= 3)) {
        trials.push(trial = { name: `${m[1]}-${m[2]}`, file: basename(f), start: Date.parse(e.timestamp), phases: [] });
      }
      if (!trial) continue;
      trial.phases.push({ start: Date.parse(e.timestamp), end: Date.parse(e.timestamp), claude: 0, tools: 0, toolCalls: {} });
      continue;
    }
    if (!trial) continue;
    const p = trial.phases.at(-1), t = Date.parse(e.timestamp), gap = Math.max(0, t - p.end);
    p.end = t;
    if (e.type === "assistant") {
      p.claude += gap;
      for (const b of Array.isArray(e.message?.content) ? e.message.content : [])
        if (b.type === "tool_use") { const n = b.name.replace(/^mcp__[^_]+(?:-[^_]+)*__/, ""); p.toolCalls[n] = (p.toolCalls[n] ?? 0) + 1; }
    } else p.tools += gap;
  }
}

// Tokens: each call to the phase whose span holds it.
for (const tr of trials)
  for (const p of tr.phases) {
    Object.assign(p, { input: 0, write: 0, readc: 0, output: 0, sideCalls: 0 });
    for (const { t, u, side } of calls.values()) {
      if (t < p.start || t > p.end) continue;
      p.input += u.input_tokens ?? 0; p.write += u.cache_creation_input_tokens ?? 0;
      p.readc += u.cache_read_input_tokens ?? 0; p.output += u.output_tokens ?? 0;
      if (side) p.sideCalls++;
    }
    p.weighted = p.input + 1.25 * p.write + 0.1 * p.readc + 5 * p.output;
  }

const names = ["作成", "書き出し"];
const row = (tr, i) => {
  const p = tr.phases[i];
  if (!p) return `| ${tr.name} | ${names[i]} | – | | | | | | | | |`;
  const tools = Object.entries(p.toolCalls).sort((a, b) => b[1] - a[1]).map(([n, c]) => `${n} ${c}`).join(", ");
  return `| ${tr.name} | ${names[i]} | ${minutes(p.claude + p.tools)} | ${minutes(p.claude)} | ${minutes(p.tools)} | ${k(p.input + p.write)} | ${k(p.readc)} | ${k(p.output)} | **${k(p.weighted)}** | ${tools}${p.sideCalls ? `（サブエージェント ${p.sideCalls} 回）` : ""} | ${new Date(p.start).toLocaleTimeString("ja-JP")} |`;
};
const sum = (tr, f) => tr.phases.slice(0, 2).reduce((s, p) => s + f(p), 0);
trials.sort((a, b) => a.name.localeCompare(b.name) || a.start - b.start);
const lines = [
  "# 試用 12 の時間とトークン",
  "",
  "時間は分、トークンは千（k）。「入力」は新しく読んだ入力（キャッシュへの書き込みを含む）、「キャッシュ読み」は前の続きとして読み直した分。",
  "「換算」は料金の比（入力 1・キャッシュ書き込み 1.25・キャッシュ読み 0.1・出力 5）で入力トークンに直した量で、費用の比べに使う。",
  "",
  "| 試用 | 段階 | 時間 | うち Claude | うち道具 | 入力 | キャッシュ読み | 出力 | 換算 | 道具の呼び出し | 開始 |",
  "|---|---|---|---|---|---|---|---|---|---|---|",
  ...trials.flatMap(tr => [row(tr, 0), row(tr, 1)]),
  "",
  "## 合計（作成 + 書き出し）",
  "",
  "| 試用 | 時間 | 換算 | 出力 | 会話 |",
  "|---|---|---|---|---|",
  ...trials.map(tr => `| ${tr.name} | ${minutes(sum(tr, p => p.claude + p.tools))} | **${k(sum(tr, p => p.weighted))}** | ${k(sum(tr, p => p.output))} | ${tr.file} |`),
  "",
  "同じ試用が 2 行あるのは、会話を 2 回始めたとき。許可を求める確認に答えるまでの時間は「道具」に入る。",
];
writeFileSync("measure.md", lines.join("\n") + "\n");
console.log(lines.join("\n"));
