#!/usr/bin/env node
// Runs POST_DEPLOY.md's automated items against the deployed installation.
//
//   node .github/scripts/post-deploy-check.mjs --target <daemon version> [--timeout <ms>] [--file POST_DEPLOY.md]
//
// Without --target nothing is run: the table is only read. An item's command is the FIRST code span of its row's Check
// cell (`\|` unescaped); it runs under the shell with $TARGET set (the value is never substituted into the text), under
// a time limit that kills its process tree. PostDeployCommandFlows reads the same `inspect`, so the tests run exactly
// what a person runs.
import { spawn, spawnSync } from "node:child_process";
import { readFileSync, realpathSync } from "node:fs";
import { fileURLToPath } from "node:url";
import { parseArgs } from "node:util";

/** How much of a command's output is kept: enough for its verdict line, never the whole of a runaway one. */
const KEPT_OUTPUT = 64 * 1024;

/** Rows of the first markdown table in the document, as arrays of trimmed cells; `\|` is a pipe inside a cell. */
function parseTable(text) {
  const lines = text.split(/\r?\n/);
  const start = lines.findIndex((line, i) => line.trim().startsWith("|") && /^\s*\|[\s:|-]+\|\s*$/.test(lines[i + 1] ?? ""));
  if (start < 0) return { headers: [], rows: [] };
  const cells = (line) => line.trim()
    .replace(/^\|/, "").replace(/(?<!\\)\|$/, "")
    .split(/(?<!\\)\|/)
    .map((cell) => cell.trim().replace(/\\\|/g, "|"));
  const rows = [];
  for (let i = start + 2; i < lines.length && lines[i].trim().startsWith("|"); i += 1) rows.push(cells(lines[i]));
  return { headers: cells(lines[start]), rows };
}

/** The items of the table, and what keeps one from being run. */
export function inspect(text) {
  const { headers, rows } = parseTable(text);
  const column = (needle) => headers.findIndex((h) => h.toLowerCase().includes(needle));
  const [symptom, check, auto] = [column("lose"), column("check"), column("auto")];
  if (rows.length === 0 || symptom < 0 || check < 0 || auto < 0) {
    return { findings: ["no table with the columns: what a person loses, Check, Auto"], items: [] };
  }

  const items = rows.map((row, index) => ({
    number: index + 1,
    symptom: row[symptom] ?? "",
    command: /`([^`]+)`/.exec(row[check] ?? "")?.[1]?.trim() ?? "",
    manual: (row[auto] ?? "").toLowerCase() !== "auto",
  }));
  const findings = items.filter((i) => !i.manual && i.command === "").map((i) => `item ${i.number} is "auto" and its check holds no \`command\``);
  return { findings, items };
}

function killTree(child) {
  if (process.platform === "win32") {
    spawnSync("taskkill", ["/T", "/F", "/PID", String(child.pid)], { stdio: "ignore", timeout: 10_000 });
    return;
  }
  try { process.kill(-child.pid, "SIGKILL"); } catch { /* already gone */ }
}

let running = null;

function runCommand(command, env, timeoutMs) {
  return new Promise((resolve) => {
    const child = spawn(command, { shell: true, env, detached: process.platform !== "win32", stdio: ["ignore", "pipe", "pipe"] });
    running = child;
    let out = "";
    let err = "";
    let timedOut = false;
    child.stdout.on("data", (chunk) => { out = (out + chunk).slice(-KEPT_OUTPUT); });
    child.stderr.on("data", (chunk) => { err = (err + chunk).slice(-KEPT_OUTPUT); });
    const timer = setTimeout(() => { timedOut = true; killTree(child); }, timeoutMs);
    const done = (code) => {
      clearTimeout(timer);
      running = null;
      resolve({ code, timedOut, out, err });
    };
    child.on("error", (error) => { err += error.message; done(127); });
    child.on("close", (code) => done(code ?? 1));
  });
}

async function main() {
  const { values: flags } = parseArgs({ options: {
    file: { type: "string", default: "POST_DEPLOY.md" },
    target: { type: "string" },
    timeout: { type: "string", default: "30000" },
  } });
  const timeoutMs = Number(flags.timeout);
  if (!Number.isInteger(timeoutMs) || timeoutMs <= 0) throw new Error(`--timeout takes milliseconds, got "${flags.timeout}"`);

  const { findings, items } = inspect(readFileSync(flags.file, "utf8"));
  const automated = items.filter((i) => !i.manual && i.command !== "");
  console.log(`post-deploy-check: ${flags.file} — ${items.length} item(s), ${automated.length} automated.`);
  for (const finding of findings) console.log(`  ${finding}`);
  if (!flags.target) {
    console.log("post-deploy-check: nothing was run. Pass --target <value> to run the automated items.");
    return findings.length === 0 ? 0 : 1;
  }

  let failed = 0;
  for (const item of automated) {
    // Said before it runs: a check may take the whole time limit, and a silent terminal does not say which one.
    console.log(`  ....  ${item.number}. running`);
    const result = await runCommand(item.command, { ...process.env, TARGET: flags.target }, timeoutMs);
    const ok = result.code === 0 && !result.timedOut;
    // A passing item's last line is shown: a figure such as "days left" is the early warning.
    const said = ok ? result.out.trim().split("\n").at(-1) : "";
    console.log(`  ${ok ? "PASS" : "FAIL"}  ${item.number}. ${item.symptom}${said ? `  — ${said}` : ""}`);
    if (ok) continue;
    failed += 1;
    console.log(`        ${item.command}`);
    console.log(`        ${result.timedOut ? `timed out after ${timeoutMs} ms` : (result.err.trim().split("\n")[0] || result.out.trim().split("\n")[0] || `exit ${result.code}`)}`);
  }

  for (const item of items.filter((i) => i.manual)) console.log(`  MANUAL  ${item.number}. ${item.symptom}`);
  if (failed > 0) console.log(`\n${failed} check(s) FAILED against ${flags.target}. The deploy is not done.`);
  return failed > 0 || findings.length > 0 ? 1 : 0;
}

// Only when run as a command: the tests import `inspect`.
if (process.argv[1] && realpathSync(process.argv[1]) === realpathSync(fileURLToPath(import.meta.url))) {
  // A command runs in a process group of its own, so an interrupt of this script must end it too.
  for (const signal of ["SIGINT", "SIGTERM"]) {
    process.on(signal, () => {
      if (running) killTree(running);
      process.exit(130);
    });
  }
  main().then((code) => process.exit(code), (error) => {
    console.error(`post-deploy-check: ${error.message}`);
    process.exit(4);
  });
}
