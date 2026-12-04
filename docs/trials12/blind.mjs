// Blind set: turns each tool's deck.pdf into PNG pages under shuffled letters, with a score sheet.
//   node blind.mjs   -> blind/index.html (open this in a browser)
// Expected layout: t2/<tool>/deck.pdf, tool = kakiwari | slidev | marp | html.
// Which letter is which tool is kept in the page itself, encoded, and shown only by the button at the
// bottom, after scoring. Scores stay in the browser (localStorage) and can be copied out as Markdown.
import { pdf } from "pdf-to-img";
import { existsSync, mkdirSync, rmSync, writeFileSync } from "node:fs";
import { join } from "node:path";
import { randomInt } from "node:crypto";

const task = "t2";
const tools = ["kakiwari", "slidev", "marp", "html"].filter(t => existsSync(join(task, t, "deck.pdf")));
const letters = ["A", "B", "C", "D"].slice(0, tools.length);
const order = [...tools];
for (let i = order.length - 1; i > 0; i--) { const j = randomInt(i + 1); [order[i], order[j]] = [order[j], order[i]]; }
if (existsSync("blind")) rmSync("blind", { recursive: true });
mkdirSync("blind");

const criteria = [
  ["finish", "完成度（このまま授業で使えるか）"],
  ["figures", "図のわかりやすさ"],
  ["look", "見た目の美しさ・統一感"],
  ["text", "文字の読みやすさ・量"],
  ["story", "話の流れ・順に見せる工夫"],
];

let decks = "";
for (let i = 0; i < order.length; i++) {
  const letter = letters[i], dir = join("blind", letter);
  mkdirSync(dir, { recursive: true });
  // Every deck at one width (1440 px), so the size of the pages gives nothing away.
  const file = join(task, order[i], "deck.pdf");
  let width = 0;
  for await (const page of await pdf(file, { scale: 1 })) { width = page.readUInt32BE(16); break; }
  let n = 0, imgs = "";
  for await (const page of await pdf(file, { scale: 1440 / width })) {
    const name = String(++n).padStart(2, "0") + ".png";
    writeFileSync(join(dir, name), page);
    imgs += `<a href="${letter}/${name}" target="_blank"><img src="${letter}/${name}" loading="lazy"></a>`;
  }
  const rows = criteria.map(([id, label]) => `<label>${label} <select data-l="${letter}" data-c="${id}"><option></option>${[1, 2, 3, 4, 5].map(v => `<option>${v}</option>`).join("")}</select></label>`).join("");
  decks += `<section class="deck"><h2>${letter}（${n} 枚）</h2><div class="grid">${imgs}</div>
<div class="score">${rows}<label class="note">ひとこと <input data-l="${letter}" data-c="note" size="60"></label></div></section>`;
}

const key = Buffer.from(JSON.stringify(Object.fromEntries(letters.map((l, i) => [l, order[i]])))).toString("base64");
const html = `<!DOCTYPE html><html lang="ja"><meta charset="utf-8"><title>目隠しの見比べ（試用 12）</title>
<style>
body{font-family:"BIZ UDPGothic",sans-serif;margin:24px;background:#eee;color:#222}
.deck{background:#fff;padding:16px;margin:16px 0;border-radius:6px}
.grid{display:flex;flex-wrap:wrap;gap:8px}.grid img{width:300px;border:1px solid #ccc}
.score{display:flex;flex-wrap:wrap;gap:8px 24px;margin-top:12px;font-size:14px}.note{flex-basis:100%}
#rank,#reveal{margin:16px 0}button{font-size:16px;padding:6px 16px}pre{background:#fff;padding:12px}
</style>
<h1>目隠しの見比べ（試用 12・空の授業）</h1>
<p>同じお題を 4 つの方法で作ったデッキです。どれがどの方法かは伏せてあります。画像を押すと大きく開きます。
各項目を 1（悪い）〜 5（良い）で付け、最後に順位を書いてから、いちばん下のボタンで正体を見てください。点はこのブラウザに残ります。</p>
${decks}
<div id="rank">順位（良い順に記号を、例: B C A D） <input id="order" size="20"></div>
<div id="reveal"><button id="show">採点を終えて、正体を見る</button> <button id="copy">結果を Markdown でコピー</button></div>
<pre id="out"></pre>
<script>
const key = JSON.parse(atob("${key}"));
const store = "blind-trials12";
const saved = JSON.parse(localStorage.getItem(store) || "{}");
const fields = [...document.querySelectorAll("[data-l]")];
for (const f of fields) { const v = saved[f.dataset.l + "." + f.dataset.c]; if (v) f.value = v; }
const order = document.getElementById("order"); order.value = saved.order || "";
const save = () => { const s = { order: order.value }; for (const f of fields) s[f.dataset.l + "." + f.dataset.c] = f.value; localStorage.setItem(store, JSON.stringify(s)); };
document.addEventListener("change", save); document.addEventListener("input", save);
const crit = ${JSON.stringify(criteria)};
const table = reveal => {
  const ls = Object.keys(key);
  let md = "| 記号 | " + (reveal ? "方法 | " : "") + crit.map(c => c[1].replace(/（.*）/, "")).join(" | ") + " | 合計 | ひとこと |\\n|" + "---|".repeat(crit.length + (reveal ? 4 : 3)) + "\\n";
  for (const l of ls) {
    const v = crit.map(c => document.querySelector('[data-l="' + l + '"][data-c="' + c[0] + '"]').value || "–");
    const total = v.reduce((s, x) => s + (Number(x) || 0), 0);
    md += "| " + l + " | " + (reveal ? key[l] + " | " : "") + v.join(" | ") + " | " + total + " | " + (document.querySelector('[data-l="' + l + '"][data-c="note"]').value || "") + " |\\n";
  }
  return md + "\\n順位: " + (order.value || "（未記入）") + (reveal ? "（" + order.value.split(/\\s+/).filter(Boolean).map(l => key[l.toUpperCase()] || l).join(" > ") + "）" : "");
};
document.getElementById("show").onclick = () => {
  const empty = fields.filter(f => f.tagName === "SELECT" && !f.value).length;
  if (empty && !confirm("まだ " + empty + " か所が空です。それでも正体を見ますか？")) return;
  document.getElementById("out").textContent = table(true);
  for (const h of document.querySelectorAll(".deck h2")) h.textContent += " … " + key[h.textContent[0]];
};
document.getElementById("copy").onclick = () => navigator.clipboard.writeText(document.getElementById("out").textContent || table(false));
</script>`;
writeFileSync(join("blind", "index.html"), html);
console.log(`blind/index.html: ${letters.join(", ")} (${order.length} decks)`);
